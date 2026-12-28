using System.Globalization;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Text;
using Awaf.Core;
using AwAUI.Graphics;
using AwAUI.Render;
using AwAUI.Text;
using AwAUI.UI;

namespace Awaf.App;

public readonly record struct RuntimeMemorySnapshot(
    long WorkingSetBytes,
    long PrivateBytes,
    long PeakWorkingSetBytes,
    long ManagedHeapBytes,
    long CommittedBytes,
    long FragmentedBytes,
    long TotalAllocatedBytes,
    int Gen0Collections,
    int Gen1Collections,
    int Gen2Collections,
    int HandleCount,
    int ThreadCount,
    int ShellIconCount,
    long ShellIconBytes,
    int UiImageCount,
    int UiRetainedImageCount,
    long UiRetainedImageBytes,
    long RasterCacheBytes,
    long GlyphCacheBytes,
    int TrimCount);

/// <summary>
/// Process-level memory policy for the desktop host:
/// <list type="bullet">
/// <item>Applies AwAUI render/retained-image cache budgets at host attach.</item>
/// <item>Schedules a single low-priority trim after the first frame settles (GC compaction + AwAUI/Awaf cache release
/// plus an OS working-set trim) and coalesces further trims from minimize/heavy overlays.</item>
/// <item>Exposes <see cref="TrimNow"/> (safe headless and in tests) and <see cref="Capture"/> for diagnostics.</item>
/// </list>
/// Trimming the working set only releases OS-resident pages; <see cref="TrimNow"/> also compacts/disposes managed and
/// cached native data so private bytes drop as well.
/// </summary>
public static class RuntimeMemory
{
    static readonly object s_gate = new();
    static WeakReference<AwafStore>? s_store;
    static UIHost? s_host;
    static UIRoot? s_root;
    static RenderBackend? s_backend;
    static Timer? s_startupTimer;
    static Timer? s_coalesceTimer;
    static Timer? s_diagnosticTimer;
    static Timer? s_diagnosticSampleTimer;
    static int s_trimInProgress;
    static int s_trimCount;
    static int s_fullReleaseCount;
    static int s_skippedTrims;
    static int s_deferredTrims;
    static int s_startupTrimScheduled;
    static long s_lastTrimTick;
    static long s_lastTrimDurationMs;
    static long s_lastTrimManagedBefore;
    static long s_lastTrimManagedAfter;
    static long s_trimTotalDurationMs;
    static long s_attachedTick;
    static WeakReference<UIRoot>? s_budgetRoot;
    static long s_lastAppliedDecodedBudget;
    static long s_lastAppliedEncodedBudget;

    public static int TrimCount => Volatile.Read(ref s_trimCount);
    public static int FullReleaseTrimCount => Volatile.Read(ref s_fullReleaseCount);
    public static int SkippedTrimCount => Volatile.Read(ref s_skippedTrims);
    public static int DeferredTrimCount => Volatile.Read(ref s_deferredTrims);
    public static long LastTrimDurationMs => Interlocked.Read(ref s_lastTrimDurationMs);
    public static long LastTrimManagedBefore => Interlocked.Read(ref s_lastTrimManagedBefore);
    public static long LastTrimManagedAfter => Interlocked.Read(ref s_lastTrimManagedAfter);
    public static bool HasActiveHost { get { lock (s_gate) return s_host is not null; } }
    public static bool StartupTrimScheduled => Volatile.Read(ref s_startupTrimScheduled) != 0;

    /// <summary>Attaches the desktop host; applies renderer/image cache limits and schedules the startup idle trim.</summary>
    public static void AttachHost(UIHost host, RenderBackend? backend = null)
    {
        if (host is null) return;
        lock (s_gate)
        {
            s_host = host;
            s_root = host.Root;
            s_backend = backend;
            s_attachedTick = Environment.TickCount64;
        }
        bool solid = true;
        AwafStore? store = null;
        lock (s_gate)
        {
            if (s_store is not null && s_store.TryGetTarget(out store)) solid = store.SolidMode.Peek();
        }
        TryApplyHostCacheBudgets(host.Root, MemoryBudget.For(solid));
        TryApplyRendererCacheBudget(backend, MemoryBudget.For(solid));
        ScheduleStartupTrim();
        StartDiagnosticsIfRequested();
    }

    /// <summary>Detaches the host and cancels any pending trim timer (used on exit/tests).</summary>
    public static void DetachHost()
    {
        lock (s_gate)
        {
            s_host = null;
            s_root = null;
            s_backend = null;
            s_budgetRoot = null;
            s_lastAppliedDecodedBudget = 0;
            s_lastAppliedEncodedBudget = 0;
            if (s_startupTimer is not null) { try { s_startupTimer.Dispose(); } catch { } s_startupTimer = null; }
            if (s_coalesceTimer is not null) { try { s_coalesceTimer.Dispose(); } catch { } s_coalesceTimer = null; }
            if (s_diagnosticTimer is not null) { try { s_diagnosticTimer.Dispose(); } catch { } s_diagnosticTimer = null; }
            if (s_diagnosticSampleTimer is not null) { try { s_diagnosticSampleTimer.Dispose(); } catch { } s_diagnosticSampleTimer = null; }
        }
        Volatile.Write(ref s_startupTrimScheduled, 0);
    }

    /// <summary>Registers the owning store so trims can release its thumbnail/preview/search caches.</summary>
    public static void AttachStore(AwafStore store)
    {
        lock (s_gate) s_store = new WeakReference<AwafStore>(store);
    }

    public static void DetachStore(AwafStore store)
    {
        lock (s_gate)
        {
            if (s_store is not null && s_store.TryGetTarget(out var current) && ReferenceEquals(current, store))
                s_store = null;
        }
    }

    /// <summary>Applies bounded image cache limits to a freshly attached UI root (defaults to the solid profile).</summary>
    public static void TryApplyHostCacheBudgets(UIRoot? root) => TryApplyHostCacheBudgets(root, MemoryBudget.Solid);

    /// <summary>Applies the image cache limits for the given appearance mode to a UI root (safe to call repeatedly).</summary>
    public static void TryApplyHostCacheBudgets(UIRoot? root, bool solidMode) =>
        TryApplyHostCacheBudgets(root, MemoryBudget.For(solidMode));

    /// <summary>
    /// Applies a memory profile to the root image caches. On initial attach this only lowers overly large budgets
    /// (respecting an even smaller host-configured budget); on a mode switch it may raise a previously applied limit
    /// back to the new profile while still never overriding a smaller host-configured limit.
    /// </summary>
    public static void TryApplyHostCacheBudgets(UIRoot? root, MemoryBudgetProfile profile)
    {
        if (root is null) return;
        try
        {
            var images = root.Images;
            bool sameRoot = false;
            long previousDecoded = 0, previousEncoded = 0;
            lock (s_gate)
            {
                if (s_budgetRoot is not null && s_budgetRoot.TryGetTarget(out var tracked) && ReferenceEquals(tracked, root))
                {
                    sameRoot = true;
                    previousDecoded = s_lastAppliedDecodedBudget;
                    previousEncoded = s_lastAppliedEncodedBudget;
                }
            }
            long currentDecoded = images.MaxRetainedDecodedBytes;
            long currentEncoded = images.MaxEncodedBytes;
            if (currentDecoded > profile.RetainedImageBytes ||
                (sameRoot && previousDecoded > 0 && currentDecoded >= previousDecoded && profile.RetainedImageBytes > currentDecoded))
                images.MaxRetainedDecodedBytes = profile.RetainedImageBytes;
            if (currentEncoded > profile.RetainedEncodedBytes ||
                (sameRoot && previousEncoded > 0 && currentEncoded >= previousEncoded && profile.RetainedEncodedBytes > currentEncoded))
                images.MaxEncodedBytes = profile.RetainedEncodedBytes;
            lock (s_gate)
            {
                s_budgetRoot = new WeakReference<UIRoot>(root);
                s_lastAppliedDecodedBudget = images.MaxRetainedDecodedBytes;
                s_lastAppliedEncodedBudget = images.MaxEncodedBytes;
            }
        }
        catch { }
    }

    /// <summary>Updates renderer raster/glyph cache budgets when the appearance mode changes.</summary>
    public static void TryApplyRendererCacheBudget(RenderBackend? backend, MemoryBudgetProfile profile)
    {
        if (backend is null) return;
        try
        {
            backend.ConfigureCacheOptions(new RenderCacheOptions
            {
                MaxRasterImageCacheBytes = profile.RenderImageCacheBytes,
                MaxGlyphCacheBytes = profile.RenderGlyphCacheBytes,
            });
        }
        catch { }
    }

    /// <summary>
    /// Applies solid/styled memory profiles to the attached host, renderer and Shell icon cache, and trims
    /// styled-only retained image/glyph caches when switching into solid mode. Safe headless (no attached host).
    /// </summary>
    public static void ApplyMemoryProfile(AwafStore? store, bool solidMode)
    {
        var profile = MemoryBudget.For(solidMode);
        UIRoot? root;
        RenderBackend? backend;
        lock (s_gate)
        {
            root = s_root;
            backend = s_backend;
            if (s_store is null && store is not null) s_store = new WeakReference<AwafStore>(store);
        }
        TryApplyHostCacheBudgets(root, profile);
        TryApplyRendererCacheBudget(backend, profile);
        try { ShellIconService.ConfigureBudget(profile.ShellIconMaxEntries, profile.ShellIconMaxBytes); } catch { }
        if (!solidMode) return;
        // Releasing retained styled assets lets the next solid frame settle with only visible node references.
        try { root?.Images.ClearRetained(); } catch { }
        try { if (root?.TextEngine is { } textEngine) textEngine.ClearCaches(); } catch { }
        try { if (root?.Host is { } host) host.TrimMemory(aggressive: true); } catch { }
    }

    static void ScheduleStartupTrim()
    {
        if (Interlocked.CompareExchange(ref s_startupTrimScheduled, 1, 0) != 0) return;
        ArmStartupTrim(MemoryBudget.StartupTrimDelayMs, attempt: 0);
    }

    static void ArmStartupTrim(int delayMs, int attempt)
    {
        if (!HasActiveHost)
        {
            Volatile.Write(ref s_startupTrimScheduled, 0);
            return;
        }
        Timer? timer = null;
        timer = new Timer(_ =>
        {
            try { timer?.Dispose(); } catch { }
            lock (s_gate)
            {
                if (ReferenceEquals(s_startupTimer, timer)) s_startupTimer = null;
            }
            bool rendered;
            lock (s_gate)
            {
                if (s_host is null) { Volatile.Write(ref s_startupTrimScheduled, 0); return; }
                rendered = s_host.Root.FrameNumber > 0 || s_host.LastFrame.Rendered;
            }
            if (!rendered)
            {
                // Never trim before the first frame: a cold start or slow machine would otherwise pay the GC pause first.
                if (attempt < 40) ArmStartupTrim(250, attempt + 1);
                else Volatile.Write(ref s_startupTrimScheduled, 0);
                return;
            }
            long last = Interlocked.Read(ref s_lastTrimTick);
            int waitMs = 0;
            if (last != 0)
            {
                long remaining = MemoryBudget.TrimCoalesceMs - (Environment.TickCount64 - last);
                if (remaining > 0) waitMs = (int)Math.Min(remaining, MemoryBudget.TrimCoalesceMs);
            }
            // If a post-navigation trim just ran, wait out the coalesce window and retry instead of dropping the
            // one-shot startup trim completely.
            RequestTrim(delayMs: waitMs, coalesce: true, trimSearchIndex: false);
        }, null, delayMs, Timeout.Infinite);
        lock (s_gate)
        {
            s_startupTimer?.Dispose();
            s_startupTimer = timer;
        }
    }

    /// <summary>
    /// Coalesced trim request: never runs more than once per <see cref="MemoryBudget.TrimCoalesceMs"/> unless forced,
    /// and never blocks the caller. Safe from any thread and when no host is attached (headless/tests).
    /// </summary>
    public static bool RequestTrim(bool trimSearchIndex = false, int delayMs = 0, bool coalesce = true)
    {
        if (coalesce && !HasActiveHost)
        {
            // Headless/tests: callers use TrimNow directly; avoid scheduling background timers that outlive a test.
            return false;
        }
        if (delayMs <= 0)
            return TrimNow(aggressive: true, trimSearchIndex: trimSearchIndex, coalesce: coalesce);
        if (coalesce && ShouldDeferForAttachedStore())
        {
            Interlocked.Increment(ref s_deferredTrims);
            return false;
        }

        lock (s_gate)
        {
            if (s_coalesceTimer is not null) return false;
            Timer? timer = null;
            timer = new Timer(_ =>
            {
                lock (s_gate)
                {
                    if (!ReferenceEquals(s_coalesceTimer, timer)) return;
                }
                // Wait out the remaining coalesce spacing instead of dropping the trim: a request right after the
                // startup trim (for example the post-navigation release) must still run once the quiet window elapses.
                if (coalesce)
                {
                    long last = Interlocked.Read(ref s_lastTrimTick);
                    long waitMs = last == 0 ? 0 : MemoryBudget.TrimCoalesceMs - (Environment.TickCount64 - last);
                    if (waitMs > 0)
                    {
                        lock (s_gate)
                        {
                            if (ReferenceEquals(s_coalesceTimer, timer))
                            {
                                try { timer?.Change(waitMs, Timeout.Infinite); } catch { }
                            }
                        }
                        return;
                    }
                }
                lock (s_gate)
                {
                    if (ReferenceEquals(s_coalesceTimer, timer) && s_coalesceTimer is { } t)
                    {
                        try { t.Dispose(); } catch { }
                        s_coalesceTimer = null;
                    }
                }
                if (coalesce && ShouldDeferForAttachedStore())
                {
                    Interlocked.Increment(ref s_deferredTrims);
                    return;
                }
                TrimNow(aggressive: true, trimSearchIndex: trimSearchIndex, coalesce: coalesce);
            }, null, delayMs, Timeout.Infinite);
            s_coalesceTimer = timer;
        }
        return true;
    }

    static bool ShouldDeferForAttachedStore()
    {
        AwafStore? store = null;
        lock (s_gate)
        {
            if (s_store is not null && !s_store.TryGetTarget(out store)) s_store = null;
        }
        if (store is null) return false;
        try { return store.ShouldDeferBackgroundMemoryTrim; }
        catch { return false; }
    }

    /// <summary>
    /// Runs the trim pipeline synchronously on the calling (UI) thread: releases Awaf/AwAUI caches, optionally compacts
    /// the managed heap (aggressive full blocking compacting GC + LOH compaction), and trims the OS working set.
    /// When a desktop host is attached from another thread the call is marshalled to its dispatcher and returns false.
    /// </summary>
    public static bool TrimNow(bool aggressive = true, bool trimSearchIndex = false, bool coalesce = false, bool releaseAll = false)
    {
        UIHost? host;
        UIRoot? root;
        RenderBackend? backend;
        AwafStore? store = null;
        lock (s_gate)
        {
            host = s_host;
            root = s_root;
            backend = s_backend;
            if (s_store is not null && !s_store.TryGetTarget(out store)) s_store = null;
        }
        if (host?.Dispatcher is { } dispatcher && !dispatcher.CheckAccess())
        {
            dispatcher.Post(() => TrimNow(aggressive, trimSearchIndex, coalesce, releaseAll));
            return false;
        }
        if (coalesce && ShouldDeferForAttachedStore())
        {
            // Heavy overlay/task/search still active: skip the coalesced background trim; closing/draining re-requests it.
            Interlocked.Increment(ref s_deferredTrims);
            return false;
        }
        if (Interlocked.CompareExchange(ref s_trimInProgress, 1, 0) != 0)
        {
            Interlocked.Increment(ref s_skippedTrims);
            return false;
        }
        long started = Environment.TickCount64;
        if (coalesce)
        {
            long last = Interlocked.Read(ref s_lastTrimTick);
            if (last != 0 && started - last < MemoryBudget.TrimCoalesceMs)
            {
                Interlocked.Increment(ref s_skippedTrims);
                Interlocked.Exchange(ref s_trimInProgress, 0);
                return false;
            }
        }
        try
        {
            long before = SafeManagedHeap();
            // 1) Release cached image/thumbnail/index/archive/journal references before collecting so they are actually reclaimable.
            try { store?.TrimMemory(trimSearchIndex); } catch { }
            try { if (host is not null) host.TrimMemory(aggressive); } catch { }
            try { root?.Images.ClearRetained(); } catch { }
            MemoryBudgetProfile profile = MemoryBudget.Solid;
            try { if (store is not null) profile = MemoryBudget.For(store.SolidMode.Peek()); } catch { }
            if (releaseAll)
            {
                // Explicit release / tray idle: detach every cached Shell icon (visible UI keeps its own references)
                // and drop process-wide Shell place caches; the next navigation/rebuild refills them lazily.
                try { ShellIconService.TrimCache(0, 0); } catch { }
                try { ShellPlaces.ReleaseCaches(); } catch { }
            }
            else
            {
                try { ShellIconService.TrimCache(profile.ShellIconMaxEntries, profile.ShellIconMaxBytes); } catch { }
            }
            if (trimSearchIndex)
            {
                // Also release the process-wide hot index cache when no store is attached (or TrimMemory was skipped).
                try { FileIndexService.TrimIndexCache(0); } catch { }
            }
            if (aggressive || releaseAll)
            {
                try { if (root?.TextEngine is { } textEngine) textEngine.ClearCaches(); } catch { }
            }
            // 2) Reclaim managed heap; compaction returns freed segments and shrinks private commit.
            if (aggressive)
            {
                try
                {
                    GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
                    GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                    GC.WaitForPendingFinalizers();
                    GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
                    GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                }
                catch { }
            }
            else
            {
                try { GC.Collect(1, GCCollectionMode.Optimized, blocking: false, compacting: false); } catch { }
            }
            // 3) Trim resident pages back to the OS (working set only; does not change private commit).
            TrimWorkingSet();
            long after = SafeManagedHeap();
            long finished = Environment.TickCount64;
            Interlocked.Exchange(ref s_lastTrimManagedBefore, before);
            Interlocked.Exchange(ref s_lastTrimManagedAfter, after);
            Interlocked.Exchange(ref s_lastTrimDurationMs, Math.Max(0, finished - started));
            Interlocked.Add(ref s_trimTotalDurationMs, Math.Max(0, finished - started));
            Interlocked.Exchange(ref s_lastTrimTick, finished);
            int count = Interlocked.Increment(ref s_trimCount);
            if (releaseAll) Interlocked.Increment(ref s_fullReleaseCount);
            if (s_diagnosticTimer is not null)
                AppendDiagnostic($"after-trim#{count} aggressive={aggressive} releaseAll={releaseAll} durationMs={finished - started} managedBefore={before} managedAfter={after}");
            return true;
        }
        finally
        {
            Interlocked.Exchange(ref s_trimInProgress, 0);
        }
    }

    /// <summary>Test/diagnostic hook: serves a coalesced trim as if the coalesce interval had elapsed.</summary>
    internal static void ResetCoalesceForTests()
    {
        Interlocked.Exchange(ref s_lastTrimTick, 0);
        Interlocked.Exchange(ref s_trimCount, 0);
        Interlocked.Exchange(ref s_fullReleaseCount, 0);
        Interlocked.Exchange(ref s_skippedTrims, 0);
        Interlocked.Exchange(ref s_deferredTrims, 0);
        Interlocked.Exchange(ref s_lastTrimDurationMs, 0);
        Interlocked.Exchange(ref s_trimInProgress, 0);
        lock (s_gate)
        {
            if (s_coalesceTimer is not null) { try { s_coalesceTimer.Dispose(); } catch { } s_coalesceTimer = null; }
        }
    }

    /// <summary>Captures process, GC, cache and (when attached) AwAUI image/shape metrics.</summary>
    public static RuntimeMemorySnapshot Capture()
    {
        ReadProcessMemory(out long ws, out long priv, out long peak, out uint handles);
        var gc = GC.GetGCMemoryInfo();
        var icons = ShellIconService.Stats;
        UIRoot? root;
        UIHost? host;
        RenderBackend? backend;
        lock (s_gate)
        {
            root = s_root;
            host = s_host;
            backend = s_backend;
        }
        int uiImageCount = 0, retainedCount = 0;
        long retainedBytes = 0;
        if (root is not null)
        {
            try
            {
                var images = root.Images;
                uiImageCount = images.Count;
                retainedCount = images.RetainedCount;
                retainedBytes = images.RetainedDecodedBytes;
            }
            catch { }
        }
        long rasterBytes = 0, glyphBytes = 0;
        if (backend is SoftwareRenderBackend software)
        {
            try
            {
                if (software.GetCacheMetrics() is { } metrics)
                {
                    rasterBytes = metrics.ImageCacheBytes;
                    glyphBytes = metrics.GlyphCacheBytes;
                }
            }
            catch { }
        }
        int threads = 0;
        try { using var p = System.Diagnostics.Process.GetCurrentProcess(); threads = p.Threads.Count; } catch { }
        return new RuntimeMemorySnapshot(
            ws, priv, peak,
            GC.GetTotalMemory(false),
            gc.TotalCommittedBytes,
            gc.FragmentedBytes,
            GC.GetTotalAllocatedBytes(false),
            GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2),
            (int)handles, threads,
            icons.Count, icons.EstimatedBytes,
            uiImageCount, retainedCount, retainedBytes,
            rasterBytes, glyphBytes,
            TrimCount);
    }

    /// <summary>Formats one stable machine-readable diagnostic line (used by the optional memory report).</summary>
    public static string FormatSnapshot(string label, RuntimeMemorySnapshot s, UIRoot? root = null, UIHost? host = null)
    {
        var sb = new StringBuilder(256);
        sb.Append("memreport label=").Append(label);
        sb.Append(" ws=").Append(Mb(s.WorkingSetBytes));
        sb.Append(" private=").Append(Mb(s.PrivateBytes));
        sb.Append(" peak=").Append(Mb(s.PeakWorkingSetBytes));
        sb.Append(" heap=").Append(Mb(s.ManagedHeapBytes));
        sb.Append(" committed=").Append(Mb(s.CommittedBytes));
        sb.Append(" fragmented=").Append(Mb(s.FragmentedBytes));
        sb.Append(" alloc=").Append(Mb(s.TotalAllocatedBytes));
        sb.Append(" gcs=").Append(s.Gen0Collections).Append('/').Append(s.Gen1Collections).Append('/').Append(s.Gen2Collections);
        sb.Append(" handles=").Append(s.HandleCount);
        sb.Append(" threads=").Append(s.ThreadCount);
        sb.Append(" shellIcons=").Append(s.ShellIconCount).Append(',').Append(s.ShellIconBytes);
        sb.Append(" uiImages=").Append(s.UiImageCount).Append(',').Append(s.UiRetainedImageCount).Append(',').Append(s.UiRetainedImageBytes);
        sb.Append(" rasterCache=").Append(s.RasterCacheBytes);
        sb.Append(" glyphCache=").Append(s.GlyphCacheBytes);
        sb.Append(" trimCount=").Append(s.TrimCount);
        sb.Append(" lastTrimMs=").Append(LastTrimDurationMs);
        try
        {
            if (root?.TextEngine is { } te)
            {
                var sh = te.ShapeCacheStatistics;
                sb.Append(" shapes=").Append(sh.Count).Append(',').Append(sh.Characters);
            }
            if (root is not null)
            {
                int elements = 0, divs = 0, texts = 0, icons = 0, images = 0;
                var stack = new Stack<Element>();
                stack.Push(root.RootElement);
                while (stack.Count > 0)
                {
                    var e = stack.Pop();
                    elements++;
                    string tn = e.GetType().Name;
                    if (tn == "Div") divs++; else if (tn == "Text") texts++; else if (tn == "Icon") icons++; else if (tn == "Image") images++;
                    var children = e.Children;
                    for (int i = 0; i < children.Count; i++) stack.Push(children[i]);
                }
                sb.Append(" elements=").Append(elements).Append(',').Append(divs).Append(',').Append(texts).Append(',').Append(icons).Append(',').Append(images);
            }
            if (host is not null)
            {
                var vp = root?.ViewportSize;
                sb.Append(" viewport=").Append(((int)(vp?.Width ?? 0))).Append('x').Append(((int)(vp?.Height ?? 0)));
                sb.Append(" scale=").Append(host.EffectiveRenderScale.ToString("0.###", CultureInfo.InvariantCulture));
                if (root?.Images is { } images)
                    sb.Append(" imageBudget=").Append(images.MaxRetainedDecodedBytes).Append(',').Append(images.MaxEncodedBytes);
            }
        }
        catch { }
        return sb.ToString();
    }

    static string Mb(long bytes) => (bytes / 1048576.0).ToString("0.00", CultureInfo.InvariantCulture);

    static long SafeManagedHeap()
    {
        try { return GC.GetTotalMemory(false); } catch { return 0; }
    }

    /// <summary>Asks Windows to compact the native process heap and trim resident pages; private commit change depends on free native blocks.</summary>
    public static bool TrimWorkingSet()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            bool compacted = false;
            try { _ = HeapCompact(GetProcessHeap(), 0); compacted = true; } catch { }
            bool trimmed = EmptyWorkingSet(GetCurrentProcess());
            return compacted || trimmed;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryReadProcessMemory(out long workingSetBytes, out long privateBytes)
    {
        ReadProcessMemory(out workingSetBytes, out privateBytes, out _, out _);
        return workingSetBytes > 0;
    }

    static void ReadProcessMemory(out long workingSet, out long privateBytes, out long peakWorkingSet, out uint handles)
    {
        workingSet = privateBytes = peakWorkingSet = 0;
        handles = 0;
        try
        {
            var counters = new PROCESS_MEMORY_COUNTERS_EX { cb = (uint)Marshal.SizeOf<PROCESS_MEMORY_COUNTERS_EX>() };
            if (GetProcessMemoryInfo(GetCurrentProcess(), ref counters, counters.cb))
            {
                workingSet = checked((long)(ulong)counters.WorkingSetSize);
                privateBytes = checked((long)(ulong)counters.PrivateUsage);
                peakWorkingSet = checked((long)(ulong)counters.PeakWorkingSetSize);
            }
            if (GetProcessHandleCount(GetCurrentProcess(), out uint count)) handles = count;
        }
        catch { }
    }

    // ---- Optional hidden diagnostics (enabled only when AWAF_MEMORY_REPORT is set to an output file path) ----------

    static void StartDiagnosticsIfRequested()
    {
        if (s_diagnosticTimer is not null) return;
        string? path = Environment.GetEnvironmentVariable("AWAF_MEMORY_REPORT");
        if (string.IsNullOrWhiteSpace(path)) return;
        lock (s_gate)
        {
            if (s_diagnosticTimer is not null) return;
            s_diagnosticTimer = new Timer(_ => AppendDiagnostic("settled"), null, 4000, Timeout.Infinite);
            s_diagnosticSampleTimer = new Timer(_ => AppendDiagnostic("sample"), null, 5000, 5000);
        }
        AppendDiagnostic("attached");
    }

    static void AppendDiagnostic(string label)
    {
        string? path = Environment.GetEnvironmentVariable("AWAF_MEMORY_REPORT");
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            UIRoot? root; UIHost? host;
            lock (s_gate) { root = s_root; host = s_host; }
            long elapsed = s_attachedTick > 0 ? Environment.TickCount64 - s_attachedTick : 0;
            string line = "t=" + elapsed + " " + FormatSnapshot(label, Capture(), root, host) + "\n";
            File.AppendAllText(path, line);
        }
        catch { }
    }

    // ---- Win32 ------------------------------------------------------------------------------------------

    [StructLayout(LayoutKind.Sequential)]
    struct PROCESS_MEMORY_COUNTERS_EX
    {
        public uint cb;
        public uint PageFaultCount;
        public UIntPtr PeakWorkingSetSize;
        public UIntPtr WorkingSetSize;
        public UIntPtr QuotaPeakPagedPoolUsage;
        public UIntPtr QuotaPagedPoolUsage;
        public UIntPtr QuotaPeakNonPagedPoolUsage;
        public UIntPtr QuotaNonPagedPoolUsage;
        public UIntPtr PagefileUsage;
        public UIntPtr PeakPagefileUsage;
        public UIntPtr PrivateUsage;
    }

    [DllImport("kernel32.dll")]
    static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll")]
    static extern IntPtr GetProcessHeap();

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern UIntPtr HeapCompact(IntPtr hHeap, uint flags);

    [DllImport("kernel32.dll")]
    static extern bool GetProcessHandleCount(IntPtr hProcess, out uint handleCount);

    [DllImport("psapi.dll", SetLastError = true)]
    static extern bool GetProcessMemoryInfo(IntPtr hProcess, ref PROCESS_MEMORY_COUNTERS_EX counters, uint cb);

    [DllImport("psapi.dll", SetLastError = true)]
    static extern bool EmptyWorkingSet(IntPtr hProcess);
}

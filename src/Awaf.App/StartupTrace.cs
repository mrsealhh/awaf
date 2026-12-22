using System.Diagnostics;
using System.Globalization;
using System.Text;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>
/// Opt-in startup diagnostics (enabled only when the AWAF_STARTUP_TRACE environment variable points to a file).
/// Milestones are appended as "name&lt;TAB&gt;milliseconds" lines relative to process Main entry; when disabled every
/// call is a single static bool check so normal startup pays nothing. The trace file is kept open for the process
/// lifetime (auto-flushed, shared for readers) so enabling tracing adds minimal per-mark cost and the benchmark can
/// read milestones while the app is still running.
/// </summary>
public static class StartupTrace
{
    static readonly object s_gate = new();
    static readonly Stopwatch s_watch = new();
    static readonly HashSet<string> s_once = new(StringComparer.Ordinal);
    static FileStream? s_stream;
    static StreamWriter? s_writer;
    static bool s_enabled;

    public static bool IsEnabled => s_enabled;

    /// <summary>Begins tracing from the start of Main. Safe to call again (tests); no-op when the env var is unset.</summary>
    public static void Start()
    {
        string? path = Environment.GetEnvironmentVariable("AWAF_STARTUP_TRACE");
        lock (s_gate)
        {
            DisposeWriterLocked();
            s_enabled = false;
            s_once.Clear();
            if (!string.IsNullOrWhiteSpace(path))
            {
                try
                {
                    string? directory = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                    s_stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
                    s_writer = new StreamWriter(s_stream, new UTF8Encoding(false), 4096) { AutoFlush = true, NewLine = "\n" };
                    s_watch.Restart();
                    s_enabled = true;
                }
                catch
                {
                    DisposeWriterLocked();
                    s_enabled = false;
                }
            }
        }
        Mark("main-entry");
    }

    /// <summary>Test hook: disables tracing and closes the trace file without touching the environment variable.</summary>
    internal static void Stop()
    {
        lock (s_gate)
        {
            s_enabled = false;
            s_once.Clear();
            DisposeWriterLocked();
        }
    }

    static void DisposeWriterLocked()
    {
        try { s_writer?.Dispose(); } catch { }
        try { s_stream?.Dispose(); } catch { }
        s_writer = null;
        s_stream = null;
    }

    /// <summary>Appends a milestone in milliseconds since Main entry.</summary>
    public static void Mark(string name) => MarkValue(name, s_watch.Elapsed.TotalMilliseconds);

    /// <summary>Appends the first occurrence of a milestone only (later rebuilds/navigations are ignored).</summary>
    public static void MarkOnce(string name)
    {
        if (!s_enabled) return;
        lock (s_gate)
        {
            if (!s_once.Add(name)) return;
        }
        Mark(name);
    }

    /// <summary>Appends a numeric measurement (for example frame timings) under a named key.</summary>
    public static void MarkValue(string name, double value)
    {
        if (!s_enabled) return;
        string line = name + "\t" + value.ToString("0.0", CultureInfo.InvariantCulture) + "\n";
        lock (s_gate)
        {
            if (!s_enabled || s_writer is null) return;
            try { s_writer.Write(line); }
            catch
            {
                s_enabled = false;
                DisposeWriterLocked();
            }
        }
    }

    /// <summary>Records the first presented frame for a desktop host (frame statistics come from AwAUI).</summary>
    public static void MarkFirstFrame(UIHost host)
    {
        if (!s_enabled) return;
        lock (s_gate)
        {
            if (!s_once.Add("first-frame")) return;
        }
        Mark("first-frame");
        try
        {
            var frame = host.LastFrame;
            MarkValue("frame-total-ms", frame.TotalMs);
            MarkValue("frame-build-ms", frame.BuildMs);
            MarkValue("frame-raster-ms", frame.RasterMs);
            var mount = host.MountStatistics;
            MarkValue("mount-total-ms", mount.TotalMs);
            MarkValue("mount-build-ms", mount.BuildMs);
            MarkValue("mount-raster-ms", mount.RasterMs);
        }
        catch
        {
            // Frame statistics are optional diagnostics.
        }
    }
}

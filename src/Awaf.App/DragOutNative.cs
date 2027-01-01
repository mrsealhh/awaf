using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Awaf.App;

/// <summary>
/// NativeAOT-safe OLE drag-out source: manual COM vtables + function pointers (no [ComImport] and no
/// runtime COM interop), exposing CF_HDROP (DROPFILES + UTF-16 path list) and "Preferred DropEffect"
/// (COPY/MOVE/LINK) through IDataObject and a basic IEnumFORMATETC, with a minimal IDropSource that
/// finishes when Esc is pressed or the left button is released. Must be started while the left button is
/// still down (OLE tracks the drag; cross-process targets such as Explorer/desktop reject a drag started
/// after release). Runs on the STA UI thread inside DoDragDrop; all callbacks catch exceptions so no
/// managed exception crosses the native boundary.
/// </summary>
internal static unsafe class DragOutNative
{
    const int S_OK = 0;
    const int S_FALSE = 1;
    const int E_NOTIMPL = unchecked((int)0x80004001);
    const int E_NOINTERFACE = unchecked((int)0x80004002);
    const int E_POINTER = unchecked((int)0x80004003);
    const int E_FAIL = unchecked((int)0x80004005);
    const int E_OUTOFMEMORY = unchecked((int)0x8007000E);
    const int DATA_E_FORMATETC = unchecked((int)0x80040064);
    const int DATA_S_SAMEFORMATETC = 0x00040130;
    const int OLE_E_ADVISENOTSUPPORTED = unchecked((int)0x80040003);
    const uint TYMED_HGLOBAL = 1;
    const uint DVASPECT_CONTENT = 1;
    const uint DATADIR_GET = 1;
    const uint CF_HDROP = 15;
    const uint GMEM_MOVEABLE = 0x0002;
    const uint GMEM_ZEROINIT = 0x0040;
    const uint DRAGDROP_S_DROP = 0x00040100;
    const uint DRAGDROP_S_CANCEL = 0x00040101;
    const uint DRAGDROP_S_USEDEFAULTCURSORS = 0x00040102;
    const uint MK_LBUTTON = 0x0001;

    static readonly Guid IID_IUnknown = new("00000000-0000-0000-C000-000000000046");
    static readonly Guid IID_IDataObject = new("0000010E-0000-0000-C000-000000000046");
    static readonly Guid IID_IDropSource = new("00000111-0000-0000-C000-000000000046");
    static readonly Guid IID_IEnumFORMATETC = new("00000103-0000-0000-C000-000000000046");

    static readonly ushort s_preferredDropEffectFormat;
    static readonly ushort s_performedDropEffectFormat;
    static readonly ushort s_logicalPerformedDropEffectFormat;

    static readonly IntPtr s_dataObjectVTable = CreateVTable(
        (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)&DataObject_QueryInterface,
        (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, uint>)&DataObject_AddRef,
        (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, uint>)&DataObject_Release,
        (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, DragFormatEtc*, DragStgMedium*, int>)&DataObject_GetData,
        (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, DragFormatEtc*, DragStgMedium*, int>)&DataObject_GetDataHere,
        (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, DragFormatEtc*, int>)&DataObject_QueryGetData,
        (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, DragFormatEtc*, DragFormatEtc*, int>)&DataObject_GetCanonicalFormatEtc,
        (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, DragFormatEtc*, DragStgMedium*, int, int>)&DataObject_SetData,
        (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)&DataObject_EnumFormatEtc,
        (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, DragFormatEtc*, uint, IntPtr, uint*, int>)&DataObject_DAdvise,
        (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, uint, int>)&DataObject_DUnadvise,
        (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)&DataObject_EnumDAdvise);

    static readonly IntPtr s_enumFormatEtcVTable = CreateVTable(
        (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)&EnumFormatEtc_QueryInterface,
        (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, uint>)&EnumFormatEtc_AddRef,
        (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, uint>)&EnumFormatEtc_Release,
        (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, uint, DragFormatEtc*, uint*, int>)&EnumFormatEtc_Next,
        (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, uint, int>)&EnumFormatEtc_Skip,
        (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, int>)&EnumFormatEtc_Reset,
        (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)&EnumFormatEtc_Clone);

    static readonly IntPtr s_dropSourceVTable = CreateVTable(
        (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)&DropSource_QueryInterface,
        (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, uint>)&DropSource_AddRef,
        (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, uint>)&DropSource_Release,
        (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, int, uint, int>)&DropSource_QueryContinueDrag,
        (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, uint, int>)&DropSource_GiveFeedback);

    static DragOutNative()
    {
        try
        {
            s_preferredDropEffectFormat = unchecked((ushort)RegisterClipboardFormatW("Preferred DropEffect"));
            s_performedDropEffectFormat = unchecked((ushort)RegisterClipboardFormatW("Performed DropEffect"));
            s_logicalPerformedDropEffectFormat = unchecked((ushort)RegisterClipboardFormatW("Logical Performed DropEffect"));
        }
        catch
        {
            s_preferredDropEffectFormat = 0;
            s_performedDropEffectFormat = 0;
            s_logicalPerformedDropEffectFormat = 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DragFormatEtc
    {
        public ushort cfFormat;
        public IntPtr ptd;
        public uint dwAspect;
        public int lindex;
        public uint tymed;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DragStgMedium
    {
        public uint tymed;
        public IntPtr unionmember;
        public IntPtr pUnkForRelease;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ComInstance
    {
        public IntPtr VTable;
        public IntPtr GcHandle;
        public int RefCount;
    }

    sealed class DataObjectState
    {
        public required byte[] DropFiles { get; init; }
        public required byte[] PreferredEffect { get; init; }
        public required ushort PreferredFormat { get; init; }
        public required DragFormatEtc[] Formats { get; init; }
        public uint PerformedEffect { get; set; }
        public uint LogicalPerformedEffect { get; set; }
    }

    sealed class EnumFormatEtcState
    {
        public required DragFormatEtc[] Formats { get; init; }
        public int Index { get; set; }
    }

    // ---- Public entry point ---------------------------------------------------------------------------

    /// <summary>
    /// Runs native OLE DoDragDrop for real file-system paths with CF_HDROP + Preferred DropEffect.
    /// Must be called on an STA UI thread (the desktop app's main thread). Returns false with a logged/notified
    /// reason instead of throwing when OLE cannot be initialized or the drag fails.
    /// </summary>
    public static bool TryDoDragDrop(string[] paths, uint preferredEffect, out uint resultEffect, out string? error)
    {
        resultEffect = 0;
        error = null;
        if (!OperatingSystem.IsWindows())
        {
            error = Awaf.Core.Loc.T("当前系统不支持 OLE 拖放。");
            return false;
        }
        if (paths is null || paths.Length == 0)
        {
            error = Awaf.Core.Loc.T("没有可拖出的真实文件。");
            return false;
        }
        byte[] dropFiles = DragOutData.BuildDropFilesBytes(paths);
        if (dropFiles.Length == 0)
        {
            error = Awaf.Core.Loc.T("没有可拖出的真实文件。");
            return false;
        }
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
        {
            error = Awaf.Core.Loc.T("拖出操作必须在 STA UI 线程中执行。");
            return false;
        }
        byte[] preferred = DragOutData.BuildPreferredDropEffectBytes(preferredEffect);
        IntPtr dataObject = IntPtr.Zero;
        IntPtr dropSource = IntPtr.Zero;
        bool oleInitialized = false;
        try
        {
            int initHr = OleInitialize(IntPtr.Zero);
            if (initHr < 0)
            {
                error = Awaf.Core.Loc.T($"OLE 初始化失败 (0x{initHr:X8})");
                return false;
            }
            oleInitialized = true;
            dataObject = CreateDataObjectCom(dropFiles, preferred, s_preferredDropEffectFormat);
            dropSource = CreateComInstance(s_dropSourceVTable, new object());
            if (dataObject == IntPtr.Zero || dropSource == IntPtr.Zero)
            {
                error = Awaf.Core.Loc.T("内存不足，无法发起 OLE 拖出。");
                return false;
            }
            uint allowed = DragOutData.AllowedEffectsFor(preferredEffect);
            uint effect = preferredEffect & allowed;
            if (effect == 0) effect = DragOutData.DropEffectCopy;
            int hr = DoDragDrop(dataObject, dropSource, allowed, ref effect);
            resultEffect = effect;
            if (hr < 0)
            {
                error = Awaf.Core.Loc.T($"DoDragDrop 失败 (0x{hr:X8})");
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
        finally
        {
            if (dataObject != IntPtr.Zero) ReleaseCore((ComInstance*)dataObject);
            if (dropSource != IntPtr.Zero) ReleaseCore((ComInstance*)dropSource);
            if (oleInitialized)
            {
                try { OleUninitialize(); } catch { }
            }
        }
    }

    // ---- COM object lifetime helpers ------------------------------------------------------------------

    static IntPtr CreateVTable(params IntPtr[] entries)
    {
        IntPtr* memory = (IntPtr*)NativeMemory.Alloc((nuint)(entries.Length * sizeof(IntPtr)));
        for (int i = 0; i < entries.Length; i++) memory[i] = entries[i];
        return (IntPtr)memory;
    }

    static IntPtr CreateComInstance(IntPtr vtable, object state)
    {
        var inst = (ComInstance*)NativeMemory.AllocZeroed((nuint)sizeof(ComInstance));
        if (inst == null) return IntPtr.Zero;
        inst->VTable = vtable;
        inst->GcHandle = GCHandle.ToIntPtr(GCHandle.Alloc(state));
        inst->RefCount = 1;
        return (IntPtr)inst;
    }

    static T? State<T>(IntPtr self) where T : class
    {
        if (self == IntPtr.Zero) return null;
        var inst = (ComInstance*)self;
        if (inst->GcHandle == IntPtr.Zero) return null;
        return GCHandle.FromIntPtr(inst->GcHandle).Target as T;
    }

    static uint AddRefCore(ComInstance* inst) =>
        inst == null ? 0 : (uint)Interlocked.Increment(ref inst->RefCount);

    static uint ReleaseCore(ComInstance* inst)
    {
        if (inst == null) return 0;
        int count = Interlocked.Decrement(ref inst->RefCount);
        if (count == 0)
        {
            IntPtr handle = inst->GcHandle;
            inst->GcHandle = IntPtr.Zero;
            NativeMemory.Free(inst);
            if (handle != IntPtr.Zero)
            {
                try { GCHandle.FromIntPtr(handle).Free(); } catch { }
            }
        }
        return count > 0 ? (uint)count : 0;
    }

    static int QueryInterfaceCore(IntPtr self, Guid* riid, IntPtr* ppv, Guid interfaceId)
    {
        try
        {
            if (ppv == null) return E_POINTER;
            *ppv = IntPtr.Zero;
            if (self == IntPtr.Zero || riid == null) return E_NOINTERFACE;
            if (*riid == IID_IUnknown || *riid == interfaceId)
            {
                *ppv = self;
                AddRefCore((ComInstance*)self);
                return S_OK;
            }
            return E_NOINTERFACE;
        }
        catch
        {
            return E_FAIL;
        }
    }

    static IntPtr CreateDataObjectCom(byte[] dropFiles, byte[] preferredEffect, ushort preferredFormat)
    {
        DragFormatEtc[] formats = preferredFormat == 0
            ? [MakeFormatEtc((ushort)CF_HDROP)]
            : [MakeFormatEtc((ushort)CF_HDROP), MakeFormatEtc(preferredFormat)];
        var state = new DataObjectState
        {
            DropFiles = dropFiles,
            PreferredEffect = preferredEffect,
            PreferredFormat = preferredFormat,
            Formats = formats,
        };
        return CreateComInstance(s_dataObjectVTable, state);
    }

    static DragFormatEtc MakeFormatEtc(ushort cfFormat, uint tymed = TYMED_HGLOBAL) => new()
    {
        cfFormat = cfFormat,
        ptd = IntPtr.Zero,
        dwAspect = DVASPECT_CONTENT,
        lindex = -1,
        tymed = tymed,
    };

    static bool IsFormatSupported(DragFormatEtc* pformatetc, ushort preferredFormat)
    {
        if (pformatetc == null) return false;
        if ((pformatetc->dwAspect & DVASPECT_CONTENT) == 0) return false;
        if ((pformatetc->tymed & TYMED_HGLOBAL) == 0) return false;
        if (pformatetc->lindex != -1 && pformatetc->lindex != 0) return false;
        return pformatetc->cfFormat == CF_HDROP ||
               (preferredFormat != 0 && pformatetc->cfFormat == preferredFormat);
    }

    static IntPtr AllocateGlobal(byte[] bytes)
    {
        if (bytes.Length == 0) return IntPtr.Zero;
        IntPtr hGlobal = GlobalAlloc(GMEM_MOVEABLE | GMEM_ZEROINIT, (UIntPtr)(uint)bytes.Length);
        if (hGlobal == IntPtr.Zero) return IntPtr.Zero;
        IntPtr ptr = GlobalLock(hGlobal);
        if (ptr == IntPtr.Zero)
        {
            GlobalFree(hGlobal);
            return IntPtr.Zero;
        }
        try
        {
            Marshal.Copy(bytes, 0, ptr, bytes.Length);
        }
        catch
        {
            GlobalUnlock(hGlobal);
            GlobalFree(hGlobal);
            return IntPtr.Zero;
        }
        GlobalUnlock(hGlobal);
        return hGlobal;
    }

    // ---- IDataObject callbacks (vtable slots: QI, AddRef, Release, GetData, ...) -------------------------

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    static int DataObject_QueryInterface(IntPtr self, Guid* riid, IntPtr* ppv) =>
        QueryInterfaceCore(self, riid, ppv, IID_IDataObject);

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    static uint DataObject_AddRef(IntPtr self) => AddRefCore((ComInstance*)self);

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    static uint DataObject_Release(IntPtr self) => ReleaseCore((ComInstance*)self);

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    static int DataObject_GetData(IntPtr self, DragFormatEtc* pformatetcIn, DragStgMedium* pmedium)
    {
        try
        {
            if (pformatetcIn == null || pmedium == null) return E_POINTER;
            *pmedium = default;
            var state = State<DataObjectState>(self);
            if (state is null) return E_FAIL;
            if (!IsFormatSupported(pformatetcIn, state.PreferredFormat)) return DATA_E_FORMATETC;
            byte[] payload = pformatetcIn->cfFormat == CF_HDROP ? state.DropFiles : state.PreferredEffect;
            IntPtr hGlobal = AllocateGlobal(payload);
            if (hGlobal == IntPtr.Zero) return E_OUTOFMEMORY;
            pmedium->tymed = TYMED_HGLOBAL;
            pmedium->unionmember = hGlobal;
            pmedium->pUnkForRelease = IntPtr.Zero;
            return S_OK;
        }
        catch
        {
            return E_FAIL;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    static int DataObject_GetDataHere(IntPtr self, DragFormatEtc* pformatetc, DragStgMedium* pmedium)
    {
        try
        {
            if (pformatetc == null || pmedium == null) return E_POINTER;
            return E_NOTIMPL;
        }
        catch
        {
            return E_FAIL;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    static int DataObject_QueryGetData(IntPtr self, DragFormatEtc* pformatetc)
    {
        try
        {
            if (pformatetc == null) return E_POINTER;
            var state = State<DataObjectState>(self);
            if (state is null) return E_FAIL;
            return IsFormatSupported(pformatetc, state.PreferredFormat) ? S_OK : DATA_E_FORMATETC;
        }
        catch
        {
            return E_FAIL;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    static int DataObject_GetCanonicalFormatEtc(IntPtr self, DragFormatEtc* pformatetcIn, DragFormatEtc* pformatetcOut)
    {
        try
        {
            if (pformatetcIn == null || pformatetcOut == null) return E_POINTER;
            *pformatetcOut = *pformatetcIn;
            pformatetcOut->ptd = IntPtr.Zero;
            return DATA_S_SAMEFORMATETC;
        }
        catch
        {
            return E_FAIL;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    static int DataObject_SetData(IntPtr self, DragFormatEtc* pformatetc, DragStgMedium* pmedium, int fRelease)
    {
        try
        {
            if (pformatetc == null || pmedium == null) return E_POINTER;
            var state = State<DataObjectState>(self);
            if (state is null) return E_FAIL;
            ushort format = pformatetc->cfFormat;
            bool performed = format != 0 && format == s_performedDropEffectFormat;
            bool logical = format != 0 && format == s_logicalPerformedDropEffectFormat;
            if (!performed && !logical) return E_NOTIMPL;
            uint value = 0;
            if (pmedium->tymed == TYMED_HGLOBAL && pmedium->unionmember != IntPtr.Zero)
            {
                IntPtr ptr = GlobalLock(pmedium->unionmember);
                if (ptr != IntPtr.Zero)
                {
                    try { value = *(uint*)ptr; }
                    finally { GlobalUnlock(pmedium->unionmember); }
                }
            }
            if (performed) state.PerformedEffect = value;
            else state.LogicalPerformedEffect = value;
            if (fRelease != 0) ReleaseStgMedium(pmedium);
            return S_OK;
        }
        catch
        {
            return E_FAIL;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    static int DataObject_EnumFormatEtc(IntPtr self, uint dwDirection, IntPtr* ppenumFormatEtc)
    {
        try
        {
            if (ppenumFormatEtc == null) return E_POINTER;
            *ppenumFormatEtc = IntPtr.Zero;
            if (dwDirection != DATADIR_GET) return E_NOTIMPL;
            var state = State<DataObjectState>(self);
            if (state is null) return E_FAIL;
            IntPtr enumerator = CreateComInstance(s_enumFormatEtcVTable, new EnumFormatEtcState { Formats = state.Formats });
            if (enumerator == IntPtr.Zero) return E_OUTOFMEMORY;
            *ppenumFormatEtc = enumerator;
            return S_OK;
        }
        catch
        {
            return E_FAIL;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    static int DataObject_DAdvise(IntPtr self, DragFormatEtc* pformatetc, uint advf, IntPtr pAdvSink, uint* pdwConnection)
    {
        try { return OLE_E_ADVISENOTSUPPORTED; } catch { return E_FAIL; }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    static int DataObject_DUnadvise(IntPtr self, uint dwConnection)
    {
        try { return OLE_E_ADVISENOTSUPPORTED; } catch { return E_FAIL; }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    static int DataObject_EnumDAdvise(IntPtr self, IntPtr* ppenumAdvise)
    {
        try { return E_NOTIMPL; } catch { return E_FAIL; }
    }

    // ---- IEnumFORMATETC callbacks (vtable slots: QI, AddRef, Release, Next, Skip, Reset, Clone) -----------

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    static int EnumFormatEtc_QueryInterface(IntPtr self, Guid* riid, IntPtr* ppv) =>
        QueryInterfaceCore(self, riid, ppv, IID_IEnumFORMATETC);

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    static uint EnumFormatEtc_AddRef(IntPtr self) => AddRefCore((ComInstance*)self);

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    static uint EnumFormatEtc_Release(IntPtr self) => ReleaseCore((ComInstance*)self);

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    static int EnumFormatEtc_Next(IntPtr self, uint celt, DragFormatEtc* rgelt, uint* pceltFetched)
    {
        try
        {
            if (rgelt == null) return E_POINTER;
            uint fetched = 0;
            if (pceltFetched != null) *pceltFetched = 0;
            var state = State<EnumFormatEtcState>(self);
            if (state is null) return E_FAIL;
            while (fetched < celt && state.Index < state.Formats.Length)
            {
                rgelt[(int)fetched] = state.Formats[state.Index];
                state.Index++;
                fetched++;
            }
            if (pceltFetched != null) *pceltFetched = fetched;
            if (celt == 0) return S_OK;
            return fetched == celt ? S_OK : S_FALSE;
        }
        catch
        {
            return E_FAIL;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    static int EnumFormatEtc_Skip(IntPtr self, uint celt)
    {
        try
        {
            var state = State<EnumFormatEtcState>(self);
            if (state is null) return E_FAIL;
            long available = Math.Max(0, state.Formats.Length - state.Index);
            long step = Math.Min(celt, available);
            state.Index += (int)step;
            return step == celt ? S_OK : S_FALSE;
        }
        catch
        {
            return E_FAIL;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    static int EnumFormatEtc_Reset(IntPtr self)
    {
        try
        {
            var state = State<EnumFormatEtcState>(self);
            if (state is null) return E_FAIL;
            state.Index = 0;
            return S_OK;
        }
        catch
        {
            return E_FAIL;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    static int EnumFormatEtc_Clone(IntPtr self, IntPtr* ppenum)
    {
        try
        {
            if (ppenum == null) return E_POINTER;
            *ppenum = IntPtr.Zero;
            var state = State<EnumFormatEtcState>(self);
            if (state is null) return E_FAIL;
            IntPtr clone = CreateComInstance(
                s_enumFormatEtcVTable,
                new EnumFormatEtcState { Formats = state.Formats, Index = state.Index });
            if (clone == IntPtr.Zero) return E_OUTOFMEMORY;
            *ppenum = clone;
            return S_OK;
        }
        catch
        {
            return E_FAIL;
        }
    }

    // ---- IDropSource callbacks (vtable slots: QI, AddRef, Release, QueryContinueDrag, GiveFeedback) --------

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    static int DropSource_QueryInterface(IntPtr self, Guid* riid, IntPtr* ppv) =>
        QueryInterfaceCore(self, riid, ppv, IID_IDropSource);

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    static uint DropSource_AddRef(IntPtr self) => AddRefCore((ComInstance*)self);

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    static uint DropSource_Release(IntPtr self) => ReleaseCore((ComInstance*)self);

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    static int DropSource_QueryContinueDrag(IntPtr self, int fEscapePressed, uint grfKeyState)
    {
        try
        {
            if (fEscapePressed != 0) return (int)DRAGDROP_S_CANCEL;
            if ((grfKeyState & MK_LBUTTON) == 0) return (int)DRAGDROP_S_DROP;
            return S_OK;
        }
        catch
        {
            return (int)DRAGDROP_S_CANCEL;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    static int DropSource_GiveFeedback(IntPtr self, uint dwEffect)
    {
        try { return (int)DRAGDROP_S_USEDEFAULTCURSORS; } catch { return E_FAIL; }
    }

    // ---- Test-only vtable smoke helpers (never invoke the modal DoDragDrop loop) --------------------------

    internal static ushort PreferredDropEffectFormatForTest => s_preferredDropEffectFormat;
    internal static ushort PerformedDropEffectFormatForTest => s_performedDropEffectFormat;
    internal static ushort LogicalPerformedDropEffectFormatForTest => s_logicalPerformedDropEffectFormat;

    internal static int SetPerformedEffectForTest(IntPtr dataObject, ushort format, uint effect)
    {
        if (dataObject == IntPtr.Zero) return E_POINTER;
        IntPtr hGlobal = AllocateGlobal(DragOutData.BuildPreferredDropEffectBytes(effect));
        if (hGlobal == IntPtr.Zero) return E_OUTOFMEMORY;
        DragStgMedium medium = new() { tymed = TYMED_HGLOBAL, unionmember = hGlobal, pUnkForRelease = IntPtr.Zero };
        DragFormatEtc fmt = MakeFormatEtc(format);
        IntPtr* vtable = *(IntPtr**)dataObject;
        var setData = (delegate* unmanaged[Stdcall]<IntPtr, DragFormatEtc*, DragStgMedium*, int, int>)vtable[7];
        int hr = setData(dataObject, &fmt, &medium, 1);
        if (hr < 0 && medium.unionmember != IntPtr.Zero) GlobalFree(medium.unionmember);
        return hr;
    }

    internal static uint PerformedEffectForTest(IntPtr dataObject, bool logical = false)
    {
        if (State<DataObjectState>(dataObject) is not { } state) return 0;
        return logical ? state.LogicalPerformedEffect : state.PerformedEffect;
    }

    internal static IntPtr CreateDataObjectForTest(string[] paths, uint preferredEffect)
    {
        byte[] dropFiles = DragOutData.BuildDropFilesBytes(paths);
        byte[] preferred = DragOutData.BuildPreferredDropEffectBytes(preferredEffect);
        return CreateDataObjectCom(dropFiles, preferred, s_preferredDropEffectFormat);
    }

    internal static void ReleaseComForTest(IntPtr pointer)
    {
        if (pointer == IntPtr.Zero) return;
        IntPtr* vtable = *(IntPtr**)pointer;
        var release = (delegate* unmanaged[Stdcall]<IntPtr, uint>)vtable[2];
        release(pointer);
    }

    internal static byte[] GetDataBytesForTest(IntPtr dataObject, ushort format, out int hr)
    {
        hr = E_POINTER;
        if (dataObject == IntPtr.Zero) return [];
        IntPtr* vtable = *(IntPtr**)dataObject;
        var getData = (delegate* unmanaged[Stdcall]<IntPtr, DragFormatEtc*, DragStgMedium*, int>)vtable[3];
        DragFormatEtc fmt = MakeFormatEtc(format);
        DragStgMedium medium;
        hr = getData(dataObject, &fmt, &medium);
        if (hr < 0) return [];
        if (medium.tymed != TYMED_HGLOBAL || medium.unionmember == IntPtr.Zero) return [];
        try
        {
            nuint size = GlobalSize(medium.unionmember);
            if (size == 0 || size > int.MaxValue) return [];
            IntPtr ptr = GlobalLock(medium.unionmember);
            if (ptr == IntPtr.Zero) return [];
            try
            {
                byte[] bytes = new byte[(int)size];
                Marshal.Copy(ptr, bytes, 0, bytes.Length);
                return bytes;
            }
            finally
            {
                GlobalUnlock(medium.unionmember);
            }
        }
        finally
        {
            GlobalFree(medium.unionmember);
        }
    }

    internal static ushort[] EnumFormatsForTest(IntPtr dataObject)
    {
        var formats = new List<ushort>();
        if (dataObject == IntPtr.Zero) return [];
        IntPtr* vtable = *(IntPtr**)dataObject;
        var enumFormatEtc = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)vtable[8];
        IntPtr enumerator = IntPtr.Zero;
        int hr = enumFormatEtc(dataObject, DATADIR_GET, &enumerator);
        if (hr < 0 || enumerator == IntPtr.Zero) return [];
        try
        {
            IntPtr* enumVtable = *(IntPtr**)enumerator;
            var next = (delegate* unmanaged[Stdcall]<IntPtr, uint, DragFormatEtc*, uint*, int>)enumVtable[3];
            while (formats.Count < 16)
            {
                DragFormatEtc fmt;
                uint fetched = 0;
                int nextHr = next(enumerator, 1, &fmt, &fetched);
                if (nextHr < 0 || fetched != 1) break;
                formats.Add(fmt.cfFormat);
            }
        }
        finally
        {
            ReleaseComForTest(enumerator);
        }
        return formats.ToArray();
    }

    [DllImport("ole32.dll", ExactSpelling = true)]
    static extern int OleInitialize(IntPtr pvReserved);

    [DllImport("ole32.dll", ExactSpelling = true)]
    static extern void OleUninitialize();

    [DllImport("ole32.dll", ExactSpelling = true)]
    static extern int DoDragDrop(IntPtr pDataObj, IntPtr pDropSource, uint dwOKEffects, ref uint pdwEffect);

    [DllImport("ole32.dll", ExactSpelling = true)]
    static extern void ReleaseStgMedium(DragStgMedium* pmedium);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern uint RegisterClipboardFormatW(string lpszFormat);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr GlobalLock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GlobalUnlock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr GlobalFree(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern nuint GlobalSize(IntPtr hMem);
}

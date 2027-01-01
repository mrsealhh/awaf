using System.Runtime.InteropServices;

namespace Awaf.App;

/// <summary>
/// NativeAOT-safe Windows .lnk shortcut creation through IShellLinkW + IPersistFile.
/// Uses manual COM vtables and function pointers only (no [ComImport], no reflection, no WSH/PowerShell).
/// IShellLinkW slots: SetDescription=7, SetWorkingDirectory=9, SetPath=20; IPersistFile: Load=5, Save=6.
/// </summary>
internal static unsafe class ShortcutService
{
    const int S_OK = 0;
    const uint CLSCTX_INPROC_SERVER = 1;
    const uint COINIT_APARTMENTTHREADED = 0x2;
    const int RPC_E_CHANGED_MODE = unchecked((int)0x80010106);
    const int SLGP_RAWPATH = 0x4;
    const int STGM_READ = 0;

    static readonly Guid CLSID_ShellLink = new("00021401-0000-0000-C000-000000000046");
    static readonly Guid IID_IShellLinkW = new("000214F9-0000-0000-C000-000000000046");
    static readonly Guid IID_IPersistFile = new("0000010B-0000-0000-C000-000000000046");

    /// <summary>
    /// Creates a real Windows shortcut at <paramref name="shortcutPath"/> pointing to <paramref name="targetPath"/>.
    /// </summary>
    public static bool TryCreateShortcut(string targetPath, string shortcutPath, out string? error)
    {
        error = null;
        if (!OperatingSystem.IsWindows())
        {
            error = Awaf.Core.Loc.T("当前系统不支持创建 Windows 快捷方式。");
            return false;
        }
        if (string.IsNullOrWhiteSpace(targetPath) || string.IsNullOrWhiteSpace(shortcutPath))
        {
            error = Awaf.Core.Loc.T("快捷方式目标或保存路径为空。");
            return false;
        }
        bool isDirectory = Directory.Exists(targetPath);
        if (!isDirectory && !File.Exists(targetPath))
        {
            error = Awaf.Core.Loc.T("目标项目不存在：") + targetPath;
            return false;
        }
        string? parent = Path.GetDirectoryName(shortcutPath);
        if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent))
        {
            error = Awaf.Core.Loc.T("快捷方式保存文件夹不存在。");
            return false;
        }

        bool comInitialized = false;
        IntPtr link = IntPtr.Zero;
        IntPtr persistFile = IntPtr.Zero;
        try
        {
            int initHr = CoInitializeEx(IntPtr.Zero, COINIT_APARTMENTTHREADED);
            if (initHr >= 0) comInitialized = true;
            else if (initHr != RPC_E_CHANGED_MODE)
            {
                error = Awaf.Core.Loc.T($"COM 初始化失败 (0x{initHr:X8})。");
                return false;
            }

            Guid clsid = CLSID_ShellLink;
            Guid iidLink = IID_IShellLinkW;
            int hr = CoCreateInstance(&clsid, IntPtr.Zero, CLSCTX_INPROC_SERVER, &iidLink, out IntPtr rawLink);
            if (hr < 0 || rawLink == IntPtr.Zero)
            {
                error = Awaf.Core.Loc.T($"无法创建 Shell 链接对象 (0x{hr:X8})。");
                return false;
            }
            link = rawLink;

            hr = SetPath(link, targetPath);
            if (hr < 0)
            {
                error = Awaf.Core.Loc.T($"设置快捷方式目标失败 (0x{hr:X8})。");
                return false;
            }

            // Directories open in place; files start in their parent folder (matching Explorer behavior).
            string? workingDirectory = isDirectory ? targetPath : Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(workingDirectory))
            {
                hr = SetWorkingDirectory(link, workingDirectory);
                if (hr < 0)
                {
                    error = Awaf.Core.Loc.T($"设置快捷方式起始位置失败 (0x{hr:X8})。");
                    return false;
                }
            }

            string description = isDirectory
                ? Path.GetFileName(Path.TrimEndingDirectorySeparator(targetPath))
                : Path.GetFileName(targetPath);
            if (!string.IsNullOrEmpty(description))
                _ = SetDescription(link, description);

            hr = QueryInterface(link, IID_IPersistFile, out IntPtr rawPersist);
            if (hr < 0 || rawPersist == IntPtr.Zero)
            {
                error = Awaf.Core.Loc.T($"无法获取 IPersistFile 接口 (0x{hr:X8})。");
                return false;
            }
            persistFile = rawPersist;

            hr = Save(persistFile, shortcutPath);
            if (hr < 0)
            {
                error = Awaf.Core.Loc.T($"保存快捷方式失败 (0x{hr:X8})。");
                return false;
            }
            if (!File.Exists(shortcutPath))
            {
                error = Awaf.Core.Loc.T("快捷方式文件未生成。");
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
            if (persistFile != IntPtr.Zero) ReleaseCom(persistFile);
            if (link != IntPtr.Zero) ReleaseCom(link);
            if (comInitialized)
            {
                try { CoUninitialize(); } catch { }
            }
        }
    }

    /// <summary>Reads back the target path stored in a .lnk file (used by tests and diagnostics).</summary>
    public static string? TryReadShortcutTarget(string shortcutPath)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(shortcutPath) || !File.Exists(shortcutPath)) return null;
        bool comInitialized = false;
        IntPtr link = IntPtr.Zero;
        IntPtr persistFile = IntPtr.Zero;
        try
        {
            int initHr = CoInitializeEx(IntPtr.Zero, COINIT_APARTMENTTHREADED);
            if (initHr >= 0) comInitialized = true;
            else if (initHr != RPC_E_CHANGED_MODE) return null;

            Guid clsid = CLSID_ShellLink;
            Guid iidLink = IID_IShellLinkW;
            if (CoCreateInstance(&clsid, IntPtr.Zero, CLSCTX_INPROC_SERVER, &iidLink, out IntPtr rawLink) < 0 || rawLink == IntPtr.Zero)
                return null;
            link = rawLink;

            if (QueryInterface(link, IID_IPersistFile, out IntPtr rawPersist) < 0 || rawPersist == IntPtr.Zero)
                return null;
            persistFile = rawPersist;

            if (Load(persistFile, shortcutPath) < 0) return null;

            char* buffer = stackalloc char[1024];
            buffer[0] = '\0';
            if (GetPath(link, buffer, 1024, IntPtr.Zero, SLGP_RAWPATH) < 0) return null;
            return new string(buffer);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (persistFile != IntPtr.Zero) ReleaseCom(persistFile);
            if (link != IntPtr.Zero) ReleaseCom(link);
            if (comInitialized)
            {
                try { CoUninitialize(); } catch { }
            }
        }
    }

    // ---- Manual COM vtable calls -----------------------------------------------------------------------

    static int QueryInterface(IntPtr instance, Guid iid, out IntPtr result)
    {
        result = IntPtr.Zero;
        if (instance == IntPtr.Zero) return unchecked((int)0x80004003);
        IntPtr* vtable = *(IntPtr**)instance;
        var query = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)vtable[0];
        Guid local = iid;
        IntPtr value = IntPtr.Zero;
        int hr = query(instance, &local, &value);
        if (hr >= 0) result = value;
        return hr;
    }

    static void ReleaseCom(IntPtr instance)
    {
        if (instance == IntPtr.Zero) return;
        IntPtr* vtable = *(IntPtr**)instance;
        var release = (delegate* unmanaged[Stdcall]<IntPtr, uint>)vtable[2];
        _ = release(instance);
    }

    static int SetPath(IntPtr link, string targetPath)
    {
        IntPtr* vtable = *(IntPtr**)link;
        var setPath = (delegate* unmanaged[Stdcall]<IntPtr, char*, int>)vtable[20];
        fixed (char* path = targetPath) return setPath(link, path);
    }

    static int SetWorkingDirectory(IntPtr link, string workingDirectory)
    {
        IntPtr* vtable = *(IntPtr**)link;
        var setWorkingDirectory = (delegate* unmanaged[Stdcall]<IntPtr, char*, int>)vtable[9];
        fixed (char* path = workingDirectory) return setWorkingDirectory(link, path);
    }

    static int SetDescription(IntPtr link, string description)
    {
        IntPtr* vtable = *(IntPtr**)link;
        var setDescription = (delegate* unmanaged[Stdcall]<IntPtr, char*, int>)vtable[7];
        fixed (char* text = description) return setDescription(link, text);
    }

    static int Save(IntPtr persistFile, string shortcutPath)
    {
        IntPtr* vtable = *(IntPtr**)persistFile;
        var save = (delegate* unmanaged[Stdcall]<IntPtr, char*, int, int>)vtable[6];
        fixed (char* path = shortcutPath) return save(persistFile, path, 1);
    }

    static int Load(IntPtr persistFile, string shortcutPath)
    {
        IntPtr* vtable = *(IntPtr**)persistFile;
        var load = (delegate* unmanaged[Stdcall]<IntPtr, char*, uint, int>)vtable[5];
        fixed (char* path = shortcutPath) return load(persistFile, path, STGM_READ);
    }

    static int GetPath(IntPtr link, char* buffer, int bufferLength, IntPtr findData, int flags)
    {
        IntPtr* vtable = *(IntPtr**)link;
        var getPath = (delegate* unmanaged[Stdcall]<IntPtr, char*, int, IntPtr, int, int>)vtable[3];
        return getPath(link, buffer, bufferLength, findData, flags);
    }

    [DllImport("ole32.dll", ExactSpelling = true)]
    static extern int CoInitializeEx(IntPtr pvReserved, uint dwCoInit);

    [DllImport("ole32.dll", ExactSpelling = true)]
    static extern void CoUninitialize();

    [DllImport("ole32.dll", ExactSpelling = true)]
    static extern int CoCreateInstance(Guid* rclsid, IntPtr pUnkOuter, uint dwClsContext, Guid* riid, out IntPtr ppv);
}

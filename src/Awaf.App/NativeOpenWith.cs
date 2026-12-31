using System.Runtime.InteropServices;
using Awaf.Core;

namespace Awaf.App;

/// <summary>
/// Native Windows "Open with" picker (SHOpenWithDialog). Runs on a dedicated STA thread so the Awaf UI stays
/// responsive while the modal picker is open. NativeAOT-safe classic DllImport only; no ShellExecute/Process.Start
/// verb reliance (which fails with ERROR_NO_ASSOCIATION for extensions without a default handler).
/// </summary>
internal static class NativeOpenWith
{
    const uint OAIF_ALLOW_REGISTRATION = 0x00000001;
    const uint OAIF_EXEC = 0x00000004;
    const int HrErrorCancelled = unchecked((int)0x800704C7);
    const int HrAbort = unchecked((int)0x80004004);

    [StructLayout(LayoutKind.Sequential)]
    struct OPENASINFO
    {
        public IntPtr pcszFile;
        public IntPtr pcszClass;
        public uint oaifInFlags;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int SHOpenWithDialog(IntPtr hwndParent, ref OPENASINFO poainfo);

    /// <summary>
    /// Shows the native "Open with" dialog without blocking the caller. Failure messages are delivered through
    /// <paramref name="onFailure"/> from the worker thread; callers must marshal to their UI dispatcher.
    /// </summary>
    public static bool ShowAsync(string path, IntPtr owner, Action<string>? onFailure = null)
    {
        if (!OperatingSystem.IsWindows())
        {
            onFailure?.Invoke(Awaf.Core.Loc.T("当前系统不支持“打开方式”对话框。"));
            return false;
        }
        try
        {
            var thread = new Thread(() =>
            {
                int hr;
                try
                {
                    IntPtr file = Marshal.StringToCoTaskMemUni(path);
                    try
                    {
                        var info = new OPENASINFO
                        {
                            pcszFile = file,
                            pcszClass = IntPtr.Zero,
                            oaifInFlags = OAIF_ALLOW_REGISTRATION | OAIF_EXEC,
                        };
                        hr = SHOpenWithDialog(owner, ref info);
                    }
                    finally
                    {
                        Marshal.FreeCoTaskMem(file);
                    }
                }
                catch (Exception ex)
                {
                    hr = Marshal.GetHRForException(ex);
                    AppPaths.Log("open-with", ex);
                }
                if (hr >= 0 || hr == HrErrorCancelled || hr == HrAbort) return;
                AppPaths.Log("open-with", $"SHOpenWithDialog failed: 0x{hr:X8}");
                onFailure?.Invoke(Awaf.Core.Loc.T($"无法打开“打开方式”对话框（0x{hr:X8}），请稍后重试。"));
            })
            {
                IsBackground = true,
                Name = "Awaf.OpenWith",
            };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            return true;
        }
        catch (Exception ex)
        {
            AppPaths.Log("open-with", ex);
            onFailure?.Invoke(Awaf.Core.Loc.T("无法打开“打开方式”对话框，请稍后重试。"));
            return false;
        }
    }
}

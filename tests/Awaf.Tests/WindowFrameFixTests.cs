using System.Runtime.InteropServices;
using Awaf.App;

namespace Awaf.Tests;

public sealed class WindowFrameFixTests
{
    const uint WS_OVERLAPPEDWINDOW = 0x00CF0000;
    const uint WS_CLIPCHILDREN = 0x02000000;
    const uint SWP_NOMOVE = 0x0002;
    const uint SWP_NOSIZE = 0x0001;
    const uint SWP_NOZORDER = 0x0004;
    const uint SWP_NOACTIVATE = 0x0010;
    const uint SWP_FRAMECHANGED = 0x0020;

    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateWindowExW(uint exStyle, string className, string windowName, uint style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll")]
    static extern bool DestroyWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

    [DllImport("user32.dll")]
    static extern bool GetClientRect(IntPtr hwnd, out RECT rect);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    static void RecalcFrame(IntPtr hwnd) =>
        SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);

    [Fact]
    public void FrameFix_MakesClientCoverWholeWindow_AndRestoresNativeFrameOnDispose()
    {
        if (!OperatingSystem.IsWindows()) return;
        IntPtr hwnd = CreateWindowExW(0, "STATIC", "awaf-frame-fix-test", WS_OVERLAPPEDWINDOW | WS_CLIPCHILDREN,
            0, 0, 420, 300, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        Assert.NotEqual(IntPtr.Zero, hwnd);
        try
        {
            RecalcFrame(hwnd);
            Assert.True(GetWindowRect(hwnd, out RECT windowBefore));
            Assert.True(GetClientRect(hwnd, out RECT clientBefore));
            int windowWidth = windowBefore.Right - windowBefore.Left;
            int windowHeight = windowBefore.Bottom - windowBefore.Top;
            // A stock WS_OVERLAPPEDWINDOW has a native resize/caption frame, so its client is smaller.
            Assert.True(clientBefore.Right < windowWidth || clientBefore.Bottom < windowHeight,
                $"expected native frame: client={clientBefore.Right}x{clientBefore.Bottom} window={windowWidth}x{windowHeight}");

            using (var fix = new MainWindowFrameFix(hwnd))
            {
                Assert.True(fix.Attach(), fix.AttachError);
                Assert.True(fix.IsAttached);
                Assert.True(fix.Attach()); // idempotent

                // A second fix on the same window is rejected while the first one is active.
                using (var duplicate = new MainWindowFrameFix(hwnd))
                    Assert.False(duplicate.Attach());

                RecalcFrame(hwnd);
                Assert.True(GetWindowRect(hwnd, out RECT windowAfter));
                Assert.True(GetClientRect(hwnd, out RECT clientAfter));
                Assert.Equal(windowAfter.Right - windowAfter.Left, clientAfter.Right);
                Assert.Equal(windowAfter.Bottom - windowAfter.Top, clientAfter.Bottom);
            }

            // Disposing removes the subclass, so the native frame comes back.
            RecalcFrame(hwnd);
            Assert.True(GetWindowRect(hwnd, out RECT windowFinal));
            Assert.True(GetClientRect(hwnd, out RECT clientFinal));
            Assert.True(clientFinal.Right < windowFinal.Right - windowFinal.Left || clientFinal.Bottom < windowFinal.Bottom - windowFinal.Top);
        }
        finally
        {
            DestroyWindow(hwnd);
        }
    }

    [Fact]
    public void FrameFix_RejectsMissingHandle_AndHeadlessStoreSafe()
    {
        using var fix = new MainWindowFrameFix(IntPtr.Zero);
        Assert.False(fix.Attach());
        Assert.False(fix.IsAttached);
        fix.Dispose(); // idempotent

        using var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false);
        Assert.False(store.EnsureMainWindowFrameFix());
        Assert.False(store.IsMainWindowFrameFixAttached);
        Assert.Equal(IntPtr.Zero, store.MainWindowFrameFixHandle);
    }
}

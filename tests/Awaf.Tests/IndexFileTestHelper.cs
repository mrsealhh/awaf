using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Awaf.Tests;

/// <summary>
/// Test helper that replaces an index file atomically (temp + unlink + rename), mirroring <c>FilenameIndex.Save</c>.
/// Plain in-place <see cref="File.WriteAllBytes"/> fails on Windows while a snapshot directly maps the file.
/// </summary>
internal static class IndexFileTestHelper
{
    public static void ReplaceFile(string path, byte[] bytes)
    {
        string tmp = path + "." + Environment.ProcessId + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllBytes(tmp, bytes);
        try
        {
            if (OperatingSystem.IsWindows() && File.Exists(path) && !TryPosixUnlink(path))
                throw new IOException("Unable to unlink mapped index file: " + path);
            File.Move(tmp, path, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct FileDispositionInfoEx
    {
        public uint Flags;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetFileInformationByHandle(
        SafeFileHandle hFile,
        int fileInformationClass,
        ref FileDispositionInfoEx lpFileInformation,
        uint dwBufferSize);

    static bool TryPosixUnlink(string path)
    {
        try
        {
            using SafeFileHandle handle = CreateFileW(
                path,
                dwDesiredAccess: 0x00010000u,
                dwShareMode: 0x7u,
                IntPtr.Zero,
                dwCreationDisposition: 3u,
                dwFlagsAndAttributes: 0x80u,
                IntPtr.Zero);
            if (handle.IsInvalid) return false;
            var info = new FileDispositionInfoEx { Flags = 0x3u };
            return SetFileInformationByHandle(handle, 21, ref info, (uint)Marshal.SizeOf<FileDispositionInfoEx>());
        }
        catch
        {
            return false;
        }
    }
}

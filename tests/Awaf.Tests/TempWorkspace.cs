using System.Text;

namespace Awaf.Tests;

internal sealed class TempWorkspace : IDisposable
{
    public string Root { get; }

    public TempWorkspace(string label = "case")
    {
        Root = Path.Combine(Path.GetTempPath(), "awaf-tests", label + "-" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(Root);
    }

    public string PathOf(string relative) => Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));

    public string Dir(string relative)
    {
        string path = PathOf(relative);
        Directory.CreateDirectory(path);
        return path;
    }

    public string Write(string relative, string content = "hello")
    {
        string path = PathOf(relative);
        string? parent = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
        File.WriteAllText(path, content, new UTF8Encoding(false));
        return path;
    }

    public string WriteBytes(string relative, byte[] content)
    {
        string path = PathOf(relative);
        string? parent = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
        File.WriteAllBytes(path, content);
        return path;
    }

    public void Dispose()
    {
        try
        {
            if (!Directory.Exists(Root)) return;
            foreach (string file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
            {
                try { File.SetAttributes(file, FileAttributes.Normal); } catch { }
            }
            foreach (string dir in Directory.EnumerateDirectories(Root, "*", SearchOption.AllDirectories))
            {
                try { File.SetAttributes(dir, FileAttributes.Directory); } catch { }
            }
            Directory.Delete(Root, recursive: true);
        }
        catch
        {
            // Best-effort cleanup of temp test data.
        }
    }

    public static async Task WaitAsync(Func<bool> condition, int timeoutMs = 6000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!condition() && sw.ElapsedMilliseconds < timeoutMs)
            await Task.Delay(20);
    }
}

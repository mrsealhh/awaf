using Awaf.Core;

namespace Studio.Sample;

public static class OrbitDemo
{
    public static string Describe(FileEntry entry) =>
        entry.IsDirectory
            ? $"文件夹 · {entry.Modified:yyyy-MM-dd}"
            : $"{entry.TypeName} · {Formatting.Size(entry.Size)}";
}

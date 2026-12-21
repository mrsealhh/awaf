namespace Awaf.Core;

public enum SortColumn { Name, Modified, Type, Size }

public sealed record FileListOptions(
    bool ShowHidden = false,
    SortColumn SortColumn = SortColumn.Name,
    bool SortDescending = false,
    bool FoldersFirst = true,
    string? Filter = null);

public static class FileSorter
{
    public static List<FileEntry> Apply(IReadOnlyList<FileEntry> entries, FileListOptions options)
    {
        string[] tokens = SplitFilter(options.Filter);
        var list = new List<FileEntry>(entries.Count);
        for (int i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (Matches(entry, tokens)) list.Add(entry);
        }
        list.Sort((a, b) => Compare(a, b, options));
        return list;
    }

    public static bool Matches(FileEntry entry, string[] tokens)
    {
        if (tokens.Length == 0) return true;
        for (int t = 0; t < tokens.Length; t++)
        {
            if (!entry.Name.Contains(tokens[t], StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }

    public static string[] SplitFilter(string? filter) =>
        string.IsNullOrWhiteSpace(filter) ? [] : filter.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static int Compare(FileEntry a, FileEntry b, FileListOptions options)
    {
        if (options.FoldersFirst && a.IsDirectory != b.IsDirectory) return a.IsDirectory ? -1 : 1;
        int result = options.SortColumn switch
        {
            SortColumn.Modified => a.Modified.CompareTo(b.Modified),
            SortColumn.Size => (a.IsDirectory ? 0 : a.Size).CompareTo(b.IsDirectory ? 0 : b.Size),
            SortColumn.Type => string.Compare(a.TypeName, b.TypeName, StringComparison.CurrentCultureIgnoreCase),
            _ => NaturalStringComparer.Instance.Compare(a.Name, b.Name),
        };
        if (result == 0 && options.SortColumn != SortColumn.Name)
            result = NaturalStringComparer.Instance.Compare(a.Name, b.Name);
        return options.SortDescending ? -result : result;
    }
}

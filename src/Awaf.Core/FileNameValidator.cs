namespace Awaf.Core;

public static class FileNameValidator
{
    static readonly char[] s_invalid = Path.GetInvalidFileNameChars();
    static readonly HashSet<string> s_reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public static bool TryValidate(string? name, out string error)
    {
        error = "";
        string value = name ?? "";
        if (value.Length == 0) { error = Awaf.Core.Loc.T("名称不能为空。"); return false; }
        if (value is "." or "..") { error = Awaf.Core.Loc.T("名称不能是 . 或 ..。"); return false; }
        if (value.IndexOfAny(s_invalid) >= 0) { error = Awaf.Core.Loc.T("名称包含不允许的字符。"); return false; }
        if (value.EndsWith(' ') || value.EndsWith('.')) { error = Awaf.Core.Loc.T("名称不能以空格或句点结尾。"); return false; }
        string stem = value.Split('.')[0];
        if (s_reserved.Contains(stem)) { error = Awaf.Core.Loc.T("该名称是 Windows 保留名称。"); return false; }
        if (value.Length > 255) { error = Awaf.Core.Loc.T("名称过长。"); return false; }
        return true;
    }

    public static bool TryValidateFolderName(string? name, out string error) => TryValidate(name, out error);

    public static string DefaultName(string prefix, string? extension = null)
    {
        string ext = extension is null ? "" : extension.StartsWith('.') ? extension : "." + extension;
        if (!PathUtil.Exists(prefix + ext)) return prefix + ext;
        for (int n = 2; n < 100000; n++)
        {
            string candidate = $"{prefix} ({n}){ext}";
            if (!PathUtil.Exists(candidate)) return candidate;
        }
        return $"{prefix} ({Guid.NewGuid():N}){ext}";
    }
}

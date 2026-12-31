namespace Awaf.Core;

public sealed record FileEntry(
    string Path,
    string Name,
    string? Extension,
    bool IsDirectory,
    bool IsHidden,
    bool IsSystem,
    bool IsReparsePoint,
    long Size,
    DateTime Modified,
    DateTime Created,
    FileKind Kind,
    string? LinkTarget = null)
{
    public string TypeName => FileClassifier.TypeName(Kind, Extension, IsDirectory);

    /// <summary>Name shown in the UI, optionally without the extension (folders never have one).</summary>
    public string DisplayName(bool showExtensions) => FileClassifier.DisplayName(Name, Extension, IsDirectory, showExtensions);

    public string ExtensionLabel => string.IsNullOrEmpty(Extension)
        ? (IsDirectory ? "DIR" : "FILE")
        : Extension.TrimStart('.').ToUpperInvariant() is { Length: > 4 } tag ? tag[..4] : Extension.TrimStart('.').ToUpperInvariant();
}

/// <summary>Classifies files by extension for icons, type labels and preview routing.</summary>
public static class FileClassifier
{
    static readonly Dictionary<string, FileKind> s_kinds = new(StringComparer.OrdinalIgnoreCase)
    {
        // Documents
        [".pdf"] = FileKind.Pdf,
        [".doc"] = FileKind.Document, [".docx"] = FileKind.Document, [".rtf"] = FileKind.Document, [".odt"] = FileKind.Document,
        [".xls"] = FileKind.Spreadsheet, [".xlsx"] = FileKind.Spreadsheet, [".xlsm"] = FileKind.Spreadsheet, [".ods"] = FileKind.Spreadsheet,
        [".csv"] = FileKind.Spreadsheet, [".tsv"] = FileKind.Spreadsheet,
        [".ppt"] = FileKind.Presentation, [".pptx"] = FileKind.Presentation, [".odp"] = FileKind.Presentation, [".key"] = FileKind.Presentation,
        [".md"] = FileKind.Markdown, [".markdown"] = FileKind.Markdown, [".mdx"] = FileKind.Markdown,
        [".txt"] = FileKind.Text, [".log"] = FileKind.Text, [".nfo"] = FileKind.Text, [".srt"] = FileKind.Text, [".vtt"] = FileKind.Text,
        [".epub"] = FileKind.Ebook, [".mobi"] = FileKind.Ebook, [".azw3"] = FileKind.Ebook,

        // Images and vectors
        [".png"] = FileKind.Image, [".jpg"] = FileKind.Image, [".jpeg"] = FileKind.Image, [".jfif"] = FileKind.Image,
        [".gif"] = FileKind.Image, [".webp"] = FileKind.Image, [".bmp"] = FileKind.Image, [".ico"] = FileKind.Image,
        [".tif"] = FileKind.Image, [".tiff"] = FileKind.Image, [".heic"] = FileKind.Image, [".heif"] = FileKind.Image,
        [".avif"] = FileKind.Image, [".jxl"] = FileKind.Image, [".raw"] = FileKind.Image, [".cr2"] = FileKind.Image,
        [".cr3"] = FileKind.Image, [".nef"] = FileKind.Image, [".arw"] = FileKind.Image, [".dng"] = FileKind.Image,
        [".raf"] = FileKind.Image, [".orf"] = FileKind.Image, [".rw2"] = FileKind.Image,
        [".svg"] = FileKind.Vector, [".ai"] = FileKind.Vector, [".eps"] = FileKind.Vector,

        // Media
        [".mp4"] = FileKind.Video, [".m4v"] = FileKind.Video, [".mkv"] = FileKind.Video, [".mov"] = FileKind.Video,
        [".avi"] = FileKind.Video, [".wmv"] = FileKind.Video, [".webm"] = FileKind.Video, [".flv"] = FileKind.Video,
        [".mpg"] = FileKind.Video, [".mpeg"] = FileKind.Video, [".m2ts"] = FileKind.Video, [".3gp"] = FileKind.Video,
        [".mp3"] = FileKind.Audio, [".wav"] = FileKind.Audio, [".flac"] = FileKind.Audio, [".aac"] = FileKind.Audio,
        [".ogg"] = FileKind.Audio, [".oga"] = FileKind.Audio, [".m4a"] = FileKind.Audio, [".wma"] = FileKind.Audio,
        [".opus"] = FileKind.Audio, [".aiff"] = FileKind.Audio, [".mid"] = FileKind.Audio,

        // Archives and images
        [".zip"] = FileKind.Archive, [".7z"] = FileKind.Archive, [".rar"] = FileKind.Archive, [".tar"] = FileKind.Archive,
        [".gz"] = FileKind.Archive, [".tgz"] = FileKind.Archive, [".bz2"] = FileKind.Archive, [".xz"] = FileKind.Archive,
        [".zst"] = FileKind.Archive, [".cab"] = FileKind.Archive, [".iso"] = FileKind.Archive, [".wim"] = FileKind.Archive,

        // Source code
        [".cs"] = FileKind.Code, [".csx"] = FileKind.Code, [".fs"] = FileKind.Code, [".fsx"] = FileKind.Code, [".vb"] = FileKind.Code,
        [".java"] = FileKind.Code, [".kt"] = FileKind.Code, [".kts"] = FileKind.Code, [".py"] = FileKind.Code, [".pyw"] = FileKind.Code,
        [".js"] = FileKind.Code, [".jsx"] = FileKind.Code, [".mjs"] = FileKind.Code, [".cjs"] = FileKind.Code,
        [".ts"] = FileKind.Code, [".tsx"] = FileKind.Code, [".go"] = FileKind.Code, [".rs"] = FileKind.Code,
        [".c"] = FileKind.Code, [".h"] = FileKind.Code, [".cc"] = FileKind.Code, [".cpp"] = FileKind.Code, [".cxx"] = FileKind.Code,
        [".hpp"] = FileKind.Code, [".swift"] = FileKind.Code, [".rb"] = FileKind.Code, [".php"] = FileKind.Code,
        [".lua"] = FileKind.Code, [".dart"] = FileKind.Code, [".html"] = FileKind.Code, [".htm"] = FileKind.Code,
        [".css"] = FileKind.Code, [".scss"] = FileKind.Code, [".sass"] = FileKind.Code, [".less"] = FileKind.Code,
        [".vue"] = FileKind.Code, [".svelte"] = FileKind.Code, [".sql"] = FileKind.Code, [".sh"] = FileKind.Code,
        [".bash"] = FileKind.Code, [".zsh"] = FileKind.Code, [".ps1"] = FileKind.Code, [".psm1"] = FileKind.Code,
        [".bat"] = FileKind.Code, [".cmd"] = FileKind.Code, [".asm"] = FileKind.Code, [".razor"] = FileKind.Code,
        [".awaui"] = FileKind.Code,

        // Configuration and project files
        [".json"] = FileKind.Config, [".jsonc"] = FileKind.Config, [".yaml"] = FileKind.Config, [".yml"] = FileKind.Config,
        [".toml"] = FileKind.Config, [".xml"] = FileKind.Config, [".ini"] = FileKind.Config, [".cfg"] = FileKind.Config,
        [".conf"] = FileKind.Config, [".env"] = FileKind.Config, [".editorconfig"] = FileKind.Config, [".gitignore"] = FileKind.Config,
        [".gitattributes"] = FileKind.Config, [".sln"] = FileKind.Config, [".slnx"] = FileKind.Config, [".csproj"] = FileKind.Config,
        [".fsproj"] = FileKind.Config, [".vbproj"] = FileKind.Config, [".props"] = FileKind.Config, [".targets"] = FileKind.Config,
        [".lock"] = FileKind.Config, [".npmrc"] = FileKind.Config, [".dockerignore"] = FileKind.Config,
        [".dockerfile"] = FileKind.Config, [".gradle"] = FileKind.Config, [".cmake"] = FileKind.Config, [".plist"] = FileKind.Config,

        // Programs, shortcuts, fonts, databases, design tools
        [".exe"] = FileKind.Executable, [".msi"] = FileKind.Executable, [".com"] = FileKind.Executable, [".appx"] = FileKind.Executable,
        [".msix"] = FileKind.Executable, [".dll"] = FileKind.Executable, [".sys"] = FileKind.Executable, [".scr"] = FileKind.Executable,
        [".lnk"] = FileKind.Shortcut, [".url"] = FileKind.Shortcut,
        [".ttf"] = FileKind.Font, [".otf"] = FileKind.Font, [".ttc"] = FileKind.Font, [".woff"] = FileKind.Font, [".woff2"] = FileKind.Font,
        [".db"] = FileKind.Database, [".sqlite"] = FileKind.Database, [".sqlite3"] = FileKind.Database, [".mdb"] = FileKind.Database,
        [".accdb"] = FileKind.Database, [".mdf"] = FileKind.Database, [".ldf"] = FileKind.Database,
        [".psd"] = FileKind.Design, [".psb"] = FileKind.Design, [".fig"] = FileKind.Design, [".sketch"] = FileKind.Design,
        [".xd"] = FileKind.Design, [".blend"] = FileKind.Design, [".obj"] = FileKind.Design, [".fbx"] = FileKind.Design,
        [".glb"] = FileKind.Design, [".gltf"] = FileKind.Design, [".stl"] = FileKind.Design, [".3ds"] = FileKind.Design,
    };

    static readonly HashSet<string> s_textExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".csx", ".fs", ".vb", ".java", ".kt", ".py", ".js", ".jsx", ".mjs", ".ts", ".tsx", ".go", ".rs", ".c", ".h",
        ".cc", ".cpp", ".hpp", ".swift", ".rb", ".php", ".lua", ".dart", ".html", ".htm", ".css", ".scss", ".less", ".vue",
        ".svelte", ".sql", ".sh", ".bash", ".zsh", ".ps1", ".psm1", ".bat", ".cmd", ".asm", ".razor", ".awaui", ".json",
        ".jsonc", ".yaml", ".yml", ".toml", ".xml", ".ini", ".cfg", ".conf", ".env", ".editorconfig", ".gitignore",
        ".gitattributes", ".sln", ".slnx", ".csproj", ".props", ".targets", ".lock", ".npmrc", ".txt", ".log", ".nfo",
        ".srt", ".vtt", ".md", ".markdown", ".mdx", ".svg", ".csv", ".tsv", ".cmake", ".gradle", ".plist", ".dockerfile",
    };

    // Inline raster formats decoded by AwAUI's image pipeline (thumbnails and Quick Look).
    static readonly HashSet<string> s_imageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".jfif", ".gif", ".webp", ".bmp", ".ico",
    };

    public static FileKind Classify(string name, bool isDirectory)
    {
        if (isDirectory) return FileKind.Folder;
        string ext = Path.GetExtension(name);
        if (string.IsNullOrEmpty(ext)) return FileKind.Other;
        return s_kinds.TryGetValue(ext, out var kind) ? kind : FileKind.Other;
    }

    public static bool IsTextLike(string name)
    {
        string ext = Path.GetExtension(name);
        return ext.Length > 0 && s_textExtensions.Contains(ext);
    }

    public static bool IsPreviewableRasterImage(string name)
    {
        string ext = Path.GetExtension(name);
        return ext.Length > 0 && s_imageExtensions.Contains(ext);
    }

    public static string TypeName(FileKind kind, string? extension, bool isDirectory)
    {
        if (isDirectory) return Awaf.Core.Loc.T("文件夹");
        string ext = (extension ?? "").ToLowerInvariant();
        return ext switch
        {
            ".md" or ".markdown" or ".mdx" => Awaf.Core.Loc.T("Markdown 文档"),
            ".txt" => Awaf.Core.Loc.T("文本文档"),
            ".log" => Awaf.Core.Loc.T("日志文件"),
            ".pdf" => Awaf.Core.Loc.T("PDF 文档"),
            ".doc" or ".docx" or ".rtf" or ".odt" => Awaf.Core.Loc.T("Word 文档"),
            ".xls" or ".xlsx" or ".xlsm" or ".ods" => Awaf.Core.Loc.T("Excel 工作表"),
            ".csv" => Awaf.Core.Loc.T("CSV 文件"),
            ".ppt" or ".pptx" or ".odp" or ".key" => Awaf.Core.Loc.T("演示文稿"),
            ".png" => Awaf.Core.Loc.T("PNG 图像"),
            ".jpg" or ".jpeg" or ".jfif" => Awaf.Core.Loc.T("JPEG 图像"),
            ".gif" => Awaf.Core.Loc.T("GIF 图像"),
            ".webp" => Awaf.Core.Loc.T("WebP 图像"),
            ".bmp" => Awaf.Core.Loc.T("BMP 图像"),
            ".ico" => Awaf.Core.Loc.T("图标"),
            ".svg" => Awaf.Core.Loc.T("SVG 矢量图"),
            ".mp4" or ".m4v" => Awaf.Core.Loc.T("MP4 视频"),
            ".mkv" => Awaf.Core.Loc.T("MKV 视频"),
            ".mov" => Awaf.Core.Loc.T("QuickTime 视频"),
            ".avi" => Awaf.Core.Loc.T("AVI 视频"),
            ".webm" => Awaf.Core.Loc.T("WebM 视频"),
            ".mp3" => Awaf.Core.Loc.T("MP3 音频"),
            ".wav" => Awaf.Core.Loc.T("WAV 音频"),
            ".flac" => Awaf.Core.Loc.T("FLAC 音频"),
            ".m4a" => Awaf.Core.Loc.T("M4A 音频"),
            ".zip" => Awaf.Core.Loc.T("ZIP 压缩文件"),
            ".7z" => Awaf.Core.Loc.T("7Z 压缩文件"),
            ".rar" => Awaf.Core.Loc.T("RAR 压缩文件"),
            ".tar" => Awaf.Core.Loc.T("TAR 归档"),
            ".gz" => Awaf.Core.Loc.T("GZIP 压缩文件"),
            ".iso" => Awaf.Core.Loc.T("光盘映像"),
            ".cs" => Awaf.Core.Loc.T("C# 源文件"),
            ".fs" => Awaf.Core.Loc.T("F# 源文件"),
            ".vb" => Awaf.Core.Loc.T("VB 源文件"),
            ".py" => Awaf.Core.Loc.T("Python 源文件"),
            ".js" or ".mjs" or ".cjs" => Awaf.Core.Loc.T("JavaScript 文件"),
            ".jsx" => Awaf.Core.Loc.T("React JSX 文件"),
            ".ts" => Awaf.Core.Loc.T("TypeScript 文件"),
            ".tsx" => Awaf.Core.Loc.T("React TSX 文件"),
            ".java" => Awaf.Core.Loc.T("Java 源文件"),
            ".rs" => Awaf.Core.Loc.T("Rust 源文件"),
            ".go" => Awaf.Core.Loc.T("Go 源文件"),
            ".cpp" or ".cc" or ".cxx" => Awaf.Core.Loc.T("C++ 源文件"),
            ".c" => Awaf.Core.Loc.T("C 源文件"),
            ".h" or ".hpp" => Awaf.Core.Loc.T("C/C++ 头文件"),
            ".html" or ".htm" => Awaf.Core.Loc.T("HTML 文档"),
            ".css" => Awaf.Core.Loc.T("CSS 样式表"),
            ".scss" or ".sass" or ".less" => Awaf.Core.Loc.T("样式表"),
            ".vue" => Awaf.Core.Loc.T("Vue 组件"),
            ".swift" => Awaf.Core.Loc.T("Swift 源文件"),
            ".rb" => Awaf.Core.Loc.T("Ruby 源文件"),
            ".php" => Awaf.Core.Loc.T("PHP 源文件"),
            ".sql" => Awaf.Core.Loc.T("SQL 脚本"),
            ".sh" or ".bash" or ".zsh" => Awaf.Core.Loc.T("Shell 脚本"),
            ".ps1" or ".psm1" => Awaf.Core.Loc.T("PowerShell 脚本"),
            ".bat" or ".cmd" => Awaf.Core.Loc.T("批处理文件"),
            ".awaui" => Awaf.Core.Loc.T("AwAUI 组件"),
            ".json" => Awaf.Core.Loc.T("JSON 文件"),
            ".jsonc" => Awaf.Core.Loc.T("JSONC 文件"),
            ".yaml" or ".yml" => Awaf.Core.Loc.T("YAML 文件"),
            ".toml" => Awaf.Core.Loc.T("TOML 文件"),
            ".xml" => Awaf.Core.Loc.T("XML 文档"),
            ".ini" or ".cfg" or ".conf" or ".env" => Awaf.Core.Loc.T("配置文件"),
            ".sln" or ".slnx" => Awaf.Core.Loc.T("Visual Studio 解决方案"),
            ".csproj" => Awaf.Core.Loc.T("C# 项目文件"),
            ".exe" => Awaf.Core.Loc.T("应用程序"),
            ".msi" => Awaf.Core.Loc.T("Windows 安装包"),
            ".dll" => Awaf.Core.Loc.T("应用程序扩展"),
            ".lnk" => Awaf.Core.Loc.T("快捷方式"),
            ".url" => Awaf.Core.Loc.T("Internet 快捷方式"),
            ".ttf" or ".otf" or ".ttc" => Awaf.Core.Loc.T("字体文件"),
            ".woff" or ".woff2" => Awaf.Core.Loc.T("Web 字体"),
            ".db" or ".sqlite" or ".sqlite3" => Awaf.Core.Loc.T("数据库文件"),
            ".psd" or ".psb" => Awaf.Core.Loc.T("Photoshop 文档"),
            ".fig" => Awaf.Core.Loc.T("Figma 文件"),
            ".sketch" => Awaf.Core.Loc.T("Sketch 文件"),
            ".blend" => Awaf.Core.Loc.T("Blender 文件"),
            ".epub" => Awaf.Core.Loc.T("EPUB 电子书"),
            _ => kind switch
            {
                FileKind.Code => Awaf.Core.Loc.T("源代码文件"),
                FileKind.Config => Awaf.Core.Loc.T("配置文件"),
                FileKind.Text => Awaf.Core.Loc.T("文本文档"),
                FileKind.Document => Awaf.Core.Loc.T("文档"),
                FileKind.Image => Awaf.Core.Loc.T("图像"),
                FileKind.Video => Awaf.Core.Loc.T("视频"),
                FileKind.Audio => Awaf.Core.Loc.T("音频"),
                FileKind.Archive => Awaf.Core.Loc.T("压缩文件"),
                FileKind.Executable => Awaf.Core.Loc.T("应用程序"),
                FileKind.Font => Awaf.Core.Loc.T("字体文件"),
                FileKind.Design => Awaf.Core.Loc.T("设计文件"),
                _ => ext.Length > 1 ? ext.TrimStart('.').ToUpperInvariant() + Awaf.Core.Loc.T(" 文件") : Awaf.Core.Loc.T("文件"),
            },
        };
    }

    public static string DisplayName(string name, string? extension, bool isDirectory, bool showExtensions)
    {
        if (isDirectory || showExtensions || string.IsNullOrEmpty(extension)) return name;
        if (extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase) || extension.Equals(".url", StringComparison.OrdinalIgnoreCase)) return name;
        if (name.Length <= extension.Length) return name;
        return name[..^extension.Length];
    }
}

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
        if (isDirectory) return "文件夹";
        string ext = (extension ?? "").ToLowerInvariant();
        return ext switch
        {
            ".md" or ".markdown" or ".mdx" => "Markdown 文档",
            ".txt" => "文本文档",
            ".log" => "日志文件",
            ".pdf" => "PDF 文档",
            ".doc" or ".docx" or ".rtf" or ".odt" => "Word 文档",
            ".xls" or ".xlsx" or ".xlsm" or ".ods" => "Excel 工作表",
            ".csv" => "CSV 文件",
            ".ppt" or ".pptx" or ".odp" or ".key" => "演示文稿",
            ".png" => "PNG 图像",
            ".jpg" or ".jpeg" or ".jfif" => "JPEG 图像",
            ".gif" => "GIF 图像",
            ".webp" => "WebP 图像",
            ".bmp" => "BMP 图像",
            ".ico" => "图标",
            ".svg" => "SVG 矢量图",
            ".mp4" or ".m4v" => "MP4 视频",
            ".mkv" => "MKV 视频",
            ".mov" => "QuickTime 视频",
            ".avi" => "AVI 视频",
            ".webm" => "WebM 视频",
            ".mp3" => "MP3 音频",
            ".wav" => "WAV 音频",
            ".flac" => "FLAC 音频",
            ".m4a" => "M4A 音频",
            ".zip" => "ZIP 压缩文件",
            ".7z" => "7Z 压缩文件",
            ".rar" => "RAR 压缩文件",
            ".tar" => "TAR 归档",
            ".gz" => "GZIP 压缩文件",
            ".iso" => "光盘映像",
            ".cs" => "C# 源文件",
            ".fs" => "F# 源文件",
            ".vb" => "VB 源文件",
            ".py" => "Python 源文件",
            ".js" or ".mjs" or ".cjs" => "JavaScript 文件",
            ".jsx" => "React JSX 文件",
            ".ts" => "TypeScript 文件",
            ".tsx" => "React TSX 文件",
            ".java" => "Java 源文件",
            ".rs" => "Rust 源文件",
            ".go" => "Go 源文件",
            ".cpp" or ".cc" or ".cxx" => "C++ 源文件",
            ".c" => "C 源文件",
            ".h" or ".hpp" => "C/C++ 头文件",
            ".html" or ".htm" => "HTML 文档",
            ".css" => "CSS 样式表",
            ".scss" or ".sass" or ".less" => "样式表",
            ".vue" => "Vue 组件",
            ".swift" => "Swift 源文件",
            ".rb" => "Ruby 源文件",
            ".php" => "PHP 源文件",
            ".sql" => "SQL 脚本",
            ".sh" or ".bash" or ".zsh" => "Shell 脚本",
            ".ps1" or ".psm1" => "PowerShell 脚本",
            ".bat" or ".cmd" => "批处理文件",
            ".awaui" => "AwAUI 组件",
            ".json" => "JSON 文件",
            ".jsonc" => "JSONC 文件",
            ".yaml" or ".yml" => "YAML 文件",
            ".toml" => "TOML 文件",
            ".xml" => "XML 文档",
            ".ini" or ".cfg" or ".conf" or ".env" => "配置文件",
            ".sln" or ".slnx" => "Visual Studio 解决方案",
            ".csproj" => "C# 项目文件",
            ".exe" => "应用程序",
            ".msi" => "Windows 安装包",
            ".dll" => "应用程序扩展",
            ".lnk" => "快捷方式",
            ".url" => "Internet 快捷方式",
            ".ttf" or ".otf" or ".ttc" => "字体文件",
            ".woff" or ".woff2" => "Web 字体",
            ".db" or ".sqlite" or ".sqlite3" => "数据库文件",
            ".psd" or ".psb" => "Photoshop 文档",
            ".fig" => "Figma 文件",
            ".sketch" => "Sketch 文件",
            ".blend" => "Blender 文件",
            ".epub" => "EPUB 电子书",
            _ => kind switch
            {
                FileKind.Code => "源代码文件",
                FileKind.Config => "配置文件",
                FileKind.Text => "文本文档",
                FileKind.Document => "文档",
                FileKind.Image => "图像",
                FileKind.Video => "视频",
                FileKind.Audio => "音频",
                FileKind.Archive => "压缩文件",
                FileKind.Executable => "应用程序",
                FileKind.Font => "字体文件",
                FileKind.Design => "设计文件",
                _ => ext.Length > 1 ? ext.TrimStart('.').ToUpperInvariant() + " 文件" : "文件",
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

using AwAUI.Icons.Lucide;
using AwAUI.Svg;
using Awaf.Core;

namespace Awaf.App;

/// <summary>Curated vector icon set. Lucide supplies the shared subset; the rest follow the same 24px stroke grid.</summary>
public static class UiIcons
{
    static SvgDocument Stroke(string body) =>
        SvgDocument.Parse("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linecap=\"round\" stroke-linejoin=\"round\">" + body + "</svg>");

    static SvgDocument Fill(string body) =>
        SvgDocument.Parse("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 24 24\" fill=\"currentColor\">" + body + "</svg>");

    public static SvgDocument Search => LucideIcons.Search;
    public static SvgDocument Refresh => LucideIcons.RefreshCw;
    public static SvgDocument Sun => LucideIcons.Sun;
    public static SvgDocument Moon => LucideIcons.Moon;
    public static SvgDocument Settings => LucideIcons.Settings;
    public static SvgDocument Minus => LucideIcons.Minus;
    public static SvgDocument Close => LucideIcons.X;
    public static SvgDocument ChevronDown => LucideIcons.ChevronDown;
    public static SvgDocument ChevronRight => LucideIcons.ChevronRight;
    public static SvgDocument ChevronLeft => LucideIcons.ChevronLeft;
    public static SvgDocument ChevronUp => LucideIcons.ChevronUp;
    public static SvgDocument Copy => LucideIcons.Copy;
    public static SvgDocument Folder => LucideIcons.Folder;
    public static SvgDocument Plus => LucideIcons.Plus;
    public static SvgDocument Ellipsis => LucideIcons.Ellipsis;
    public static SvgDocument Info => LucideIcons.Info;
    public static SvgDocument Check => LucideIcons.Check;

    static readonly Lazy<SvgDocument> s_arrowLeft = new(static () => Stroke("<path d=\"M19 12H5M12 19l-7-7 7-7\"/>"), isThreadSafe: true);
    public static SvgDocument ArrowLeft => s_arrowLeft.Value;
    static readonly Lazy<SvgDocument> s_arrowRight = new(static () => Stroke("<path d=\"M5 12h14M12 5l7 7-7 7\"/>"), isThreadSafe: true);
    public static SvgDocument ArrowRight => s_arrowRight.Value;
    static readonly Lazy<SvgDocument> s_arrowUp = new(static () => Stroke("<path d=\"M12 19V5M5 12l7-7 7 7\"/>"), isThreadSafe: true);
    public static SvgDocument ArrowUp => s_arrowUp.Value;
    static readonly Lazy<SvgDocument> s_arrowDown = new(static () => Stroke("<path d=\"M12 5v14M5 12l7 7 7-7\"/>"), isThreadSafe: true);
    public static SvgDocument ArrowDown => s_arrowDown.Value;
    static readonly Lazy<SvgDocument> s_arrowUpDown = new(static () => Stroke("<path d=\"M8 4v16M4 8l4-4 4 4M16 20V4M12 16l4 4 4-4\"/>"), isThreadSafe: true);
    public static SvgDocument ArrowUpDown => s_arrowUpDown.Value;
    static readonly Lazy<SvgDocument> s_home = new(static () => Stroke("<path d=\"M3 10.5 12 3l9 7.5\"/><path d=\"M5 9.5V21h14V9.5\"/><path d=\"M9.5 21v-6h5v6\"/>"), isThreadSafe: true);
    public static SvgDocument Home => s_home.Value;
    static readonly Lazy<SvgDocument> s_clock = new(static () => Stroke("<circle cx=\"12\" cy=\"12\" r=\"9\"/><path d=\"M12 7v5l3 2\"/>"), isThreadSafe: true);
    public static SvgDocument Clock => s_clock.Value;
    static readonly Lazy<SvgDocument> s_download = new(static () => Stroke("<path d=\"M12 3v13M7 11l5 5 5-5M5 20h14\"/>"), isThreadSafe: true);
    public static SvgDocument Download => s_download.Value;
    static readonly Lazy<SvgDocument> s_desktop = new(static () => Stroke("<rect x=\"3\" y=\"4\" width=\"18\" height=\"12\" rx=\"2\"/><path d=\"M8 20h8M12 16v4\"/>"), isThreadSafe: true);
    public static SvgDocument Desktop => s_desktop.Value;
    static readonly Lazy<SvgDocument> s_image = new(static () => Stroke("<rect x=\"3\" y=\"4\" width=\"18\" height=\"16\" rx=\"2\"/><circle cx=\"8.5\" cy=\"9.5\" r=\"1.5\"/><path d=\"M21 15l-5-5L5 20\"/>"), isThreadSafe: true);
    public static SvgDocument Image => s_image.Value;
    static readonly Lazy<SvgDocument> s_imageOff = new(static () => Stroke("<path d=\"M3 3l18 18M10.5 5H19a2 2 0 0 1 2 2v8.5M21 19a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V7c0-.7.3-1.3.9-1.7\"/><circle cx=\"8.5\" cy=\"9.5\" r=\"1.5\"/>"), isThreadSafe: true);
    public static SvgDocument ImageOff => s_imageOff.Value;
    static readonly Lazy<SvgDocument> s_music = new(static () => Stroke("<path d=\"M9 18V5l11-2v13\"/><circle cx=\"6\" cy=\"18\" r=\"3\"/><circle cx=\"17\" cy=\"16\" r=\"3\"/>"), isThreadSafe: true);
    public static SvgDocument Music => s_music.Value;
    static readonly Lazy<SvgDocument> s_video = new(static () => Stroke("<rect x=\"3\" y=\"6\" width=\"13\" height=\"12\" rx=\"2\"/><path d=\"M16 10l5-3v10l-5-3z\"/>"), isThreadSafe: true);
    public static SvgDocument Video => s_video.Value;
    static readonly Lazy<SvgDocument> s_film = new(static () => Stroke("<rect x=\"3\" y=\"4\" width=\"18\" height=\"16\" rx=\"2\"/><path d=\"M7 4v16M17 4v16M3 9h4M3 15h4M17 9h4M17 15h4\"/>"), isThreadSafe: true);
    public static SvgDocument Film => s_film.Value;
    static readonly Lazy<SvgDocument> s_file = new(static () => Stroke("<path d=\"M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8z\"/><path d=\"M14 3v5h5\"/>"), isThreadSafe: true);
    public static SvgDocument File => s_file.Value;
    static readonly Lazy<SvgDocument> s_fileText = new(static () => Stroke("<path d=\"M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8z\"/><path d=\"M14 3v5h5M9 13h6M9 17h6M9 9h2\"/>"), isThreadSafe: true);
    public static SvgDocument FileText => s_fileText.Value;
    static readonly Lazy<SvgDocument> s_fileCode = new(static () => Stroke("<path d=\"M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8z\"/><path d=\"M14 3v5h5M10 13l-2 2 2 2M14 13l2 2-2 2\"/>"), isThreadSafe: true);
    public static SvgDocument FileCode => s_fileCode.Value;
    static readonly Lazy<SvgDocument> s_fileCog = new(static () => Stroke("<path d=\"M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h5\"/><path d=\"M14 3v5h5M19 13a3 3 0 1 0-2.99 3\"/><circle cx=\"18\" cy=\"17\" r=\"2\"/><path d=\"M18 13v2M18 19v2M14 17h2M20 17h2\"/>"), isThreadSafe: true);
    public static SvgDocument FileCog => s_fileCog.Value;
    static readonly Lazy<SvgDocument> s_fileSpreadsheet = new(static () => Stroke("<path d=\"M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8z\"/><path d=\"M14 3v5h5M8 12h8M8 16h8M11 12v8\"/>"), isThreadSafe: true);
    public static SvgDocument FileSpreadsheet => s_fileSpreadsheet.Value;
    static readonly Lazy<SvgDocument> s_filePdf = new(static () => Stroke("<path d=\"M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8z\"/><path d=\"M14 3v5h5\"/><path d=\"M8.5 17.5c2-1 3-5 2-6.5-.6-.8-1.3.2-.8 2 .7 2.2 3.1 4.8 5.8 4.3\"/>"), isThreadSafe: true);
    public static SvgDocument FilePdf => s_filePdf.Value;
    static readonly Lazy<SvgDocument> s_fileArchive = new(static () => Stroke("<path d=\"M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8z\"/><path d=\"M14 3v5h5M10 7h2M10 10h2M10 13h2M10 16h2\"/>"), isThreadSafe: true);
    public static SvgDocument FileArchive => s_fileArchive.Value;
    static readonly Lazy<SvgDocument> s_fileType = new(static () => Stroke("<path d=\"M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8z\"/><path d=\"M14 3v5h5M8.5 14h7M12 14v5\"/>"), isThreadSafe: true);
    public static SvgDocument FileType => s_fileType.Value;
    static readonly Lazy<SvgDocument> s_book = new(static () => Stroke("<path d=\"M4 5a2 2 0 0 1 2-2h13v16H6a2 2 0 0 0-2 2z\"/><path d=\"M6 21h13M8 7h7\"/>"), isThreadSafe: true);
    public static SvgDocument Book => s_book.Value;
    static readonly Lazy<SvgDocument> s_database = new(static () => Stroke("<ellipse cx=\"12\" cy=\"6\" rx=\"8\" ry=\"3\"/><path d=\"M4 6v6c0 1.7 3.6 3 8 3s8-1.3 8-3V6M4 12v6c0 1.7 3.6 3 8 3s8-1.3 8-3v-6\"/>"), isThreadSafe: true);
    public static SvgDocument Database => s_database.Value;
    static readonly Lazy<SvgDocument> s_palette = new(static () => Stroke("<path d=\"M12 3a9 9 0 1 0 0 18c1.5 0 2-1 2-2 0-1.5 1-2 2.5-2H18a3 3 0 0 0 3-3c0-6-4-11-9-11z\"/><circle cx=\"7.5\" cy=\"11\" r=\"1\"/><circle cx=\"10.5\" cy=\"7.5\" r=\"1\"/><circle cx=\"15\" cy=\"8.5\" r=\"1\"/>"), isThreadSafe: true);
    public static SvgDocument Palette => s_palette.Value;
    static readonly Lazy<SvgDocument> s_package = new(static () => Stroke("<path d=\"M21 8l-9-5-9 5 9 5 9-5z\"/><path d=\"M3 8v8l9 5 9-5V8M12 13v8M7.5 5.5l9 5\"/>"), isThreadSafe: true);
    public static SvgDocument Package => s_package.Value;
    static readonly Lazy<SvgDocument> s_terminal = new(static () => Stroke("<path d=\"M4 6l5 6-5 6M12 18h8\"/>"), isThreadSafe: true);
    public static SvgDocument Terminal => s_terminal.Value;
    static readonly Lazy<SvgDocument> s_play = new(static () => Stroke("<path d=\"M7 4l13 8-13 8z\"/>"), isThreadSafe: true);
    public static SvgDocument Play => s_play.Value;
    static readonly Lazy<SvgDocument> s_pause = new(static () => Stroke("<rect x=\"6\" y=\"4\" width=\"4\" height=\"16\" rx=\"1\"/><rect x=\"14\" y=\"4\" width=\"4\" height=\"16\" rx=\"1\"/>"), isThreadSafe: true);
    public static SvgDocument Pause => s_pause.Value;
    static readonly Lazy<SvgDocument> s_rotateCcw = new(static () => Stroke("<path d=\"M3 12a9 9 0 1 0 3-6.7L3 8M3 3v5h5\"/>"), isThreadSafe: true);
    public static SvgDocument RotateCcw => s_rotateCcw.Value;
    static readonly Lazy<SvgDocument> s_trash = new(static () => Stroke("<path d=\"M4 7h16M9 7V4h6v3M6 7l1 14h10l1-14M10 11v6M14 11v6\"/>"), isThreadSafe: true);
    public static SvgDocument Trash => s_trash.Value;
    static readonly Lazy<SvgDocument> s_pencil = new(static () => Stroke("<path d=\"M4 20l4.5-1 10-10a2.1 2.1 0 0 0-3-3l-10 10zM14 6l4 4M4 20l1-4.5\"/>"), isThreadSafe: true);
    public static SvgDocument Pencil => s_pencil.Value;
    static readonly Lazy<SvgDocument> s_scissors = new(static () => Stroke("<circle cx=\"6\" cy=\"7\" r=\"3\"/><circle cx=\"6\" cy=\"17\" r=\"3\"/><path d=\"M8.5 8.5L20 19M20 5L8.5 15.5\"/>"), isThreadSafe: true);
    public static SvgDocument Scissors => s_scissors.Value;
    static readonly Lazy<SvgDocument> s_clipboard = new(static () => Stroke("<rect x=\"5\" y=\"4\" width=\"14\" height=\"17\" rx=\"2\"/><path d=\"M9 4V3h6v1M9 9h6M9 13h6M9 17h4\"/>"), isThreadSafe: true);
    public static SvgDocument Clipboard => s_clipboard.Value;
    static readonly Lazy<SvgDocument> s_folderPlus = new(static () => Stroke("<path d=\"M3 7a2 2 0 0 1 2-2h4l2 2h8a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z\"/><path d=\"M12 11v6M9 14h6\"/>"), isThreadSafe: true);
    public static SvgDocument FolderPlus => s_folderPlus.Value;
    static readonly Lazy<SvgDocument> s_folderOpen = new(static () => Stroke("<path d=\"M3 7a2 2 0 0 1 2-2h4l2 2h7a2 2 0 0 1 2 2v1\"/><path d=\"M3 9h18l-2 9a2 2 0 0 1-2 1.5H5A2 2 0 0 1 3 18z\"/>"), isThreadSafe: true);
    public static SvgDocument FolderOpen => s_folderOpen.Value;
    static readonly Lazy<SvgDocument> s_filePlus = new(static () => Stroke("<path d=\"M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8z\"/><path d=\"M14 3v5h5M12 11v6M9 14h6\"/>"), isThreadSafe: true);
    public static SvgDocument FilePlus => s_filePlus.Value;
    static readonly Lazy<SvgDocument> s_command = new(static () => Stroke("<path d=\"M9 6V5a3 3 0 1 0-3 3h12a3 3 0 1 0-3-3v14a3 3 0 1 0 3-3H6a3 3 0 1 0 3 3z\"/>"), isThreadSafe: true);
    public static SvgDocument Command => s_command.Value;
    static readonly Lazy<SvgDocument> s_hardDrive = new(static () => Stroke("<rect x=\"3\" y=\"5\" width=\"18\" height=\"14\" rx=\"2\"/><path d=\"M7 15h.01M3 12h18\"/>"), isThreadSafe: true);
    public static SvgDocument HardDrive => s_hardDrive.Value;
    static readonly Lazy<SvgDocument> s_user = new(static () => Stroke("<circle cx=\"12\" cy=\"8\" r=\"4\"/><path d=\"M4 21a8 8 0 0 1 16 0\"/>"), isThreadSafe: true);
    public static SvgDocument User => s_user.Value;
    static readonly Lazy<SvgDocument> s_maximize = new(static () => Stroke("<rect x=\"5\" y=\"5\" width=\"14\" height=\"14\" rx=\"1.5\"/>"), isThreadSafe: true);
    public static SvgDocument Maximize => s_maximize.Value;
    static readonly Lazy<SvgDocument> s_restore = new(static () => Stroke("<rect x=\"5\" y=\"9\" width=\"10\" height=\"10\" rx=\"1.5\"/><path d=\"M9 5h10v10\"/>"), isThreadSafe: true);
    public static SvgDocument Restore => s_restore.Value;
    static readonly Lazy<SvgDocument> s_pin = new(static () => Stroke("<path d=\"M12 17v5M8 3h8l-1 5 3 3v2H6v-2l3-3z\"/>"), isThreadSafe: true);
    public static SvgDocument Pin => s_pin.Value;
    static readonly Lazy<SvgDocument> s_pinFilled = new(static () => Fill("<path d=\"M8 2h8a1 1 0 0 1 .9 1.5L15.5 8l2.9 2.9a1 1 0 0 1 .3.7V13a1 1 0 0 1-1 1h-4.7v6.4a1 1 0 0 1-2 0V14H6.3a1 1 0 0 1-1-1v-1.4a1 1 0 0 1 .3-.7L8.5 8 7.1 3.5A1 1 0 0 1 8 2z\"/>"), isThreadSafe: true);
    public static SvgDocument PinFilled => s_pinFilled.Value;
    static readonly Lazy<SvgDocument> s_star = new(static () => Stroke("<path d=\"M12 3l2.7 5.5 6.1.9-4.4 4.3 1 6.1-5.4-2.9-5.4 2.9 1-6.1L3.2 9.4l6.1-.9z\"/>"), isThreadSafe: true);
    public static SvgDocument Star => s_star.Value;
    static readonly Lazy<SvgDocument> s_starFilled = new(static () => Fill("<path d=\"M12 3l2.7 5.5 6.1.9-4.4 4.3 1 6.1-5.4-2.9-5.4 2.9 1-6.1L3.2 9.4l6.1-.9z\"/>"), isThreadSafe: true);
    public static SvgDocument StarFilled => s_starFilled.Value;
    static readonly Lazy<SvgDocument> s_history = new(static () => Stroke("<path d=\"M3 12a9 9 0 1 0 3-6.7L3 8M3 3v5h5\"/><path d=\"M12 7v5l3 2\"/>"), isThreadSafe: true);
    public static SvgDocument History => s_history.Value;
    static readonly Lazy<SvgDocument> s_undo = new(static () => Stroke("<path d=\"M9 7L4 12l5 5\"/><path d=\"M4 12h10a6 6 0 0 1 0 12h-1\"/>"), isThreadSafe: true);
    public static SvgDocument Undo => s_undo.Value;
    static readonly Lazy<SvgDocument> s_redo = new(static () => Stroke("<path d=\"M15 7l5 5-5 5\"/><path d=\"M20 12H10a6 6 0 0 0 0 12h1\"/>"), isThreadSafe: true);
    public static SvgDocument Redo => s_redo.Value;
    static readonly Lazy<SvgDocument> s_sparkles = new(static () => Stroke("<path d=\"M12 3l1.8 4.7L18.5 9.5l-4.7 1.8L12 16l-1.8-4.7L5.5 9.5l4.7-1.8zM19 16l.8 2.1L22 19l-2.2.9L19 22l-.8-2.1L16 19l2.2-.9z\"/>"), isThreadSafe: true);
    public static SvgDocument Sparkles => s_sparkles.Value;
    static readonly Lazy<SvgDocument> s_orbit = new(static () => Stroke("<circle cx=\"12\" cy=\"12\" r=\"2.2\"/><ellipse cx=\"12\" cy=\"12\" rx=\"10\" ry=\"4.2\" transform=\"rotate(-28 12 12)\"/><circle cx=\"19.5\" cy=\"6.5\" r=\"1.2\" fill=\"currentColor\"/>"), isThreadSafe: true);
    public static SvgDocument Orbit => s_orbit.Value;
    static readonly Lazy<SvgDocument> s_eye = new(static () => Stroke("<path d=\"M2 12s3.6-7 10-7 10 7 10 7-3.6 7-10 7-10-7-10-7z\"/><circle cx=\"12\" cy=\"12\" r=\"3\"/>"), isThreadSafe: true);
    public static SvgDocument Eye => s_eye.Value;
    static readonly Lazy<SvgDocument> s_eyeOff = new(static () => Stroke("<path d=\"M3 3l18 18M10.6 5.1A10.8 10.8 0 0 1 12 5c6.4 0 10 7 10 7a17.6 17.6 0 0 1-3.2 4.3M6.5 6.8C3.8 8.6 2 12 2 12s3.6 7 10 7c1.8 0 3.4-.5 4.8-1.2M9.9 9.9a3 3 0 0 0 4.2 4.2\"/>"), isThreadSafe: true);
    public static SvgDocument EyeOff => s_eyeOff.Value;
    static readonly Lazy<SvgDocument> s_externalLink = new(static () => Stroke("<path d=\"M14 4h6v6M20 4l-9 9M18 14v5a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1V7a1 1 0 0 1 1-1h5\"/>"), isThreadSafe: true);
    public static SvgDocument ExternalLink => s_externalLink.Value;
    static readonly Lazy<SvgDocument> s_globe = new(static () => Stroke("<circle cx=\"12\" cy=\"12\" r=\"9\"/><path d=\"M3 12h18M12 3c3 3 3 15 0 18M12 3c-3 3-3 15 0 18\"/>"), isThreadSafe: true);
    public static SvgDocument Globe => s_globe.Value;
    static readonly Lazy<SvgDocument> s_github = new(static () => Stroke("<path d=\"M9 19c-4.5 1.5-5-2-7-2M16 22v-3.5c0-1 .1-1.4-.5-2 2.8-.3 5.5-1.4 5.5-6a4.6 4.6 0 0 0-1.3-3.2 4.2 4.2 0 0 0-.1-3.2s-1.1-.3-3.5 1.3a12.2 12.2 0 0 0-6.2 0C7.5 3.7 6.4 4 6.4 4a4.2 4.2 0 0 0-.1 3.2A4.6 4.6 0 0 0 5 10.4c0 4.6 2.7 5.7 5.5 6-.6.6-.6 1.2-.5 2V22\"/>"), isThreadSafe: true);
    public static SvgDocument Github => s_github.Value;
    static readonly Lazy<SvgDocument> s_sliders = new(static () => Stroke("<path d=\"M4 6h10M18 6h2M4 12h2M10 12h10M4 18h8M16 18h4\"/><circle cx=\"16\" cy=\"6\" r=\"2\"/><circle cx=\"8\" cy=\"12\" r=\"2\"/><circle cx=\"14\" cy=\"18\" r=\"2\"/>"), isThreadSafe: true);
    public static SvgDocument Sliders => s_sliders.Value;
    static readonly Lazy<SvgDocument> s_shield = new(static () => Stroke("<path d=\"M12 3l8 3v6c0 5-3.4 8-8 9-4.6-1-8-4-8-9V6z\"/><path d=\"M9 12l2 2 4-4\"/>"), isThreadSafe: true);
    public static SvgDocument Shield => s_shield.Value;
    static readonly Lazy<SvgDocument> s_zap = new(static () => Stroke("<path d=\"M13 2L4 14h7l-1 8 9-12h-7z\"/>"), isThreadSafe: true);
    public static SvgDocument Zap => s_zap.Value;
    static readonly Lazy<SvgDocument> s_keyboard = new(static () => Stroke("<rect x=\"2\" y=\"6\" width=\"20\" height=\"12\" rx=\"2\"/><path d=\"M6 10h.01M10 10h.01M14 10h.01M18 10h.01M7 14h10\"/>"), isThreadSafe: true);
    public static SvgDocument Keyboard => s_keyboard.Value;
    static readonly Lazy<SvgDocument> s_cornerDownLeft = new(static () => Stroke("<path d=\"M20 5v7a3 3 0 0 1-3 3H5M9 11l-4 4 4 4\"/>"), isThreadSafe: true);
    public static SvgDocument CornerDownLeft => s_cornerDownLeft.Value;
    static readonly Lazy<SvgDocument> s_grid = new(static () => Stroke("<rect x=\"3\" y=\"3\" width=\"7\" height=\"7\" rx=\"1.5\"/><rect x=\"14\" y=\"3\" width=\"7\" height=\"7\" rx=\"1.5\"/><rect x=\"3\" y=\"14\" width=\"7\" height=\"7\" rx=\"1.5\"/><rect x=\"14\" y=\"14\" width=\"7\" height=\"7\" rx=\"1.5\"/>"), isThreadSafe: true);
    public static SvgDocument Grid => s_grid.Value;
    static readonly Lazy<SvgDocument> s_list = new(static () => Stroke("<path d=\"M8 6h13M8 12h13M8 18h13M3 6h.01M3 12h.01M3 18h.01\"/>"), isThreadSafe: true);
    public static SvgDocument List => s_list.Value;
    static readonly Lazy<SvgDocument> s_panelRight = new(static () => Stroke("<rect x=\"3\" y=\"4\" width=\"18\" height=\"16\" rx=\"2\"/><path d=\"M15 4v16\"/>"), isThreadSafe: true);
    public static SvgDocument PanelRight => s_panelRight.Value;
    static readonly Lazy<SvgDocument> s_panelLeft = new(static () => Stroke("<rect x=\"3\" y=\"4\" width=\"18\" height=\"16\" rx=\"2\"/><path d=\"M9 4v16\"/>"), isThreadSafe: true);
    public static SvgDocument PanelLeft => s_panelLeft.Value;
    static readonly Lazy<SvgDocument> s_columns = new(static () => Stroke("<rect x=\"3\" y=\"4\" width=\"18\" height=\"16\" rx=\"2\"/><path d=\"M9 4v16M15 4v16\"/>"), isThreadSafe: true);
    public static SvgDocument Columns => s_columns.Value;
    static readonly Lazy<SvgDocument> s_sortAsc = new(static () => Stroke("<path d=\"M4 7h10M4 12h7M4 17h4M17 19V5M14 8l3-3 3 3\"/>"), isThreadSafe: true);
    public static SvgDocument SortAsc => s_sortAsc.Value;
    static readonly Lazy<SvgDocument> s_sortDesc = new(static () => Stroke("<path d=\"M4 7h4M4 12h7M4 17h10M17 5v14M14 16l3 3 3-3\"/>"), isThreadSafe: true);
    public static SvgDocument SortDesc => s_sortDesc.Value;
    static readonly Lazy<SvgDocument> s_checkCircle = new(static () => Stroke("<circle cx=\"12\" cy=\"12\" r=\"9\"/><path d=\"M8 12l3 3 5-6\"/>"), isThreadSafe: true);
    public static SvgDocument CheckCircle => s_checkCircle.Value;
    static readonly Lazy<SvgDocument> s_alertCircle = new(static () => Stroke("<circle cx=\"12\" cy=\"12\" r=\"9\"/><path d=\"M12 7v6M12 17h.01\"/>"), isThreadSafe: true);
    public static SvgDocument AlertCircle => s_alertCircle.Value;
    static readonly Lazy<SvgDocument> s_alert = new(static () => Stroke("<path d=\"M12 3l10 18H2z\"/><path d=\"M12 9v5M12 17h.01\"/>"), isThreadSafe: true);
    public static SvgDocument Alert => s_alert.Value;
    static readonly Lazy<SvgDocument> s_infoCircle = new(static () => Stroke("<circle cx=\"12\" cy=\"12\" r=\"9\"/><path d=\"M12 11v6M12 7h.01\"/>"), isThreadSafe: true);
    public static SvgDocument InfoCircle => s_infoCircle.Value;
    static readonly Lazy<SvgDocument> s_laptop = new(static () => Stroke("<rect x=\"4\" y=\"5\" width=\"16\" height=\"11\" rx=\"2\"/><path d=\"M2 20h20\"/>"), isThreadSafe: true);
    public static SvgDocument Laptop => s_laptop.Value;
    static readonly Lazy<SvgDocument> s_link = new(static () => Stroke("<path d=\"M10 13a5 5 0 0 0 7.5.5l2-2a5 5 0 0 0-7-7l-1.2 1.2\"/><path d=\"M14 11a5 5 0 0 0-7.5-.5l-2 2a5 5 0 0 0 7 7l1.2-1.2\"/>"), isThreadSafe: true);
    public static SvgDocument Link => s_link.Value;
    static readonly Lazy<SvgDocument> s_lock = new(static () => Stroke("<rect x=\"5\" y=\"11\" width=\"14\" height=\"10\" rx=\"2\"/><path d=\"M8 11V8a4 4 0 0 1 8 0v3\"/>"), isThreadSafe: true);
    public static SvgDocument Lock => s_lock.Value;
    static readonly Lazy<SvgDocument> s_disc = new(static () => Stroke("<circle cx=\"12\" cy=\"12\" r=\"9\"/><circle cx=\"12\" cy=\"12\" r=\"2.5\"/>"), isThreadSafe: true);
    public static SvgDocument Disc => s_disc.Value;
    static readonly Lazy<SvgDocument> s_mouse = new(static () => Stroke("<rect x=\"6\" y=\"3\" width=\"12\" height=\"18\" rx=\"6\"/><path d=\"M12 7v4\"/>"), isThreadSafe: true);
    public static SvgDocument Mouse => s_mouse.Value;
    static readonly Lazy<SvgDocument> s_layers = new(static () => Stroke("<path d=\"M12 3l9 5-9 5-9-5zM3 13l9 5 9-5M3 18l9 5 9-5\"/>"), isThreadSafe: true);
    public static SvgDocument Layers => s_layers.Value;
    static readonly Lazy<SvgDocument> s_code = new(static () => Stroke("<path d=\"M8 6l-5 6 5 6M16 6l5 6-5 6M14 4l-4 16\"/>"), isThreadSafe: true);
    public static SvgDocument Code => s_code.Value;
    static readonly Lazy<SvgDocument> s_hash = new(static () => Stroke("<path d=\"M5 9h14M5 15h14M10 3L8 21M16 3l-2 18\"/>"), isThreadSafe: true);
    public static SvgDocument Hash => s_hash.Value;
    static readonly Lazy<SvgDocument> s_cpu = new(static () => Stroke("<rect x=\"6\" y=\"6\" width=\"12\" height=\"12\" rx=\"2\"/><rect x=\"9.5\" y=\"9.5\" width=\"5\" height=\"5\" rx=\"1\"/><path d=\"M9 2v3M15 2v3M9 19v3M15 19v3M2 9h3M2 15h3M19 9h3M19 15h3\"/>"), isThreadSafe: true);
    public static SvgDocument Cpu => s_cpu.Value;
    static readonly Lazy<SvgDocument> s_circleDot = new(static () => Stroke("<circle cx=\"12\" cy=\"12\" r=\"8\"/><circle cx=\"12\" cy=\"12\" r=\"1.5\" fill=\"currentColor\"/>"), isThreadSafe: true);
    public static SvgDocument CircleDot => s_circleDot.Value;
    static readonly Lazy<SvgDocument> s_power = new(static () => Stroke("<path d=\"M12 3v9\"/><path d=\"M18.4 6.6a9 9 0 1 1-12.8 0\"/>"), isThreadSafe: true);
    public static SvgDocument Power => s_power.Value;

    public static SvgDocument ForKind(FileKind kind) => kind switch
    {
        FileKind.Folder => Folder,
        FileKind.Code => FileCode,
        FileKind.Config => FileCog,
        FileKind.Text => FileText,
        FileKind.Markdown => FileText,
        FileKind.Pdf => FilePdf,
        FileKind.Document => FileText,
        FileKind.Spreadsheet => FileSpreadsheet,
        FileKind.Presentation => Layers,
        FileKind.Image => Image,
        FileKind.Vector => Palette,
        FileKind.Video => Film,
        FileKind.Audio => Music,
        FileKind.Archive => FileArchive,
        FileKind.Executable => Cpu,
        FileKind.Shortcut => Link,
        FileKind.Font => FileType,
        FileKind.Database => Database,
        FileKind.Design => Palette,
        FileKind.Ebook => Book,
        _ => File,
    };

    public static SvgDocument ForKey(string key) => key switch
    {
        "home" => Home,
        "folder" => Folder,
        "folder-open" => FolderOpen,
        "desktop" => Desktop,
        "download" => Download,
        "document" => FileText,
        "image" => Image,
        "audio" => Music,
        "video" => Film,
        "drive" => HardDrive,
        "user" => User,
        "search" => Search,
        "settings" => Settings,
        "trash" => Trash,
        "terminal" => Terminal,
        "code" => Code,
        "command" => Command,
        "sparkles" => Sparkles,
        "orbit" => Orbit,
        "pin" => Pin,
        "star" => Star,
        "keyboard" => Keyboard,
        "shield" => Shield,
        "grid" => Grid,
        "list" => List,
        "panels" => PanelRight,
        "columns" => Columns,
        "sort" => ArrowUpDown,
        "theme" => Moon,
        "hidden" => EyeOff,
        "extensions" => FileText,
        "package" => Package,
        "archive" => FileArchive,
        "undo" => Undo,
        "redo" => Redo,
        "history" => History,
        "refresh" => Refresh,
        "info" => Info,
        "zap" => Zap,
        "lock" => Lock,
        "clock" => Clock,
        "mouse" => Mouse,
        "github" => Github,
        "globe" => Globe,
        _ => Folder,
    };
}

using System.Globalization;
using System.Runtime.InteropServices;
using Awaf.Core;
using AwAUI;
using AwAUI.Desktop;
using AwAUI.Platform;
using AwAUI.Svg;
using AwAUI.Text;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>Snapshot rendered in the tray card header/status section and the notification-area tooltip.</summary>
public sealed record TrayMenuStatus(
    string Version,
    int TabCount,
    string Folder,
    bool WindowHidden,
    long WorkingSetBytes,
    long PrivateBytes,
    bool MemoryAvailable)
{
    public static TrayMenuStatus FromStore(AwafStore store)
    {
        bool memory = RuntimeMemory.TryReadProcessMemory(out long workingSet, out long privateBytes);
        return new TrayMenuStatus(
            AwafStore.CurrentVersionText,
            store.Tabs.Count,
            store.ActiveTabModel.Location,
            store.IsHiddenToTray,
            memory ? workingSet : 0,
            memory ? privateBytes : 0,
            memory);
    }
}

/// <summary>Pure text formatting shared by the tray card, tooltip and tests.</summary>
public static class TrayMenuText
{
    public static string FolderLabel(string? folder)
    {
        string value = (folder ?? "").Trim();
        if (value.Length == 0 || Locations.IsHome(value)) return Awaf.Core.Loc.T("主页");
        if (Locations.IsRecycle(value)) return Awaf.Core.Loc.T("回收站");
        if (Locations.TryGetLibraryId(value, out _)) return Awaf.Core.Loc.T("聚合库");
        if (Locations.TryParseArchiveChain(value, out _)) return Awaf.Core.Loc.T("归档视图");
        return value;
    }

    public static string HeaderSub(TrayMenuStatus status) =>
        Awaf.Core.Loc.T($"系统托盘 · v{status.Version} · {Math.Max(0, status.TabCount)} 个标签页");

    public static string StatusLabel(bool windowHidden) => windowHidden ? Awaf.Core.Loc.T("已隐藏到托盘") : Awaf.Core.Loc.T("运行中");

    public static string MemoryValue(TrayMenuStatus status) => status.MemoryAvailable
        ? Awaf.Core.Loc.T($"工作集 {Formatting.Size(status.WorkingSetBytes)} · 专用 {Formatting.Size(status.PrivateBytes)}")
        : Awaf.Core.Loc.T("不可用");

    public static string Truncate(string? text, int maxLength)
    {
        string value = text ?? "";
        if (maxLength <= 0) return "";
        if (value.Length <= maxLength) return value;
        if (maxLength == 1) return "…";
        return value[..(maxLength - 1)] + "…";
    }

    /// <summary>Single dynamic tooltip line set (fits NOTIFYICONDATA szTip's 127 character budget).</summary>
    public static string BuildTooltip(TrayMenuStatus status, int maxLength = TrayIconService.MaxTooltipLength)
    {
        string head = Awaf.Core.Loc.T($"Awaf v{status.Version} · {Math.Max(0, status.TabCount)} 个标签页")
            + (status.WindowHidden ? Awaf.Core.Loc.T(" · 已隐藏到托盘") : "");
        string folder = Awaf.Core.Loc.T("当前: ") + FolderLabel(status.Folder);
        string memory = status.MemoryAvailable
            ? Awaf.Core.Loc.T($"内存 {Formatting.Size(status.WorkingSetBytes)}")
            : "";
        string text = memory.Length > 0 ? $"{head}\n{folder}\n{memory}" : $"{head}\n{folder}";
        return Truncate(text, maxLength);
    }
}

/// <summary>Physical work area and DPI scale captured near the tray cursor for popup placement.</summary>
public readonly record struct TrayMenuPlacementContext(double Scale, TrayWorkArea WorkArea);

/// <summary>Work area rectangle in physical pixels.</summary>
public readonly record struct TrayWorkArea(int Left, int Top, int Right, int Bottom);

/// <summary>Popup position in logical (DIP) screen coordinates.</summary>
public readonly record struct TrayMenuPosition(double X, double Y);

/// <summary>Pure layout/keyboard model for the custom tray card menu (shared by the window host and tests).</summary>
public static class TrayMenuLayout
{
    public const double Width = 340;
    public const double OuterPadding = 10;
    public const double BlockGap = 8;
    public const double HeaderHeight = 52;
    public const double FooterHeight = 14;
    public const double SectionPadding = 8;
    public const double SectionTitleHeight = 14;
    public const double SectionTitleGap = 6;
    public const double InfoRowHeight = 34;
    public const double InfoRowGap = 6;
    public const double InfoRowCount = 2;
    public const double ActionHeight = 40;
    public const double ActionGap = 6;

    /// <summary>Number of action rows in the two-column grid; danger/wide items span the full row.</summary>
    public static int ActionRowCount(IReadOnlyList<TrayMenuItem> items)
    {
        int rows = 0, column = 0;
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i].Danger)
            {
                // A wide item always starts on a fresh row after closing any partial row.
                column = 0;
                rows++;
            }
            else if (column == 0)
            {
                rows++;
                column = 1;
            }
            else
            {
                column = 0;
            }
        }
        return rows;
    }

    /// <summary>Total window size in logical pixels matching <see cref="TrayMenuStyles.Css"/> exactly.</summary>
    public static Size Measure(IReadOnlyList<TrayMenuItem> items)
    {
        double sectionOverhead = 2 + SectionPadding * 2 + SectionTitleHeight + SectionTitleGap;
        double infoHeight = InfoRowCount * InfoRowHeight + Math.Max(0, InfoRowCount - 1) * InfoRowGap;
        int actionRows = ActionRowCount(items);
        double actionsHeight = actionRows <= 0 ? 0 : actionRows * ActionHeight + (actionRows - 1) * ActionGap;
        // Root padding + head + status section + actions section + footer + three 8px gaps between children.
        double height = OuterPadding * 2 + HeaderHeight + FooterHeight + BlockGap * 3
            + sectionOverhead * 2 + infoHeight + actionsHeight;
        return new Size((float)Width, (float)Math.Ceiling(height));
    }

    /// <summary>
    /// Places the popup next to the cursor (physical pixels), flipping left/up when it would overflow and clamping
    /// inside the work area. Returns logical coordinates for AwAUI's Window.Position.
    /// </summary>
    public static TrayMenuPosition Place(int screenX, int screenY, double scale, double width, double height, TrayWorkArea workArea)
    {
        if (scale <= 0) scale = 1.0;
        double left = workArea.Left / scale, top = workArea.Top / scale;
        double right = workArea.Right / scale, bottom = workArea.Bottom / scale;
        if (right <= left || bottom <= top)
        {
            left = 0; top = 0; right = 1920; bottom = 1080;
        }
        double cursorX = screenX / scale, cursorY = screenY / scale;
        const double margin = 8;
        const double gap = 2;
        double maxX = Math.Max(left + margin, right - width - margin);
        double maxY = Math.Max(top + margin, bottom - height - margin);
        double x = cursorX + gap;
        if (x + width > right - margin) x = cursorX - width - gap;
        double y = cursorY + gap;
        if (y + height > bottom - margin) y = cursorY - height - gap;
        x = Math.Clamp(x, left + margin, maxX);
        y = Math.Clamp(y, top + margin, maxY);
        return new TrayMenuPosition(Math.Round(x), Math.Round(y));
    }

    /// <summary>Wraps keyboard navigation (Up/Down) across the action rows.</summary>
    public static int StepSelection(int current, int delta, int count)
    {
        if (count <= 0) return 0;
        int value = Math.Clamp(current, 0, count - 1);
        if (delta == 0) return value;
        int next = (value + delta) % count;
        if (next < 0) next += count;
        return next;
    }
}

/// <summary>Self-contained card CSS for the isolated popup window (no dependency on the main app stylesheet).</summary>
public static class TrayMenuStyles
{
    public const string Css = """
        .tray-menu-window {
            --tm-bg: #06141a;
            --tm-card: rgba(255, 255, 255, 0.055);
            --tm-card-hover: rgba(255, 255, 255, 0.105);
            --tm-inner: rgba(255, 255, 255, 0.035);
            --tm-border: rgba(140, 220, 226, 0.16);
            --tm-hairline: rgba(140, 220, 226, 0.09);
            --tm-text: #ecf9fb;
            --tm-text-2: #a7c6cc;
            --tm-muted: #75959d;
            --tm-accent: #5ff2e0;
            --tm-accent-soft: rgba(95, 242, 224, 0.13);
            --tm-accent-border: rgba(95, 242, 224, 0.34);
            --tm-accent-ink: #04211f;
            --tm-danger: #ff8a8a;
            --tm-danger-soft: rgba(255, 127, 127, 0.10);
            --tm-danger-border: rgba(255, 127, 127, 0.30);
            --tm-green: #52e0b5;
            --tm-amber: #ffc45c;
            width: 100%;
            height: 100%;
            box-sizing: border-box;
            background-color: var(--tm-bg);
            color: var(--tm-text);
            font-family: "Segoe UI Variable", "Segoe UI", "Microsoft YaHei UI", "Noto Sans SC", sans-serif;
        }
        .tray-menu-window.theme-light {
            --tm-bg: #eef6f7;
            --tm-card: rgba(255, 255, 255, 0.78);
            --tm-card-hover: #ffffff;
            --tm-inner: rgba(255, 255, 255, 0.66);
            --tm-border: rgba(12, 62, 70, 0.15);
            --tm-hairline: rgba(12, 62, 70, 0.08);
            --tm-text: #0c2429;
            --tm-text-2: #3c5a61;
            --tm-muted: #648087;
            --tm-accent: #0b8e90;
            --tm-accent-soft: rgba(11, 142, 144, 0.11);
            --tm-accent-border: rgba(11, 142, 144, 0.34);
            --tm-accent-ink: #ffffff;
            --tm-danger: #c93636;
            --tm-danger-soft: rgba(214, 61, 61, 0.08);
            --tm-danger-border: rgba(214, 61, 61, 0.28);
            --tm-green: #0c9b74;
            --tm-amber: #b26b0a;
        }
        .tray-menu-window.accent-azure {
            --tm-accent: #6cb6ff;
            --tm-accent-soft: rgba(108, 182, 255, 0.14);
            --tm-accent-border: rgba(108, 182, 255, 0.36);
            --tm-accent-ink: #061a2e;
        }
        .tray-menu-window.accent-violet {
            --tm-accent: #b69cff;
            --tm-accent-soft: rgba(182, 156, 255, 0.14);
            --tm-accent-border: rgba(182, 156, 255, 0.36);
            --tm-accent-ink: #190b36;
        }
        .tray-menu-window.accent-ember {
            --tm-accent: #ffb45c;
            --tm-accent-soft: rgba(255, 180, 92, 0.14);
            --tm-accent-border: rgba(255, 180, 92, 0.36);
            --tm-accent-ink: #2c1600;
        }
        .tray-menu-window.accent-azure.theme-light { --tm-accent: #2478c9; --tm-accent-soft: rgba(108, 182, 255, 0.14); --tm-accent-border: rgba(36, 120, 201, 0.34); }
        .tray-menu-window.accent-violet.theme-light { --tm-accent: #7357f6; --tm-accent-soft: rgba(115, 87, 246, 0.12); --tm-accent-border: rgba(115, 87, 246, 0.32); }
        .tray-menu-window.accent-ember.theme-light { --tm-accent: #b85c00; --tm-accent-soft: rgba(184, 92, 0, 0.11); --tm-accent-border: rgba(184, 92, 0, 0.30); }
        .tray-menu {
            width: 100%;
            height: 100%;
            box-sizing: border-box;
            padding: 10px;
            display: flex;
            flex-direction: column;
            gap: 8px;
        }
        .tray-menu-head {
            height: 52px;
            flex-shrink: 0;
            box-sizing: border-box;
            padding: 8px 11px;
            display: flex;
            align-items: center;
            gap: 9px;
            border: 1px solid var(--tm-border);
            border-radius: 13px;
            background-color: var(--tm-card);
        }
        .tray-menu-logo { width: 26px; height: 26px; border-radius: 8px; overflow: hidden; flex-shrink: 0; }
        .tray-menu-head-text { display: flex; flex-direction: column; gap: 1px; min-width: 0; flex: 1; }
        .tray-menu-title { font-size: 13px; font-weight: 700; line-height: 17px; color: var(--tm-text); white-space: nowrap; }
        .tray-menu-sub { font-size: 9.5px; line-height: 13px; color: var(--tm-muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .tray-menu-status { display: flex; align-items: center; gap: 5px; font-size: 9.5px; font-weight: 600; line-height: 14px; color: var(--tm-text-2); white-space: nowrap; flex-shrink: 0; }
        .tray-menu-status-dot { width: 6px; height: 6px; border-radius: 999px; background-color: var(--tm-green); flex-shrink: 0; }
        .tray-menu-status.is-hidden .tray-menu-status-dot { background-color: var(--tm-amber); }
        .tray-menu-section {
            flex-shrink: 0;
            box-sizing: border-box;
            padding: 8px;
            display: flex;
            flex-direction: column;
            gap: 6px;
            border: 1px solid var(--tm-border);
            border-radius: 13px;
            background-color: var(--tm-card);
        }
        .tray-menu-section-title { height: 14px; font-size: 9.5px; line-height: 14px; font-weight: 700; letter-spacing: 0.45px; color: var(--tm-muted); padding: 0 2px; }
        .tray-menu-info-list { display: flex; flex-direction: column; gap: 6px; }
        .tray-menu-info {
            height: 34px;
            box-sizing: border-box;
            min-width: 0;
            padding: 0 9px;
            display: flex;
            align-items: center;
            gap: 7px;
            border: 1px solid var(--tm-hairline);
            border-radius: 9px;
            background-color: var(--tm-inner);
        }
        .tray-menu-info-icon { width: 15px; height: 15px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; color: var(--tm-accent); }
        .tray-menu-info-label { flex-shrink: 0; font-size: 10px; line-height: 14px; color: var(--tm-muted); white-space: nowrap; }
        .tray-menu-info-value { flex: 1; min-width: 0; font-size: 10.5px; line-height: 14px; font-weight: 600; color: var(--tm-text); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .tray-menu-actions { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 6px; }
        .tray-menu-item {
            height: 40px;
            box-sizing: border-box;
            min-width: 0;
            padding: 0 10px;
            display: flex;
            align-items: center;
            gap: 7px;
            border: 1px solid var(--tm-border);
            border-radius: 10px;
            background-color: var(--tm-card);
            color: var(--tm-text);
            font-size: 11.5px;
            font-weight: 600;
            cursor: pointer;
        }
        .tray-menu-item:hover { background-color: var(--tm-card-hover); border-color: var(--tm-accent-border); }
        .tray-menu-item.is-selected { background-color: var(--tm-accent-soft); border-color: var(--tm-accent-border); }
        .tray-menu-item.danger { grid-column: 1 / -1; color: var(--tm-danger); border-color: var(--tm-danger-border); background-color: var(--tm-danger-soft); }
        .tray-menu-item.danger:hover, .tray-menu-item.danger.is-selected { background-color: rgba(255, 127, 127, 0.18); border-color: var(--tm-danger); }
        .tray-menu-item-icon { width: 15px; height: 15px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; color: inherit; }
        .tray-menu-item-label { flex: 1; min-width: 0; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .tray-menu-foot { height: 14px; flex-shrink: 0; display: flex; align-items: center; justify-content: space-between; padding: 0 2px; font-size: 9px; line-height: 14px; color: var(--tm-muted); white-space: nowrap; }
        """;
}

/// <summary>Renders the tray card: status header, live folder/memory info, two-column actions and key hints.</summary>
public sealed partial class TrayMenuView : Component
{
    protected override Node Build()
    {
        var store = Use<AwafStore>();
        _ = store.IsLight.Value;
        _ = store.IsHiddenToTray;
        _ = store.TabsVersion.Value;
        _ = store.ActiveTab.Value;
        _ = store.Listing.Value;
        _ = store.TrayMenuIndex.Value;
        var status = TrayMenuStatus.FromStore(store);
        var items = TrayMenu.ResolveItems(status.WindowHidden);
        int selected = Math.Clamp(store.TrayMenuIndex.Value, 0, Math.Max(0, items.Count - 1));

        var head = new Div
        {
            Class = (ClassValue)"tray-menu-head",
            Children =
            [
                new Div
                {
                    Class = (ClassValue)"tray-menu-logo",
                    Children = [new Image { Source = AppIcon.Source, Width = 26, Height = 26, Alt = "Awaf" }],
                },
                new Div
                {
                    Class = (ClassValue)"tray-menu-head-text",
                    Children =
                    [
                        new Text("Awaf") { Id = "tray-menu-title", Class = (ClassValue)"tray-menu-title" },
                        new Text(TrayMenuText.HeaderSub(status)) { Id = "tray-menu-sub", Class = (ClassValue)"tray-menu-sub" },
                    ],
                },
                new Div
                {
                    Id = "tray-menu-status",
                    Class = (ClassValue)("tray-menu-status" + (status.WindowHidden ? " is-hidden" : "")),
                    Children =
                    [
                        new Div { Class = (ClassValue)"tray-menu-status-dot" },
                        new Text(TrayMenuText.StatusLabel(status.WindowHidden)),
                    ],
                },
            ],
        };

        string folderLabel = TrayMenuText.FolderLabel(status.Folder);
        string memoryLabel = TrayMenuText.MemoryValue(status);
        var info = new Div
        {
            Class = (ClassValue)"tray-menu-info-list",
            Children =
            [
                InfoRow("tray-menu-info-folder", UiIcons.Folder, Awaf.Core.Loc.T("文件夹"), folderLabel),
                InfoRow("tray-menu-info-memory", UiIcons.Cpu, Awaf.Core.Loc.T("内存"), memoryLabel),
            ],
        };

        var actions = new Div { Class = (ClassValue)"tray-menu-actions" };
        for (int i = 0; i < items.Count; i++)
        {
            int index = i;
            var item = items[i];
            bool isSelected = index == selected;
            string cls = "tray-menu-item" + (item.Danger ? " danger" : "") + (isSelected ? " is-selected" : "");
            var tile = new Div
            {
                Id = "tray-menu-item-" + i.ToString(CultureInfo.InvariantCulture),
                Class = (ClassValue)cls,
                OnClick = _ => store.ActivateTrayMenuItem(index),
                Children =
                [
                    new Div { Class = (ClassValue)"tray-menu-item-icon", Children = [new Icon(ResolveIcon(item.Icon)) { Size = "15px" }] },
                    new Text(item.Label) { Class = (ClassValue)"tray-menu-item-label" },
                ],
            };
            tile.Attributes["role"] = "menuitem";
            tile.Attributes["data-tray-menu-index"] = index.ToString(CultureInfo.InvariantCulture);
            tile.Attributes["data-tray-menu-command"] = item.Command.ToString();
            tile.Attributes["aria-label"] = item.Label;
            if (!string.IsNullOrEmpty(item.Hint)) tile.Attributes["title"] = item.Hint;
            actions.Children.Add(tile);
        }

        var foot = new Div
        {
            Class = (ClassValue)"tray-menu-foot",
            Children =
            [
                new Text(Awaf.Core.Loc.T("↑↓ 选择 · Enter 确认")) { Class = (ClassValue)"tray-menu-foot-hint" },
                new Text(Awaf.Core.Loc.T("Esc 关闭")) { Class = (ClassValue)"tray-menu-foot-hint" },
            ],
        };

        return new Div
        {
            Class = (ClassValue)"tray-menu",
            Children =
            [
                head,
                Section(Awaf.Core.Loc.T("当前状态"), info),
                Section(Awaf.Core.Loc.T("快捷操作"), actions),
                foot,
            ],
        };
    }

    static Div Section(string title, Node content) => new()
    {
        Class = (ClassValue)"tray-menu-section",
        Children =
        [
            new Text(title) { Class = (ClassValue)"tray-menu-section-title" },
            content,
        ],
    };

    static Div InfoRow(string id, SvgDocument icon, string label, string value)
    {
        var row = new Div
        {
            Id = id,
            Class = (ClassValue)"tray-menu-info",
            Children =
            [
                new Div { Class = (ClassValue)"tray-menu-info-icon", Children = [new Icon(icon) { Size = "14px" }] },
                new Text(label) { Class = (ClassValue)"tray-menu-info-label" },
                new Text(value) { Class = (ClassValue)"tray-menu-info-value" },
            ],
        };
        row.Attributes["title"] = value;
        return row;
    }

    internal static SvgDocument ResolveIcon(string? key) => key switch
    {
        "window" => UiIcons.Desktop,
        "search" => UiIcons.Search,
        "tasks" => UiIcons.List,
        "history" => UiIcons.History,
        "memory" => UiIcons.Sparkles,
        "update" => UiIcons.Refresh,
        "settings" => UiIcons.Settings,
        "power" => UiIcons.Power,
        _ => UiIcons.Sparkles,
    };
}

/// <summary>Root component for the isolated tray-menu popup window; owns Esc/Up/Down/Enter keyboard handling.</summary>
public sealed partial class TrayMenuWindowRoot : Component
{
    readonly AwafStore _store;
    readonly Ref<Element> _rootRef = new();

    public TrayMenuWindowRoot(AwafStore store) => _store = store;

    protected override string? GlobalStyleSheet => TrayMenuStyles.Css;

    protected override void OnMount()
    {
        base.OnMount();
        _rootRef.Current?.Focus();
    }

    protected override Node Build()
    {
        var store = _store;
        bool light = store.IsLight.Value;
        string accent = ThemeRuntime.NormalizeAccent(store.Accent.Value);
        string cls = "tray-menu-window" + (light ? " theme-light" : "") + " accent-" + accent;
        var root = new Div
        {
            Ref = _rootRef,
            Id = "tray-menu-root",
            TabIndex = 0,
            Class = (ClassValue)cls,
            OnKeyDown = e => HandleKey(store, e),
            Children = [new TrayMenuView()],
        };
        root.Attributes["role"] = "menu";
        root.Attributes["aria-label"] = Awaf.Core.Loc.T("Awaf 托盘菜单");
        return Provide(store, root);
    }

    static void HandleKey(AwafStore store, KeyEvent e)
    {
        string key = e.Key;
        if (key.Equals("Escape", StringComparison.OrdinalIgnoreCase))
        {
            e.PreventDefault();
            e.StopPropagation();
            store.CloseTrayMenu();
        }
        else if (key.Equals("ArrowDown", StringComparison.OrdinalIgnoreCase))
        {
            e.PreventDefault();
            e.StopPropagation();
            store.MoveTrayMenuSelection(1);
        }
        else if (key.Equals("ArrowUp", StringComparison.OrdinalIgnoreCase))
        {
            e.PreventDefault();
            e.StopPropagation();
            store.MoveTrayMenuSelection(-1);
        }
        else if (key.Equals("Enter", StringComparison.OrdinalIgnoreCase))
        {
            e.PreventDefault();
            e.StopPropagation();
            store.ActivateTrayMenuSelection();
        }
    }
}

/// <summary>Hosts the custom tray card menu popup window near the cursor.</summary>
public interface ITrayMenuHost
{
    bool IsVisible { get; }
    void ShowAt(int screenX, int screenY);
    void Hide();
    void CloseWindow();
}

/// <summary>Test seam over the native popup window.</summary>
internal interface ITrayMenuWindow
{
    bool IsVisible { get; }
    bool IsClosed { get; }
    bool Topmost { get; set; }
    event Action? Closed;
    event Action? Deactivated;
    void MoveAndResize(Point position, Size size);
    void Show();
    void Hide();
    void Activate();
    void Close();
}

sealed class AwAuiTrayMenuWindow : ITrayMenuWindow
{
    readonly Window _window;

    public AwAuiTrayMenuWindow(Node content, Size size, Point position)
    {
        _window = new Window(new WindowOptions
        {
            Title = "Awaf",
            Size = size,
            Position = position,
            Resizable = false,
            Decorations = WindowDecorations.None,
            ShowInTaskbar = false,
            ShowActivated = true,
            CanActivate = true,
            Topmost = true,
            Icon = AppIcon.WindowBitmap,
            StartupLocation = WindowStartupLocation.Manual,
            TextAntialiasing = TextAntialiasingMode.Auto,
        });
        _window.Content = content;
        _window.Closed += _ => Closed?.Invoke();
        _window.Deactivated += _ => Deactivated?.Invoke();
    }

    public bool IsVisible => _window.IsVisible;
    public bool IsClosed => _window.IsClosed;
    public bool Topmost { get => _window.Topmost; set => _window.Topmost = value; }
    public event Action? Closed;
    public event Action? Deactivated;

    public void MoveAndResize(Point position, Size size)
    {
        _window.Resize(size);
        _window.Position = position;
    }

    public void Show() => _window.Show();
    public void Hide() => _window.Hide();
    public void Activate() => _window.Activate();
    public void Close() => _window.Close();
}

/// <summary>
/// Creates a small borderless topmost AwAUI popup window for the tray card menu, places it near the cursor clamped
/// to the monitor work area, closes it when it loses focus (click-outside) and releases it on hide/dispose.
/// </summary>
public sealed class TrayMenuHost : ITrayMenuHost
{
    const uint SpiGetWorkArea = 0x0030;
    const int SmCxScreen = 0;
    const int SmCyScreen = 1;
    const uint MonitorDefaultToNearest = 2;

    readonly AwafStore _store;
    readonly Func<Size, Point, ITrayMenuWindow> _windowFactory;
    readonly Func<int, int, TrayMenuPlacementContext> _contextProvider;
    ITrayMenuWindow? _window;
    bool _shown;
    bool _closed;

    public TrayMenuHost(AwafStore store) : this(store, null, null) { }

    internal TrayMenuHost(AwafStore store, Func<Size, Point, ITrayMenuWindow>? windowFactory,
        Func<int, int, TrayMenuPlacementContext>? contextProvider = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _windowFactory = windowFactory ?? ((size, position) => new AwAuiTrayMenuWindow(new TrayMenuWindowRoot(_store), size, position));
        _contextProvider = contextProvider ?? DefaultContext;
    }

    public bool IsVisible => !_closed && _shown && _window is { IsVisible: true };

    public void ShowAt(int screenX, int screenY)
    {
        if (_closed) return;
        var dispatcher = _store.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.Post(() => ShowAt(screenX, screenY));
            return;
        }
        if (_closed) return;

        var items = TrayMenu.ResolveItems(_store.IsHiddenToTray);
        var size = TrayMenuLayout.Measure(items);
        var context = _contextProvider(screenX, screenY);
        var placement = TrayMenuLayout.Place(screenX, screenY, context.Scale, size.Width, size.Height, context.WorkArea);
        var position = new Point((float)placement.X, (float)placement.Y);

        if (_window is null || _window.IsClosed)
        {
            _window = null;
            var created = _windowFactory(size, position);
            created.Closed += () =>
            {
                if (!ReferenceEquals(_window, created)) return;
                _window = null;
                _shown = false;
                if (_store.TrayMenuOpen.Peek()) _store.CloseTrayMenu();
            };
            created.Deactivated += () =>
            {
                if (!_shown || !ReferenceEquals(_window, created)) return;
                if (_store.TrayMenuOpen.Peek()) _store.CloseTrayMenu();
            };
            _window = created;
        }

        var window = _window;
        window.MoveAndResize(position, size);
        window.Topmost = true;
        if (!window.IsVisible) window.Show();
        window.Activate();
        _shown = true;
    }

    public void Hide()
    {
        if (!_shown && _window is null) return;
        var dispatcher = _store.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.Post(Hide);
            return;
        }
        HideCore();
    }

    public void CloseWindow()
    {
        var dispatcher = _store.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.Post(CloseWindow);
            return;
        }
        _closed = true;
        HideCore();
    }

    void HideCore()
    {
        _shown = false;
        var window = _window;
        _window = null;
        if (window is null || window.IsClosed) return;
        try { window.Close(); } catch { }
    }

    static TrayMenuPlacementContext DefaultContext(int screenX, int screenY) =>
        new(GetDpiScale(), GetWorkArea(screenX, screenY));

    static double GetDpiScale()
    {
        if (!OperatingSystem.IsWindows()) return 1.0;
        try
        {
            uint dpi = GetDpiForSystem();
            return dpi >= 72 ? dpi / 96.0 : 1.0;
        }
        catch
        {
            return 1.0;
        }
    }

    static TrayWorkArea GetWorkArea(int screenX, int screenY)
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                IntPtr monitor = MonitorFromPoint(new POINT { X = screenX, Y = screenY }, MonitorDefaultToNearest);
                if (monitor != IntPtr.Zero)
                {
                    var info = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
                    if (GetMonitorInfoW(monitor, ref info) && info.rcWork.Right > info.rcWork.Left && info.rcWork.Bottom > info.rcWork.Top)
                        return new TrayWorkArea(info.rcWork.Left, info.rcWork.Top, info.rcWork.Right, info.rcWork.Bottom);
                }
                if (SystemParametersInfoW(SpiGetWorkArea, 0, out RECT rect, 0) && rect.Right > rect.Left && rect.Bottom > rect.Top)
                    return new TrayWorkArea(rect.Left, rect.Top, rect.Right, rect.Bottom);
            }
            catch
            {
                // Fall through to the screen metrics fallback.
            }
        }
        return new TrayWorkArea(0, 0, Math.Max(1024, GetSystemMetrics(SmCxScreen)), Math.Max(768, GetSystemMetrics(SmCyScreen)));
    }

    [StructLayout(LayoutKind.Sequential)]
    struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MONITORINFO
    {
        public uint cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    static extern uint GetDpiForSystem();

    [DllImport("user32.dll")]
    static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll")]
    static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool SystemParametersInfoW(uint uiAction, uint uiParam, out RECT pvParam, uint fWinIni);
}

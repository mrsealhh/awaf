using AwAUI.Platform;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>Application root: ambient backdrop, custom chrome, browser workspace, and portal overlays.</summary>
public sealed class AwafApp : Component
{
    readonly AwafStore _store;
    readonly Ref<Element> _rootRef;

    public AwafApp(AwafStore store)
    {
        _store = store;
        _rootRef = store.AppRootRef;
    }

    public AwafStore Store => _store;

    protected override string? GlobalStyleSheet => AppStyles.Css;

    protected override void OnMount()
    {
        StartupTrace.Mark("app-mount");
        if (Root is { } root)
        {
            root.LayoutCompleted += _ => StartupTrace.MarkOnce("layout-completed");
            _store.RegisterHost(root);
        }
        StartupTrace.Mark("host-registered");
        ThemeRuntime.ApplyDynamicTheme(_store);
        StartupTrace.Mark("theme-applied");
        _rootRef.Current?.Focus();
        _store.Start();
        // v0.15.2: desktop lifetime only; silently no-ops when no native HWND exists (headless/preview).
        _store.EnsureMainWindowFrameFix();
        _store.EnsureExternalDropBridge();
        _store.EnsureClipboardMonitor();
    }

    protected override void OnUnmount()
    {
        // The desktop application owns the store lifetime; preview/tests dispose explicitly.
        // Release the window drop subclass as soon as the root unmounts so closing cannot dispatch into disposed UI.
        _store.DisposeExternalDropBridge();
        _store.DisposeClipboardMonitor();
    }

    void OnRootKeyDown(KeyEvent e)
    {
        if (e.Key.Equals("Escape", StringComparison.OrdinalIgnoreCase) && _store.CancelPreviewResize())
        {
            e.PreventDefault();
            e.StopPropagation();
            return;
        }
        if (e.Key.Equals("Escape", StringComparison.OrdinalIgnoreCase) && _store.CancelDrag())
        {
            e.PreventDefault();
            e.StopPropagation();
            return;
        }
        if (_store.HandleShortcut(e))
        {
            e.PreventDefault();
            e.StopPropagation();
        }
    }

    static Node ResizeEdge(AwafStore store, string cls, WindowResizeEdge edge) => new Div
    {
        Class = (ClassValue)("resize-edge " + cls),
        OnPointerDown = e =>
        {
            if (e.Button == PointerButtons.Left) store.BeginResize(edge);
        },
    };

    protected override Node Build()
    {
        StartupTrace.MarkOnce("app-build-start");
        var store = _store;
        _ = store.Language.Value;
        bool solidMode = store.SolidMode.Value;
        string backdropPath = store.BackdropImagePath.Value;
        _ = store.BackdropOpacity.Value;
        _ = store.BackdropVersion.Value;
        var backdropSource = solidMode ? null : store.BackdropSource;
        bool hasBackdrop = backdropSource is not null && backdropPath.Length > 0;
        var backdropChildren = new NodeList();
        // Solid mode hides the ambient layer via CSS; skip building its styled-only glow/grid/backdrop nodes entirely.
        if (!solidMode)
        {
            if (hasBackdrop)
            {
                backdropChildren.Add(new Div
                {
                    Class = (ClassValue)"bg-backdrop",
                    Children =
                    [
                        new Image
                        {
                            Id = "bg-backdrop-image",
                            Class = (ClassValue)"bg-backdrop-image",
                            Source = backdropSource,
                        Alt = Awaf.Core.Loc.T("工作区背景图"),
                        },
                        new Div { Class = (ClassValue)"bg-backdrop-dim" },
                    ],
                });
            }
            backdropChildren.Add(new Div { Class = (ClassValue)"bg-glow glow-a" });
            backdropChildren.Add(new Div { Class = (ClassValue)"bg-glow glow-b" });
            backdropChildren.Add(new Div { Class = (ClassValue)"bg-glow glow-c" });
            backdropChildren.Add(new Div { Class = (ClassValue)"bg-grid" });
        }

        var rootChildren = new NodeList
        {
            new Div
            {
                Class = (ClassValue)("bg-layer" + (hasBackdrop ? " has-backdrop" : "")),
                Children = backdropChildren,
            },
            new Div
            {
                Class = (ClassValue)"app-content",
                Children =
                [
                    new TitleBarView(),
                    new Div
                    {
                        Class = (ClassValue)"workspace",
                        Children = [new SidebarView(), new MainAreaView()],
                    },
                    ResizeEdge(store, "re-n", WindowResizeEdge.North),
                    ResizeEdge(store, "re-s", WindowResizeEdge.South),
                    ResizeEdge(store, "re-w", WindowResizeEdge.West),
                    ResizeEdge(store, "re-e", WindowResizeEdge.East),
                    ResizeEdge(store, "re-nw", WindowResizeEdge.NorthWest),
                    ResizeEdge(store, "re-ne", WindowResizeEdge.NorthEast),
                    ResizeEdge(store, "re-sw", WindowResizeEdge.SouthWest),
                    ResizeEdge(store, "re-se", WindowResizeEdge.SouthEast),
                ],
            },
        };
        rootChildren.Add(new MarqueeOverlayView());
        rootChildren.Add(new DragLayerView());

        if (store.ContextMenu.Value is not null && !store.HasContextMenuPopupHost)
            rootChildren.Add(new Portal { ZOrder = 10, Children = [new ContextMenuOverlay()] });
        if (store.TabMenu.Value is not null && !store.HasContextMenuPopupHost)
            rootChildren.Add(new Portal { ZOrder = 11, Children = [new TabContextMenuOverlay()] });
        if (store.SettingsOpen.Value)
            rootChildren.Add(new Portal { ZOrder = 20, Children = [new SettingsOverlay()] });
        if (store.Dialog.Value is not null)
            rootChildren.Add(new Portal { ZOrder = store.Dialog.Value.Kind == DialogKind.Conflict ? 65 : 30, Children = [new DialogOverlay()] });
        if (store.QuickLookOpen.Value)
            rootChildren.Add(new Portal { ZOrder = 40, Children = [new QuickLookOverlay()] });
        if (store.TaskCenterOpen.Value)
            rootChildren.Add(new Portal { ZOrder = 45, Children = [new TaskCenterOverlay()] });
        if (store.HistoryOpen.Value)
            rootChildren.Add(new Portal { ZOrder = 46, Children = [new HistoryOverlay()] });
        if (store.AgentActivityOpen.Value)
            rootChildren.Add(new Portal { ZOrder = 47, Children = [new AgentActivityOverlay()] });
        if (store.QuickSearchOpen.Value)
            rootChildren.Add(new Portal { ZOrder = 48, Children = [new QuickSearchOverlay()] });
        if (store.CommandOpen.Value)
            rootChildren.Add(new Portal { ZOrder = 50, Children = [new CommandPaletteOverlay()] });
        if (store.Notice.Value is not null)
            rootChildren.Add(new Portal { ZOrder = 1000, Children = [new ToastView()] });

        var root = new Div
        {
            Id = "app-root",
            Ref = _rootRef,
            TabIndex = 0,
            Class = (ClassValue)ThemeRuntime.RootClass(store),
            OnKeyDown = OnRootKeyDown,
            OnPointerDownCapture = _ => store.NotePointerDownCapture(),
            OnPointerMove = e =>
            {
                if (_store.HandlePreviewResizeMove(e.Position)) return;
                store.HandlePointerMove(e.Position, e.Buttons, e.Modifiers);
            },
            OnPointerUp = e =>
            {
                if (_store.HandlePreviewResizeUp(e.PointerId, e.Position)) return;
                _ = store.HandlePointerUpAsync(e.PointerId, e.Position, e.Modifiers);
            },
            OnPointerCancel = _ =>
            {
                store.CancelPreviewResize();
                store.CancelDrag();
                store.CancelMarquee();
            },
            Children = rootChildren,
        };
        root.Attributes["role"] = "application";
        root.Attributes["aria-label"] = "Awaf";
        StartupTrace.MarkOnce("app-build-end");
        return Provide(store, root);
    }
}

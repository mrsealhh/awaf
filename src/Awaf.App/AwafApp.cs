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
        if (Root is { } root) _store.RegisterHost(root);
        ThemeRuntime.ApplyDynamicTheme(_store);
        _rootRef.Current?.Focus();
        _store.Start();
    }

    protected override void OnUnmount()
    {
        // The desktop application owns the store lifetime; preview/tests dispose explicitly.
    }

    void OnRootKeyDown(KeyEvent e)
    {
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
        var store = _store;
        var rootChildren = new NodeList
        {
            new Div
            {
                Class = (ClassValue)"bg-layer",
                Children =
                [
                    new Div { Class = (ClassValue)"bg-glow glow-a" },
                    new Div { Class = (ClassValue)"bg-glow glow-b" },
                    new Div { Class = (ClassValue)"bg-glow glow-c" },
                    new Div { Class = (ClassValue)"bg-grid" },
                ],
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

        if (store.ContextMenu.Value is not null)
            rootChildren.Add(new Portal { ZOrder = 10, Children = [new ContextMenuOverlay()] });
        if (store.TabMenu.Value is not null)
            rootChildren.Add(new Portal { ZOrder = 11, Children = [new TabContextMenuOverlay()] });
        if (store.SettingsOpen.Value)
            rootChildren.Add(new Portal { ZOrder = 20, Children = [new SettingsOverlay()] });
        if (store.Dialog.Value is not null)
            rootChildren.Add(new Portal { ZOrder = 30, Children = [new DialogOverlay()] });
        if (store.QuickLookOpen.Value)
            rootChildren.Add(new Portal { ZOrder = 40, Children = [new QuickLookOverlay()] });
        if (store.TaskCenterOpen.Value)
            rootChildren.Add(new Portal { ZOrder = 45, Children = [new TaskCenterOverlay()] });
        if (store.HistoryOpen.Value)
            rootChildren.Add(new Portal { ZOrder = 46, Children = [new HistoryOverlay()] });
        if (store.QuickSearchOpen.Value)
            rootChildren.Add(new Portal { ZOrder = 48, Children = [new QuickSearchOverlay()] });
        if (store.CommandOpen.Value)
            rootChildren.Add(new Portal { ZOrder = 50, Children = [new CommandPaletteOverlay()] });
        if (store.Notice.Value is not null)
            rootChildren.Add(new Portal { ZOrder = 70, Children = [new ToastView()] });

        return Provide(store, new Div
        {
            Id = "app-root",
            Ref = _rootRef,
            TabIndex = 0,
            Class = (ClassValue)ThemeRuntime.RootClass(store),
            OnKeyDown = OnRootKeyDown,
            Children = rootChildren,
        });
    }
}

using Awaf.Core;

namespace Awaf.App;

public sealed partial class AwafStore
{
    IContextMenuHost? _contextMenuHost;

    /// <summary>True when the desktop host attached a real popup window for context menus.</summary>
    public bool HasContextMenuPopupHost => _contextMenuHost is not null;

    public void AttachContextMenuHost(IContextMenuHost host)
    {
        if (_disposed || host is null) return;
        _contextMenuHost = host;
    }

    public void DetachContextMenuHost(IContextMenuHost host)
    {
        if (ReferenceEquals(_contextMenuHost, host)) _contextMenuHost = null;
    }

    internal void ShowContextMenuPopup()
    {
        var host = _contextMenuHost;
        if (host is null) return;
        try { host.ShowAtCursor(); }
        catch (Exception ex) { AppPaths.Log("context-menu-popup", ex); }
    }

    internal void HideContextMenuPopup()
    {
        try { _contextMenuHost?.Hide(); } catch (Exception ex) { AppPaths.Log("context-menu-hide", ex); }
    }

    /// <summary>Closes whichever menu is hosted in the separate popup window (called from Escape/click-outside).</summary>
    internal void DismissActiveMenuFromPopup()
    {
        if (TabMenu.Peek() is not null) CloseTabMenu();
        else if (ContextMenu.Peek() is not null) CloseContextMenu();
    }
}

namespace Awaf.App;

/// <summary>
/// Explorer-style selection helpers: invert the current listing selection and clear it.
/// Operates on the active pane so dual-pane, search results and virtual views (recycle/archive/library)
/// only touch rows that are currently listed.
/// </summary>
public sealed partial class AwafStore
{
    /// <summary>True when the active pane has at least one listed row to invert.</summary>
    public bool CanInvertSelection => ActivePaneRows.Count > 0;

    /// <summary>True when the active pane has at least one selected row to clear.</summary>
    public bool CanSelectNone => ActivePaneSelectionCount > 0;

    /// <summary>Selects every currently listed row in the active pane that is not already selected, and deselects the rest.</summary>
    public void InvertSelection()
    {
        if (_disposed) return;
        if (IsSecondaryActive)
        {
            var secondaryRows = SecondaryRows;
            if (secondaryRows.Count == 0) return;
            var inverted = new List<string>(secondaryRows.Count);
            foreach (var entry in secondaryRows)
                if (!_secondarySelected.Contains(entry.Path)) inverted.Add(entry.Path);
            _secondarySelected.Clear();
            foreach (string path in inverted) _secondarySelected.Add(path);
            if (inverted.Count > 0)
            {
                string first = inverted[0];
                _secondarySelectionAnchor = first;
                _secondarySelectionAnchorIndex = IndexOfRow(secondaryRows, first);
                _secondarySelectionCursorIndex = _secondarySelectionAnchorIndex;
            }
            else
            {
                _secondarySelectionAnchor = "";
                _secondarySelectionAnchorIndex = -1;
                _secondarySelectionCursorIndex = _secondarySelectionAnchorIndex;
            }
            OnSecondarySelectionChanged();
            return;
        }

        var rows = CurrentRows;
        if (rows.Count == 0) return;
        var next = new List<string>(rows.Count);
        foreach (var entry in rows)
            if (!_selected.Contains(entry.Path)) next.Add(entry.Path);
        _selected.Clear();
        foreach (string path in next) _selected.Add(path);
        if (next.Count > 0)
        {
            string first = next[0];
            _selectionAnchor = first;
            _selectionAnchorIndex = IndexOfRow(rows, first);
            _selectionCursorIndex = _selectionAnchorIndex;
        }
        else
        {
            _selectionAnchor = "";
            _selectionAnchorIndex = -1;
            _selectionCursorIndex = _selectionAnchorIndex;
        }
        OnSelectionChanged();
    }

    /// <summary>Clears the selection in the active pane (no-op when nothing is selected).</summary>
    public void SelectNone()
    {
        if (_disposed) return;
        if (IsSecondaryActive) ClearSecondarySelection();
        else ClearSelection();
    }
}

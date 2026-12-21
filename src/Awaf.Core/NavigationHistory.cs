namespace Awaf.Core;

/// <summary>Back/forward history for one tab. Forward entries are discarded on a new navigation.</summary>
public sealed class NavigationHistory
{
    readonly List<string> _entries = [];
    int _index = -1;

    public NavigationHistory() { }

    public NavigationHistory(string initialLocation)
    {
        _entries.Add(Locations.NormalizeLocation(initialLocation));
        _index = 0;
    }

    public string Current => _index >= 0 ? _entries[_index] : Locations.Home;
    public bool CanGoBack => _index > 0;
    public bool CanGoForward => _index >= 0 && _index < _entries.Count - 1;
    public IReadOnlyList<string> Entries => _entries;
    public int Index => _index;

    public void Navigate(string location)
    {
        location = Locations.NormalizeLocation(location);
        if (_index >= 0 && Same(Current, location)) return;
        if (_index < _entries.Count - 1) _entries.RemoveRange(_index + 1, _entries.Count - _index - 1);
        _entries.Add(location);
        _index = _entries.Count - 1;
    }

    public bool GoBack(out string location)
    {
        if (!CanGoBack)
        {
            location = Current;
            return false;
        }
        _index--;
        location = _entries[_index];
        return true;
    }

    public bool GoForward(out string location)
    {
        if (!CanGoForward)
        {
            location = Current;
            return false;
        }
        _index++;
        location = _entries[_index];
        return true;
    }

    public void Reset(string location)
    {
        _entries.Clear();
        _entries.Add(Locations.NormalizeLocation(location));
        _index = 0;
    }

    static bool Same(string a, string b) =>
        Locations.IsHome(a) && Locations.IsHome(b) || string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}

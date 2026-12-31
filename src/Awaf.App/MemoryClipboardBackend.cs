namespace Awaf.App;

/// <summary>
/// In-memory system clipboard backend used by tests, headless hosts and preview so they never touch the real OS
/// clipboard. Can simulate external file clips, raw text (non-file content), and write/clear failures.
/// </summary>
public sealed class MemoryClipboardBackend : ISystemClipboardBackend
{
    readonly object _gate = new();
    string[] _paths = [];
    string? _text;
    bool _hasFileList;
    bool _cut;
    bool _hasContent;
    long _sequence;

    public bool IsSupported => true;

    /// <summary>Test hook: make writes fail so internal-clipboard fallback can be exercised.</summary>
    public bool FailWrites { get; set; }
    /// <summary>Test hook: make reads fail (simulates the real clipboard being locked).</summary>
    public bool FailReads { get; set; }
    /// <summary>Test hook: make conditional clears fail.</summary>
    public bool FailClears { get; set; }

    public long SequenceNumber
    {
        get { lock (_gate) return _sequence; }
    }

    public long Sequence
    {
        get { lock (_gate) return _sequence; }
    }

    /// <summary>Current file clipboard state (paths + cut), or null when the clipboard holds no files.</summary>
    public ClipboardState? Snapshot
    {
        get
        {
            lock (_gate)
            {
                return _hasContent && _hasFileList ? new ClipboardState([.. _paths], _cut) : null;
            }
        }
    }

    public string? Text
    {
        get { lock (_gate) return _text; }
        set { lock (_gate) { _text = value; } }
    }

    /// <summary>Simulates another application copying/cutting real file-system paths (CF_HDROP + Preferred DropEffect).</summary>
    public void SetFiles(IEnumerable<string> paths, bool cut)
    {
        lock (_gate)
        {
            _paths = SystemClipboardData.NormalizeClipboardListPaths(paths);
            _hasFileList = true;
            _cut = cut;
            _text = string.Join("\r\n", _paths);
            _hasContent = true;
            _sequence++;
        }
    }

    /// <summary>Simulates another application putting raw text on the clipboard (no CF_HDROP; may or may not be paths).</summary>
    public void SetText(string? text, bool hasContent = true)
    {
        lock (_gate)
        {
            _paths = [];
            _hasFileList = false;
            _cut = false;
            _text = text;
            _hasContent = hasContent && !string.IsNullOrEmpty(text);
            _sequence++;
        }
    }

    /// <summary>Simulates another application emptying the clipboard.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _paths = [];
            _hasFileList = false;
            _cut = false;
            _text = null;
            _hasContent = false;
            _sequence++;
        }
    }

    public ClipboardReadResult Read(int maxPaths = SystemClipboardData.MaxPaths)
    {
        lock (_gate)
        {
            if (FailReads) return ClipboardReadResult.Failed(_sequence);
            return ReadLocked(maxPaths);
        }
    }

    ClipboardReadResult ReadLocked(int maxPaths)
    {
        if (!_hasContent) return ClipboardReadResult.Empty(_sequence);
        if (_hasFileList)
        {
            string[] normalized = SystemClipboardData.NormalizeClipboardListPaths(_paths, maxPaths);
            return new ClipboardReadResult(true, normalized, _cut, true, _sequence);
        }
        string[] parsed = SystemClipboardData.ParseTextPaths(_text, maxPaths);
        return new ClipboardReadResult(true, parsed, false, true, _sequence);
    }

    public bool TryWrite(IReadOnlyList<string> paths, bool cut, out long sequence, out string message)
    {
        lock (_gate)
        {
            sequence = _sequence;
            message = "";
            if (FailWrites)
            {
                message = Awaf.Core.Loc.T("模拟系统剪贴板写入失败");
                return false;
            }
            string[] normalized = SystemClipboardData.NormalizePaths(paths);
            if (normalized.Length == 0)
            {
                message = Awaf.Core.Loc.T("没有可写入系统剪贴板的本地文件路径");
                return false;
            }
            _paths = normalized;
            _hasFileList = true;
            _cut = cut;
            _text = string.Join("\r\n", normalized);
            _hasContent = true;
            _sequence++;
            sequence = _sequence;
            return true;
        }
    }

    public bool TryClearIf(Func<ClipboardReadResult, bool> shouldClear, out long sequenceAfter, out string message)
    {
        lock (_gate)
        {
            message = "";
            if (shouldClear is null)
            {
                sequenceAfter = _sequence;
                return false;
            }
            if (FailClears)
            {
                sequenceAfter = _sequence;
                message = Awaf.Core.Loc.T("模拟系统剪贴板清空失败");
                return false;
            }
            ClipboardReadResult current = ReadLocked(SystemClipboardData.MaxPaths);
            if (!shouldClear(current))
            {
                sequenceAfter = _sequence;
                return false;
            }
            _paths = [];
            _hasFileList = false;
            _cut = false;
            _text = null;
            _hasContent = false;
            _sequence++;
            sequenceAfter = _sequence;
            return true;
        }
    }
}

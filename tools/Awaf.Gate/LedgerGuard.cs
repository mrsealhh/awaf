using Awaf.Core;

namespace Awaf.Gate;

/// <summary>
/// Snapshots the user's default MCP audit ledger before packaged-binary tests and restores it afterwards.
/// The gate never intends to leave audit records or directories behind from its own temporary tool calls.
/// </summary>
public sealed class LedgerGuard : IDisposable
{
    readonly string _agentDir;
    readonly string _awafDir;
    readonly bool _fileExisted;
    readonly bool _agentDirExisted;
    readonly bool _awafDirExisted;
    readonly byte[] _original;
    readonly DateTime _lastWriteUtc;
    bool _disposed;

    public string Path { get; }
    public bool ExistedBefore => _fileExisted;
    public bool HasNewContent { get; private set; }

    public LedgerGuard()
    {
        Path = AppPaths.AgentLedgerFile;
        _agentDir = System.IO.Path.GetDirectoryName(Path)!;
        _awafDir = System.IO.Path.GetDirectoryName(_agentDir)!;
        _fileExisted = File.Exists(Path);
        _agentDirExisted = Directory.Exists(_agentDir);
        _awafDirExisted = Directory.Exists(_awafDir);
        _original = [];
        if (!_fileExisted) return;
        _lastWriteUtc = File.GetLastWriteTimeUtc(Path);
        using var stream = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        _original = buffer.ToArray();
    }

    public void RefreshObservation()
    {
        try
        {
            if (!File.Exists(Path))
            {
                HasNewContent = false;
                return;
            }
            using var stream = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (!_fileExisted)
            {
                HasNewContent = stream.Length > 0;
                return;
            }
            if (stream.Length < _original.Length)
            {
                HasNewContent = false;
                return;
            }
            if (stream.Length > _original.Length)
            {
                HasNewContent = true;
                return;
            }
            stream.Position = 0;
            byte[] current = new byte[_original.Length];
            stream.ReadExactly(current);
            HasNewContent = !current.AsSpan().SequenceEqual(_original);
        }
        catch
        {
            // Observation is informational only.
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            if (_fileExisted)
            {
                using var stream = new FileStream(Path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                stream.SetLength(0);
                stream.Write(_original, 0, _original.Length);
                stream.Flush(flushToDisk: true);
                stream.Close();
                try { File.SetLastWriteTimeUtc(Path, _lastWriteUtc); } catch { }
            }
            else
            {
                try { if (File.Exists(Path)) File.Delete(Path); } catch { }
                DeleteIfNewlyCreatedEmpty(_agentDir, _agentDirExisted);
                DeleteIfNewlyCreatedEmpty(_awafDir, _awafDirExisted);
            }
        }
        catch
        {
            // Best effort cleanup; never mask a gate result with a cleanup exception.
        }
    }

    static void DeleteIfNewlyCreatedEmpty(string directory, bool existedBefore)
    {
        if (existedBefore) return;
        try
        {
            if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
                Directory.Delete(directory);
        }
        catch
        {
            // Best effort.
        }
    }
}

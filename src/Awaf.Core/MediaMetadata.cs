using System.Buffers.Binary;
using System.Text;

namespace Awaf.Core;

/// <summary>Immutable audio/video metadata read from bounded container headers.</summary>
public sealed record MediaMetadata(
    string Container,
    TimeSpan? Duration,
    int Width,
    int Height,
    string VideoCodec,
    string AudioCodec,
    int BitrateKbps,
    int SampleRate,
    int Channels,
    string? Title,
    string? Artist,
    string? Album,
    int? Year)
{
    public bool HasVideo => (Width > 0 && Height > 0) || VideoCodec.Length > 0;
    public bool HasAudio => AudioCodec.Length > 0 || SampleRate > 0 || Channels > 0;
    public string DurationText => MediaFormatting.FormatDuration(Duration);
    public string ResolutionText => MediaFormatting.FormatResolution(Width, Height);
    public string BitrateText => MediaFormatting.FormatBitrate(BitrateKbps);
    public string SampleRateText => MediaFormatting.FormatSampleRate(SampleRate);
    public string ChannelsText => MediaFormatting.FormatChannels(Channels);

    /// <summary>Reads metadata for a file using bounded header reads; returns null for unknown or malformed input.</summary>
    public static MediaMetadata? TryRead(string path, long fileSize = -1, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 4096, FileOptions.RandomAccess);
            if (!stream.CanSeek) return null;
            long length = stream.Length;
            if (length <= 0) return null;
            _ = fileSize;
            return MediaMetadataParser.Read(MediaSource.FromStream(stream, length), path, ct);
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }

    /// <summary>Parses metadata from an in-memory buffer; returns null for unknown or malformed input.</summary>
    public static MediaMetadata? TryRead(ReadOnlySpan<byte> data, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (data.Length < 4) return null;
        try
        {
            return MediaMetadataParser.Read(MediaSource.FromBuffer(data.ToArray()), null, ct);
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }
}

/// <summary>Friendly display formatting helpers for <see cref="MediaMetadata"/>.</summary>
public static class MediaFormatting
{
    public static string FormatDuration(TimeSpan? duration)
    {
        if (duration is null) return "—";
        TimeSpan value = duration.Value;
        if (value < TimeSpan.Zero) value = TimeSpan.Zero;
        long totalSeconds = (long)Math.Floor(value.TotalSeconds);
        long hours = totalSeconds / 3600;
        long minutes = (totalSeconds % 3600) / 60;
        long seconds = totalSeconds % 60;
        return hours > 0
            ? $"{hours}:{minutes:00}:{seconds:00}"
            : $"{minutes}:{seconds:00}";
    }

    public static string FormatResolution(int width, int height) =>
        width > 0 && height > 0 ? $"{width} × {height}" : "—";

    public static string FormatBitrate(int kbps)
    {
        if (kbps <= 0) return "—";
        if (kbps >= 1000)
            return (kbps / 1000d).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " Mbps";
        return kbps.ToString(System.Globalization.CultureInfo.InvariantCulture) + " kbps";
    }

    public static string FormatSampleRate(int sampleRate)
    {
        if (sampleRate <= 0) return "—";
        if (sampleRate >= 1000)
            return (sampleRate / 1000d).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " kHz";
        return sampleRate.ToString(System.Globalization.CultureInfo.InvariantCulture) + " Hz";
    }

    public static string FormatChannels(int channels) => channels switch
    {
        <= 0 => "—",
        1 => Awaf.Core.Loc.T("单声道"),
        2 => Awaf.Core.Loc.T("立体声"),
        6 => Awaf.Core.Loc.T("5.1 声道"),
        8 => Awaf.Core.Loc.T("7.1 声道"),
        _ => channels.ToString(System.Globalization.CultureInfo.InvariantCulture) + Awaf.Core.Loc.T(" 声道"),
    };
}

/// <summary>Random-access, bounded reader over a seekable stream or an in-memory test buffer.</summary>
internal sealed class MediaSource
{
    readonly Stream? _stream;
    readonly byte[]? _buffer;

    MediaSource(Stream? stream, byte[]? buffer, long length)
    {
        _stream = stream;
        _buffer = buffer;
        Length = length;
    }

    public long Length { get; }

    public static MediaSource FromStream(Stream stream, long length) => new(stream, null, length);
    public static MediaSource FromBuffer(byte[] buffer) => new(null, buffer, buffer.Length);

    public int Read(long offset, Span<byte> destination)
    {
        if (offset < 0 || offset >= Length || destination.Length == 0) return 0;
        int want = (int)Math.Min(destination.Length, Length - offset);
        if (_buffer is not null)
        {
            _buffer.AsSpan((int)offset, want).CopyTo(destination[..want]);
            return want;
        }
        try
        {
            _stream!.Seek(offset, SeekOrigin.Begin);
            int total = 0;
            while (total < want)
            {
                int read = _stream.Read(destination[total..want]);
                if (read <= 0) break;
                total += read;
            }
            return total;
        }
        catch
        {
            return 0;
        }
    }

    public bool ReadExact(long offset, Span<byte> destination) =>
        destination.Length == 0 || Read(offset, destination) == destination.Length;
}

/// <summary>Container header parsers for WAV, MP3, FLAC, ISO BMFF (MP4/M4A/M4V/MOV), Ogg and Matroska/WebM.</summary>
internal static partial class MediaMetadataParser
{
    const int MaxMoovBytes = 4 * 1024 * 1024;
    const int MaxTagBytes = 1024 * 1024;
    const int MaxScanBytes = 64 * 1024;
    const int MaxListBytes = 64 * 1024;

    static readonly int[] s_bitrateMpeg1L1 = [0, 32, 64, 96, 128, 160, 192, 224, 256, 288, 320, 352, 384, 416, 448, 0];
    static readonly int[] s_bitrateMpeg1L2 = [0, 32, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 384, 0];
    static readonly int[] s_bitrateMpeg1L3 = [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 0];
    static readonly int[] s_bitrateMpeg2L1 = [0, 32, 48, 56, 64, 80, 96, 112, 128, 144, 160, 176, 192, 224, 256, 0];
    static readonly int[] s_bitrateMpeg2L2 = [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160, 0];
    static readonly int[] s_sampleRatesMpeg1 = [44100, 48000, 32000, 0];
    static readonly int[] s_sampleRatesMpeg2 = [22050, 24000, 16000, 0];
    static readonly int[] s_sampleRatesMpeg25 = [11025, 12000, 8000, 0];

    public static MediaMetadata? Read(MediaSource source, string? pathHint, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            int headLength = (int)Math.Min(12, source.Length);
            if (headLength < 4) return null;
            Span<byte> head = stackalloc byte[12];
            int got = source.Read(0, head[..headLength]);
            if (got < 4) return null;
            head = head[..got];

            if (got >= 12 && Matches(head, 0, "RIFF") && Matches(head, 8, "WAVE"))
                return ParseWav(source, ct);
            if (Matches(head, 0, "fLaC"))
                return ParseFlac(source, ct);
            if (Matches(head, 0, "ID3"))
                return ParseMp3(source, ct);
            if (got >= 2 && head[0] == 0xFF && (head[1] & 0xE0) == 0xE0)
                return ParseMp3(source, ct);
            if (got >= 8)
            {
                string box = FourCc(head.Slice(4, 4));
                if (box is "ftyp" or "moov" or "mdat" or "free" or "skip" or "wide" or "styp")
                    return ParseMp4(source, pathHint, ct);
            }
            if (Matches(head, 0, "OggS"))
                return ParseOgg(source, ct);
            if (head[0] == 0x1A && head[1] == 0x45 && head[2] == 0xDF && head[3] == 0xA3)
                return ParseMatroska(source, ct);
            return null;
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }

    // ---- WAV ---------------------------------------------------------------------------------------

    static MediaMetadata? ParseWav(MediaSource source, CancellationToken ct)
    {
        long length = source.Length;
        if (length < 12) return null;
        Span<byte> riff = stackalloc byte[12];
        if (!source.ReadExact(0, riff)) return null;
        long riffSize = BinaryPrimitives.ReadUInt32LittleEndian(riff.Slice(4, 4));
        if (riffSize < 4 || 8 + riffSize > length) return null;

        int format = 0, channels = 0, bits = 0, sampleRate = 0;
        long byteRate = 0, dataSize = 0;
        bool hasFormat = false, hasData = false;
        string? title = null, artist = null, album = null;
        int? year = null;

        Span<byte> chunk = stackalloc byte[8];
        Span<byte> formatData = stackalloc byte[40];
        long offset = 12;
        int chunkCount = 0;
        while (offset + 8 <= length)
        {
            ct.ThrowIfCancellationRequested();
            if (++chunkCount > 1024) return null;
            if (!source.ReadExact(offset, chunk)) return null;
            string id = FourCc(chunk[..4]);
            long size = BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..8]);
            long dataOffset = offset + 8;
            if (size > length - dataOffset) return null;

            if (id == "fmt ")
            {
                if (size < 16) return null;
                int toRead = (int)Math.Min(size, formatData.Length);
                if (!source.ReadExact(dataOffset, formatData[..toRead])) return null;
                format = BinaryPrimitives.ReadUInt16LittleEndian(formatData[0..2]);
                channels = BinaryPrimitives.ReadUInt16LittleEndian(formatData[2..4]);
                sampleRate = (int)BinaryPrimitives.ReadUInt32LittleEndian(formatData[4..8]);
                byteRate = BinaryPrimitives.ReadUInt32LittleEndian(formatData[8..12]);
                bits = BinaryPrimitives.ReadUInt16LittleEndian(formatData[14..16]);
                if (format == 0xFFFE && toRead >= 26)
                    format = BinaryPrimitives.ReadUInt16LittleEndian(formatData[24..26]);
                if (channels <= 0 || sampleRate <= 0) return null;
                hasFormat = true;
            }
            else if (id == "data")
            {
                dataSize = size;
                hasData = true;
            }
            else if (id == "LIST" && size >= 4)
            {
                int toRead = (int)Math.Min(size, MaxListBytes);
                byte[] list = new byte[toRead];
                int listGot = source.Read(dataOffset, list);
                if (listGot >= 4 && Matches(list, 0, "INFO"))
                {
                    int pos = 4;
                    int infoCount = 0;
                    while (pos + 8 <= listGot && infoCount++ < 128)
                    {
                        string subId = FourCc(list.AsSpan(pos, 4));
                        long subSize = BinaryPrimitives.ReadUInt32LittleEndian(list.AsSpan(pos + 4, 4));
                        pos += 8;
                        if (subSize <= 0 || subSize > listGot - pos) break;
                        if (subId is "INAM" or "IART" or "IPRD" or "ICRD")
                        {
                            string value = Encoding.UTF8.GetString(list, pos, (int)subSize);
                            switch (subId)
                            {
                                case "INAM": title ??= CleanTag(value); break;
                                case "IART": artist ??= CleanTag(value); break;
                                case "IPRD": album ??= CleanTag(value); break;
                                case "ICRD": year ??= ParseYear(value); break;
                            }
                        }
                        pos += (int)subSize + (int)(subSize & 1);
                    }
                }
            }

            offset = dataOffset + size + (size & 1);
        }

        if (!hasFormat || !hasData) return null;
        int bitrateKbps = byteRate > 0
            ? (int)Math.Round(byteRate * 8d / 1000d)
            : (int)Math.Round(sampleRate * channels * bits / 1000d);
        TimeSpan? duration = byteRate > 0 ? TimeSpan.FromSeconds((double)dataSize / byteRate) : null;
        string codec = WavCodec(format);
        return new MediaMetadata("WAV", duration, 0, 0, "", codec, Math.Max(0, bitrateKbps), sampleRate, channels,
            title, artist, album, year);
    }

    static string WavCodec(int format) => format switch
    {
        1 => "PCM",
        3 => "IEEE Float",
        6 => "A-law",
        7 => "μ-law",
        0x55 => "MP3",
        0x2000 => "AC-3",
        _ => $"0x{format:X4}",
    };

    // ---- FLAC --------------------------------------------------------------------------------------

    static MediaMetadata? ParseFlac(MediaSource source, CancellationToken ct)
    {
        long length = source.Length;
        if (length < 8) return null;
        long offset = 4;
        bool hasStreamInfo = false;
        int sampleRate = 0, channels = 0;
        long totalSamples = 0;
        string? title = null, artist = null, album = null;
        int? year = null;

        Span<byte> blockHeader = stackalloc byte[4];
        Span<byte> streamInfo = stackalloc byte[34];
        int blockCount = 0;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (++blockCount > 128) return null;
            if (!source.ReadExact(offset, blockHeader)) return null;
            bool last = (blockHeader[0] & 0x80) != 0;
            int type = blockHeader[0] & 0x7F;
            int blockLength = (blockHeader[1] << 16) | (blockHeader[2] << 8) | blockHeader[3];
            long dataOffset = offset + 4;
            if (blockLength < 0 || dataOffset + blockLength > length) return null;

            if (type == 0)
            {
                if (blockLength != 34) return null;
                if (!source.ReadExact(dataOffset, streamInfo)) return null;
                ulong packed = BinaryPrimitives.ReadUInt64BigEndian(streamInfo.Slice(10, 8));
                sampleRate = (int)(packed >> 44);
                channels = (int)((packed >> 41) & 0x7) + 1;
                totalSamples = (long)(packed & 0xFFFFFFFFFUL);
                if (sampleRate <= 0 || channels <= 0) return null;
                hasStreamInfo = true;
            }
            else if (type == 4)
            {
                int toRead = Math.Min(blockLength, 512 * 1024);
                if (toRead > 0)
                {
                    byte[] commentData = new byte[toRead];
                    int got = source.Read(dataOffset, commentData);
                    if (got > 0)
                        ParseVorbisComment(commentData.AsSpan(0, got), ref title, ref artist, ref album, ref year);
                }
            }

            offset = dataOffset + blockLength;
            if (last) break;
        }

        if (!hasStreamInfo) return null;
        TimeSpan? duration = totalSamples > 0 ? TimeSpan.FromSeconds(totalSamples / (double)sampleRate) : null;
        return new MediaMetadata("FLAC", duration, 0, 0, "", "FLAC", BitrateFromSize(length, duration),
            sampleRate, channels, title, artist, album, year);
    }

    static void ParseVorbisComment(ReadOnlySpan<byte> data, ref string? title, ref string? artist,
        ref string? album, ref int? year)
    {
        int pos = 0;
        if (data.Length < 8) return;
        uint vendorLength = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(pos, 4));
        pos += 4;
        if (vendorLength > (uint)(data.Length - pos)) return;
        pos += (int)vendorLength;
        if (pos + 4 > data.Length) return;
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(pos, 4));
        pos += 4;
        int limit = (int)Math.Min(count, 256u);
        for (int i = 0; i < limit; i++)
        {
            if (pos + 4 > data.Length) break;
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(pos, 4));
            pos += 4;
            if (length > (uint)(data.Length - pos)) break;
            string line = Encoding.UTF8.GetString(data.Slice(pos, (int)length));
            pos += (int)length;
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            string key = line[..eq].Trim().ToUpperInvariant();
            string value = line[(eq + 1)..];
            switch (key)
            {
                case "TITLE": title ??= CleanTag(value); break;
                case "ARTIST": artist ??= CleanTag(value); break;
                case "ALBUM": album ??= CleanTag(value); break;
                case "DATE" or "YEAR": year ??= ParseYear(value); break;
            }
        }
    }

    // ---- MP3 ---------------------------------------------------------------------------------------

    static MediaMetadata? ParseMp3(MediaSource source, CancellationToken ct)
    {
        long length = source.Length;
        if (length < 4) return null;
        long audioOffset = 0;
        string? title = null, artist = null, album = null;
        int? year = null;

        Span<byte> id3 = stackalloc byte[10];
        if (source.ReadExact(0, id3) && Matches(id3, 0, "ID3"))
        {
            int version = id3[3];
            int flags = id3[5];
            if (version is < 2 or > 4) return null;
            int tagSize = SyncSafe(id3.Slice(6, 4));
            if (tagSize < 0) return null;
            long tagEnd = 10L + tagSize;
            if (version == 4 && (flags & 0x10) != 0) tagEnd += 10;
            if (tagEnd > length) return null;
            if (tagSize > 0)
            {
                int toRead = Math.Min(tagSize, MaxTagBytes);
                byte[] tag = new byte[toRead];
                int got = source.Read(10, tag);
                if (got > 0)
                {
                    if (version >= 3)
                        ParseId3Tags(tag.AsSpan(0, got), version, flags, ref title, ref artist, ref album, ref year);
                    else
                        ParseId3v22Tags(tag.AsSpan(0, got), ref title, ref artist, ref album, ref year);
                }
            }
            audioOffset = tagEnd;
        }

        int scanLength = (int)Math.Min(MaxScanBytes, length - audioOffset);
        if (scanLength < 4) return null;
        byte[] scan = new byte[scanLength];
        int scanGot = source.Read(audioOffset, scan);
        if (scanGot < 4) return null;

        int frameRel = -1;
        for (int i = 0; i + 4 <= scanGot; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (scan[i] != 0xFF || (scan[i + 1] & 0xE0) != 0xE0) continue;
            if (TryParseMpegHeader(scan.AsSpan(i, 4), out _))
            {
                frameRel = i;
                break;
            }
        }
        if (frameRel < 0) return null;
        if (!TryParseMpegHeader(scan.AsSpan(frameRel, 4), out MpegHeader header)) return null;
        long frameStart = audioOffset + frameRel;
        if (header.FrameLength < 4 || frameStart + header.FrameLength > length) return null;

        TimeSpan? duration = null;
        if (header.Layer == 3)
        {
            int sideInfo = header.Version == 1
                ? (header.Channels == 1 ? 17 : 32)
                : (header.Channels == 1 ? 9 : 17);
            long xingOffset = frameStart + 4 + sideInfo;
            if (xingOffset + 12 <= length)
            {
                Span<byte> xing = stackalloc byte[12];
                int got = source.Read(xingOffset, xing);
                if (got >= 8 && (Matches(xing, 0, "Xing") || Matches(xing, 0, "Info")))
                {
                    uint flags = BinaryPrimitives.ReadUInt32BigEndian(xing.Slice(4, 4));
                    if ((flags & 1) != 0 && got >= 12)
                    {
                        uint frames = BinaryPrimitives.ReadUInt32BigEndian(xing.Slice(8, 4));
                        if (frames > 0)
                            duration = TimeSpan.FromSeconds(frames * (double)header.SamplesPerFrame / header.SampleRate);
                    }
                }
            }
            if (duration is null)
            {
                long vbriOffset = frameStart + 4 + 32;
                if (vbriOffset + 18 <= length)
                {
                    Span<byte> vbri = stackalloc byte[18];
                    if (source.Read(vbriOffset, vbri) >= 18 && Matches(vbri, 0, "VBRI"))
                    {
                        uint frames = BinaryPrimitives.ReadUInt32BigEndian(vbri.Slice(14, 4));
                        if (frames > 0)
                            duration = TimeSpan.FromSeconds(frames * (double)header.SamplesPerFrame / header.SampleRate);
                    }
                }
            }
        }

        if (duration is null)
        {
            long audioBytes = length - frameStart;
            if (audioBytes > 0 && header.BitrateKbps > 0)
                duration = TimeSpan.FromSeconds(audioBytes * 8d / (header.BitrateKbps * 1000d));
        }

        string container = header.Layer == 3 ? "MP3" : "MPEG";
        string codec = header.Layer == 3 ? "MP3" : header.Layer == 2 ? "MP2" : "MP1";
        return new MediaMetadata(container, duration, 0, 0, "", codec, header.BitrateKbps, header.SampleRate,
            header.Channels, title, artist, album, year);
    }

    struct MpegHeader
    {
        public int Version;
        public int Layer;
        public int BitrateKbps;
        public int SampleRate;
        public int Channels;
        public int SamplesPerFrame;
        public int FrameLength;
    }

    static bool TryParseMpegHeader(ReadOnlySpan<byte> data, out MpegHeader header)
    {
        header = default;
        if (data.Length < 4 || data[0] != 0xFF || (data[1] & 0xE0) != 0xE0) return false;
        int versionBits = (data[1] >> 3) & 0x3;
        int layerBits = (data[1] >> 1) & 0x3;
        int bitrateIndex = data[2] >> 4;
        int sampleRateIndex = (data[2] >> 2) & 0x3;
        int padding = (data[2] >> 1) & 0x1;
        int channelMode = (data[3] >> 6) & 0x3;
        if (versionBits == 1 || layerBits == 0 || bitrateIndex is 0 or 15 || sampleRateIndex == 3) return false;

        int version = versionBits == 3 ? 1 : versionBits == 2 ? 2 : 25;
        int layer = 4 - layerBits;
        int[] bitrateTable = (version, layer) switch
        {
            (1, 1) => s_bitrateMpeg1L1,
            (1, 2) => s_bitrateMpeg1L2,
            (1, 3) => s_bitrateMpeg1L3,
            (_, 1) => s_bitrateMpeg2L1,
            _ => s_bitrateMpeg2L2,
        };
        int bitrate = bitrateTable[bitrateIndex];
        int sampleRate = version switch
        {
            1 => s_sampleRatesMpeg1[sampleRateIndex],
            2 => s_sampleRatesMpeg2[sampleRateIndex],
            _ => s_sampleRatesMpeg25[sampleRateIndex],
        };
        if (bitrate <= 0 || sampleRate <= 0) return false;

        int samplesPerFrame = layer == 1 ? 384 : layer == 2 ? 1152 : (version == 1 ? 1152 : 576);
        int frameLength = layer == 1
            ? ((12 * bitrate * 1000 / sampleRate) + padding) * 4
            : layer == 3 && version != 1
                ? (72 * bitrate * 1000 / sampleRate) + padding
                : (144 * bitrate * 1000 / sampleRate) + padding;
        if (frameLength < 4) return false;

        header.Version = version;
        header.Layer = layer;
        header.BitrateKbps = bitrate;
        header.SampleRate = sampleRate;
        header.Channels = channelMode == 3 ? 1 : 2;
        header.SamplesPerFrame = samplesPerFrame;
        header.FrameLength = frameLength;
        return true;
    }

    static void ParseId3Tags(ReadOnlySpan<byte> tag, int version, int flags,
        ref string? title, ref string? artist, ref string? album, ref int? year)
    {
        int pos = 0;
        if ((flags & 0x40) != 0)
        {
            if (version == 3)
            {
                if (tag.Length < 4) return;
                long skip = 4 + BinaryPrimitives.ReadUInt32BigEndian(tag[..4]);
                if (skip < 4 || skip > tag.Length) return;
                pos = (int)skip;
            }
            else
            {
                if (tag.Length < 4) return;
                int skip = SyncSafe(tag[..4]);
                if (skip < 4 || skip > tag.Length) return;
                pos = skip;
            }
        }

        int count = 0;
        while (pos + 10 <= tag.Length && count++ < 512)
        {
            if (tag[pos] == 0) break;
            bool valid = true;
            for (int i = 0; i < 4; i++)
            {
                byte c = tag[pos + i];
                if (!((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))) { valid = false; break; }
            }
            if (!valid) break;
            string id = Encoding.ASCII.GetString(tag.Slice(pos, 4));
            int size;
            if (version == 4)
            {
                size = SyncSafe(tag.Slice(pos + 4, 4));
                if (size < 0) break;
            }
            else
            {
                uint raw = BinaryPrimitives.ReadUInt32BigEndian(tag.Slice(pos + 4, 4));
                if (raw > int.MaxValue) break;
                size = (int)raw;
            }
            if (size <= 0 || size > tag.Length - pos - 10) break;
            int dataStart = pos + 10;
            if (id is "TIT2" or "TPE1" or "TALB" or "TDRC" or "TYER")
            {
                string? value = DecodeId3Text(tag.Slice(dataStart, size));
                switch (id)
                {
                    case "TIT2": title ??= CleanTag(value); break;
                    case "TPE1": artist ??= CleanTag(value); break;
                    case "TALB": album ??= CleanTag(value); break;
                    case "TDRC" or "TYER": year ??= ParseYear(value); break;
                }
            }
            pos = dataStart + size;
        }
    }

    static void ParseId3v22Tags(ReadOnlySpan<byte> tag,
        ref string? title, ref string? artist, ref string? album, ref int? year)
    {
        int pos = 0;
        int count = 0;
        while (pos + 6 <= tag.Length && count++ < 512)
        {
            if (tag[pos] == 0) break;
            string id = Encoding.ASCII.GetString(tag.Slice(pos, 3));
            int size = (tag[pos + 3] << 16) | (tag[pos + 4] << 8) | tag[pos + 5];
            if (size <= 0 || size > tag.Length - pos - 6) break;
            if (id is "TT2" or "TP1" or "TAL" or "TYE")
            {
                string? value = DecodeId3Text(tag.Slice(pos + 6, size));
                switch (id)
                {
                    case "TT2": title ??= CleanTag(value); break;
                    case "TP1": artist ??= CleanTag(value); break;
                    case "TAL": album ??= CleanTag(value); break;
                    case "TYE": year ??= ParseYear(value); break;
                }
            }
            pos += 6 + size;
        }
    }

    static string? DecodeId3Text(ReadOnlySpan<byte> data)
    {
        if (data.Length == 0) return null;
        byte encoding = data[0];
        ReadOnlySpan<byte> payload = data[1..];
        string text;
        switch (encoding)
        {
            case 0:
                text = Encoding.Latin1.GetString(payload);
                break;
            case 1:
                if (payload.Length >= 2 && payload[0] == 0xFF && payload[1] == 0xFE)
                    text = Encoding.Unicode.GetString(payload[2..]);
                else if (payload.Length >= 2 && payload[0] == 0xFE && payload[1] == 0xFF)
                    text = Encoding.BigEndianUnicode.GetString(payload[2..]);
                else
                    text = Encoding.Unicode.GetString(payload);
                break;
            case 2:
                text = Encoding.BigEndianUnicode.GetString(payload);
                break;
            case 3:
                text = Encoding.UTF8.GetString(payload);
                break;
            default:
                text = Encoding.Latin1.GetString(payload);
                break;
        }
        int nul = text.IndexOf('\0');
        if (nul >= 0) text = text[..nul];
        return text;
    }

    static int SyncSafe(ReadOnlySpan<byte> data)
    {
        if (data.Length < 4) return -1;
        if ((data[0] & 0x80) != 0 || (data[1] & 0x80) != 0 || (data[2] & 0x80) != 0 || (data[3] & 0x80) != 0)
            return -1;
        return (data[0] << 21) | (data[1] << 14) | (data[2] << 7) | data[3];
    }

    // ---- ISO BMFF (MP4/M4A/M4V/MOV) ----------------------------------------------------------------

    sealed class Mp4Info
    {
        public string? Brand;
        public bool HasMovie;
        public uint MovieTimescale;
        public ulong MovieDuration;
        public bool MovieDurationUnknown;
        public TimeSpan? FallbackDuration;
        public int Width;
        public int Height;
        public string VideoCodec = "";
        public string AudioCodec = "";
        public int SampleRate;
        public int Channels;
        public string? Title;
        public string? Artist;
        public string? Album;
        public int? Year;
        public List<TrakInfo>? Tracks;
    }

    sealed class TrakInfo
    {
        public string Handler = "";
        public uint Timescale;
        public ulong Duration;
        public bool DurationUnknown;
        public int Width;
        public int Height;
        public string SampleFormat = "";
        public int EntryWidth;
        public int EntryHeight;
        public int EntryChannels;
        public int EntrySampleRate;
    }

    static MediaMetadata? ParseMp4(MediaSource source, string? pathHint, CancellationToken ct)
    {
        long length = source.Length;
        long offset = 0;
        int atomCount = 0;
        string brand = "";
        long moovOffset = -1;
        long moovSize = 0;
        Span<byte> boxHeader = stackalloc byte[16];
        Span<byte> brandBytes = stackalloc byte[4];

        while (offset + 8 <= length)
        {
            ct.ThrowIfCancellationRequested();
            if (++atomCount > 1024) return null;
            if (!source.ReadExact(offset, boxHeader[..8])) return null;
            uint size32 = BinaryPrimitives.ReadUInt32BigEndian(boxHeader[..4]);
            string type = FourCc(boxHeader.Slice(4, 4));
            long size;
            int headerSize = 8;
            if (size32 == 1)
            {
                if (!source.ReadExact(offset + 8, boxHeader.Slice(8, 8))) return null;
                ulong big = BinaryPrimitives.ReadUInt64BigEndian(boxHeader.Slice(8, 8));
                if (big > (ulong)long.MaxValue) return null;
                size = (long)big;
                headerSize = 16;
            }
            else if (size32 == 0)
            {
                size = length - offset;
            }
            else
            {
                size = size32;
            }
            if (size < headerSize || size > length - offset) return null;
            long payloadOffset = offset + headerSize;
            long payloadLength = size - headerSize;

            if (type == "ftyp")
            {
                if (payloadLength < 4) return null;
                if (source.ReadExact(payloadOffset, brandBytes)) brand = FourCc(brandBytes);
            }
            else if (type == "moov" && moovOffset < 0)
            {
                moovOffset = payloadOffset;
                moovSize = payloadLength;
            }
            offset += size;
        }

        if (moovOffset < 0 || moovSize <= 0 || moovSize > MaxMoovBytes) return null;
        byte[] moov = new byte[(int)moovSize];
        if (!source.ReadExact(moovOffset, moov)) return null;

        var info = new Mp4Info { Brand = brand };
        if (!ParseMoov(moov, info, 0, ct)) return null;
        if (!info.HasMovie) return null;
        ApplyTracks(info, ct);

        TimeSpan? duration = null;
        if (!info.MovieDurationUnknown && info.MovieTimescale > 0)
        {
            double seconds = info.MovieDuration / (double)info.MovieTimescale;
            if (seconds > 0 && double.IsFinite(seconds)) duration = TimeSpan.FromSeconds(seconds);
        }
        duration ??= info.FallbackDuration;

        return new MediaMetadata(ContainerFromMp4(brand, pathHint), duration, info.Width, info.Height,
            info.VideoCodec, info.AudioCodec, BitrateFromSize(length, duration), info.SampleRate, info.Channels,
            info.Title, info.Artist, info.Album, info.Year);
    }

    static void ApplyTracks(Mp4Info info, CancellationToken ct)
    {
        if (info.Tracks is null) return;
        foreach (TrakInfo track in info.Tracks)
        {
            ct.ThrowIfCancellationRequested();
            bool audio = track.Handler == "soun" || (track.Handler.Length == 0 && IsAudioFormat(track.SampleFormat));
            bool video = track.Handler == "vide" || (track.Handler.Length == 0 && (track.Width > 0 || IsVideoFormat(track.SampleFormat)));
            if (video && !audio)
            {
                int width = track.Width > 0 ? track.Width : track.EntryWidth;
                int height = track.Height > 0 ? track.Height : track.EntryHeight;
                if (width > 0 && height > 0 && info.Width == 0 && info.Height == 0)
                {
                    info.Width = width;
                    info.Height = height;
                }
                if (info.VideoCodec.Length == 0 && !string.IsNullOrWhiteSpace(track.SampleFormat))
                    info.VideoCodec = MapVideoCodec(track.SampleFormat);
            }
            else if (audio)
            {
                if (info.AudioCodec.Length == 0 && !string.IsNullOrWhiteSpace(track.SampleFormat))
                    info.AudioCodec = MapAudioCodec(track.SampleFormat);
                if (info.Channels == 0 && track.EntryChannels > 0)
                    info.Channels = track.EntryChannels;
                if (info.SampleRate == 0)
                {
                    int sampleRate = track.EntrySampleRate > 0 ? track.EntrySampleRate
                        : track.Timescale <= 384000 ? (int)track.Timescale : 0;
                    if (sampleRate > 0) info.SampleRate = sampleRate;
                }
            }
            if (info.FallbackDuration is null && !track.DurationUnknown && track.Timescale > 0 && track.Duration > 0)
            {
                double seconds = track.Duration / (double)track.Timescale;
                if (seconds > 0 && double.IsFinite(seconds)) info.FallbackDuration = TimeSpan.FromSeconds(seconds);
            }
        }
    }

    static bool ParseMoov(ReadOnlySpan<byte> data, Mp4Info info, int depth, CancellationToken ct)
    {
        if (depth > 8) return false;
        int pos = 0;
        int count = 0;
        while (pos + 8 <= data.Length)
        {
            ct.ThrowIfCancellationRequested();
            if (++count > 2048) return false;
            if (!ReadBoxHeader(data, ref pos, out string type, out ReadOnlySpan<byte> payload)) return false;
            if (type == "mvhd")
            {
                if (!ParseMvhd(payload, info)) return false;
            }
            else if (type == "trak")
            {
                var track = new TrakInfo();
                if (!ParseTrak(payload, track, depth + 1, ct)) return false;
                (info.Tracks ??= new List<TrakInfo>()).Add(track);
            }
            else if (type == "udta")
            {
                if (!ParseUdta(payload, info, depth + 1, ct)) return false;
            }
            else if (type == "meta")
            {
                if (payload.Length < 4) return false;
                if (!ParseMeta(payload[4..], info, depth + 1, ct)) return false;
            }
        }
        return TrailingOk(data, pos);
    }

    static bool ParseMvhd(ReadOnlySpan<byte> payload, Mp4Info info)
    {
        if (payload.Length < 4) return false;
        int version = payload[0];
        uint timescale;
        ulong duration;
        bool unknown;
        if (version == 1)
        {
            if (payload.Length < 32) return false;
            timescale = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(20, 4));
            duration = BinaryPrimitives.ReadUInt64BigEndian(payload.Slice(24, 8));
            unknown = duration == ulong.MaxValue;
        }
        else
        {
            if (payload.Length < 20) return false;
            timescale = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(12, 4));
            uint duration32 = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(16, 4));
            duration = duration32;
            unknown = duration32 == uint.MaxValue;
        }
        if (timescale == 0) return false;
        info.HasMovie = true;
        info.MovieTimescale = timescale;
        info.MovieDuration = duration;
        info.MovieDurationUnknown = unknown;
        return true;
    }

    static bool ParseTrak(ReadOnlySpan<byte> data, TrakInfo track, int depth, CancellationToken ct)
    {
        if (depth > 8) return false;
        int pos = 0;
        int count = 0;
        while (pos + 8 <= data.Length)
        {
            ct.ThrowIfCancellationRequested();
            if (++count > 512) return false;
            if (!ReadBoxHeader(data, ref pos, out string type, out ReadOnlySpan<byte> payload)) return false;
            if (type == "tkhd")
            {
                if (!ParseTkhd(payload, track)) return false;
            }
            else if (type == "mdia")
            {
                if (!ParseMdia(payload, track, depth + 1, ct)) return false;
            }
        }
        return TrailingOk(data, pos);
    }

    static bool ParseTkhd(ReadOnlySpan<byte> payload, TrakInfo track)
    {
        if (payload.Length < 4) return false;
        int version = payload[0];
        int widthOffset = version == 1 ? 88 : 76;
        if (payload.Length < widthOffset + 8) return false;
        uint width = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(widthOffset, 4));
        uint height = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(widthOffset + 4, 4));
        track.Width = (int)(width >> 16);
        track.Height = (int)(height >> 16);
        return true;
    }

    static bool ParseMdia(ReadOnlySpan<byte> data, TrakInfo track, int depth, CancellationToken ct)
    {
        if (depth > 8) return false;
        int pos = 0;
        int count = 0;
        while (pos + 8 <= data.Length)
        {
            ct.ThrowIfCancellationRequested();
            if (++count > 512) return false;
            if (!ReadBoxHeader(data, ref pos, out string type, out ReadOnlySpan<byte> payload)) return false;
            if (type == "mdhd")
            {
                if (!ParseMdhd(payload, track)) return false;
            }
            else if (type == "hdlr")
            {
                if (payload.Length < 12) return false;
                track.Handler = FourCc(payload.Slice(8, 4)).Trim();
            }
            else if (type == "minf")
            {
                if (!ParseMinf(payload, track, depth + 1, ct)) return false;
            }
        }
        return TrailingOk(data, pos);
    }

    static bool ParseMdhd(ReadOnlySpan<byte> payload, TrakInfo track)
    {
        if (payload.Length < 4) return false;
        int version = payload[0];
        if (version == 1)
        {
            if (payload.Length < 32) return false;
            track.Timescale = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(20, 4));
            ulong duration = BinaryPrimitives.ReadUInt64BigEndian(payload.Slice(24, 8));
            track.DurationUnknown = duration == ulong.MaxValue;
            track.Duration = duration;
        }
        else
        {
            if (payload.Length < 20) return false;
            track.Timescale = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(12, 4));
            uint duration = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(16, 4));
            track.DurationUnknown = duration == uint.MaxValue;
            track.Duration = duration;
        }
        return true;
    }

    static bool ParseMinf(ReadOnlySpan<byte> data, TrakInfo track, int depth, CancellationToken ct)
    {
        if (depth > 8) return false;
        int pos = 0;
        int count = 0;
        while (pos + 8 <= data.Length)
        {
            ct.ThrowIfCancellationRequested();
            if (++count > 512) return false;
            if (!ReadBoxHeader(data, ref pos, out string type, out ReadOnlySpan<byte> payload)) return false;
            if (type == "stbl" && !ParseStbl(payload, track, depth + 1, ct)) return false;
        }
        return TrailingOk(data, pos);
    }

    static bool ParseStbl(ReadOnlySpan<byte> data, TrakInfo track, int depth, CancellationToken ct)
    {
        if (depth > 8) return false;
        int pos = 0;
        int count = 0;
        while (pos + 8 <= data.Length)
        {
            ct.ThrowIfCancellationRequested();
            if (++count > 512) return false;
            if (!ReadBoxHeader(data, ref pos, out string type, out ReadOnlySpan<byte> payload)) return false;
            if (type == "stsd" && !ParseStsd(payload, track)) return false;
        }
        return TrailingOk(data, pos);
    }

    static bool ParseStsd(ReadOnlySpan<byte> payload, TrakInfo track)
    {
        if (payload.Length < 8) return false;
        uint entryCount = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(4, 4));
        if (entryCount == 0) return true;
        int pos = 8;
        if (pos + 8 > payload.Length) return false;
        long size = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(pos, 4));
        if (size < 8 || size > payload.Length - pos) return false;
        string format = FourCc(payload.Slice(pos + 4, 4));
        track.SampleFormat = format.Trim();
        int entryLength = (int)size - 8;
        ReadOnlySpan<byte> entry = payload.Slice(pos + 8, entryLength);
        if (entry.Length >= 28)
        {
            track.EntryWidth = BinaryPrimitives.ReadUInt16BigEndian(entry.Slice(24, 2));
            track.EntryHeight = BinaryPrimitives.ReadUInt16BigEndian(entry.Slice(26, 2));
            track.EntryChannels = BinaryPrimitives.ReadUInt16BigEndian(entry.Slice(16, 2));
            uint sampleRate = BinaryPrimitives.ReadUInt32BigEndian(entry.Slice(24, 4));
            track.EntrySampleRate = (int)(sampleRate >> 16);
        }
        return true;
    }

    static bool ParseUdta(ReadOnlySpan<byte> data, Mp4Info info, int depth, CancellationToken ct)
    {
        if (depth > 8) return false;
        int pos = 0;
        int count = 0;
        while (pos + 8 <= data.Length)
        {
            ct.ThrowIfCancellationRequested();
            if (++count > 256) return false;
            if (!ReadBoxHeader(data, ref pos, out string type, out ReadOnlySpan<byte> payload)) return false;
            if (type == "meta")
            {
                if (payload.Length < 4) return false;
                if (!ParseMeta(payload[4..], info, depth + 1, ct)) return false;
            }
        }
        return TrailingOk(data, pos);
    }

    static bool ParseMeta(ReadOnlySpan<byte> data, Mp4Info info, int depth, CancellationToken ct)
    {
        if (depth > 10) return false;
        int pos = 0;
        int count = 0;
        while (pos + 8 <= data.Length)
        {
            ct.ThrowIfCancellationRequested();
            if (++count > 256) return false;
            if (!ReadBoxHeader(data, ref pos, out string type, out ReadOnlySpan<byte> payload)) return false;
            if (type == "ilst" && !ParseIlst(payload, info)) return false;
        }
        return TrailingOk(data, pos);
    }

    static bool ParseIlst(ReadOnlySpan<byte> data, Mp4Info info)
    {
        int pos = 0;
        int count = 0;
        while (pos + 8 <= data.Length)
        {
            if (++count > 256) return false;
            if (!ReadBoxHeader(data, ref pos, out string type, out ReadOnlySpan<byte> payload)) return false;
            int inner = 0;
            int innerCount = 0;
            while (inner + 8 <= payload.Length && innerCount++ < 16)
            {
                if (!ReadBoxHeader(payload, ref inner, out string childType, out ReadOnlySpan<byte> dataPayload)) return false;
                if (childType != "data" || dataPayload.Length < 8) continue;
                uint typeIndicator = BinaryPrimitives.ReadUInt32BigEndian(dataPayload[..4]);
                ReadOnlySpan<byte> valueBytes = dataPayload[8..];
                string value = typeIndicator == 2
                    ? Encoding.BigEndianUnicode.GetString(valueBytes)
                    : Encoding.UTF8.GetString(valueBytes);
                value = CleanTag(value) ?? "";
                if (value.Length == 0) break;
                switch (type)
                {
                    case "\u00A9nam": info.Title ??= value; break;
                    case "\u00A9ART": info.Artist ??= value; break;
                    case "\u00A9alb": info.Album ??= value; break;
                    case "\u00A9day": info.Year ??= ParseYear(value); break;
                }
                break;
            }
        }
        return TrailingOk(data, pos);
    }

    static bool ReadBoxHeader(ReadOnlySpan<byte> data, ref int pos, out string type, out ReadOnlySpan<byte> payload)
    {
        type = "";
        payload = default;
        if (pos < 0 || pos + 8 > data.Length) return false;
        long size = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(pos, 4));
        type = FourCc(data.Slice(pos + 4, 4));
        int headerSize = 8;
        if (size == 1)
        {
            if (pos + 16 > data.Length) return false;
            ulong big = BinaryPrimitives.ReadUInt64BigEndian(data.Slice(pos + 8, 8));
            if (big > int.MaxValue) return false;
            size = (long)big;
            headerSize = 16;
        }
        else if (size == 0)
        {
            size = data.Length - pos;
        }
        if (size < headerSize || size > data.Length - pos) return false;
        payload = data.Slice(pos + headerSize, (int)size - headerSize);
        pos += (int)size;
        return true;
    }

    static bool TrailingOk(ReadOnlySpan<byte> data, int pos)
    {
        if (pos == data.Length) return true;
        if (pos > data.Length) return false;
        for (int i = pos; i < data.Length; i++)
            if (data[i] != 0) return false;
        return true;
    }

    static string ContainerFromMp4(string? brand, string? pathHint)
    {
        string value = (brand ?? "").Trim();
        string ext = string.IsNullOrEmpty(pathHint) ? "" : Path.GetExtension(pathHint).ToLowerInvariant();
        if (value.Equals("qt", StringComparison.OrdinalIgnoreCase)) return "MOV";
        if (value.StartsWith("3gp", StringComparison.OrdinalIgnoreCase) || value.StartsWith("3g2", StringComparison.OrdinalIgnoreCase)) return "3GP";
        if (value.Equals("M4A", StringComparison.OrdinalIgnoreCase) || ext == ".m4a") return "M4A";
        if (value.Equals("M4V", StringComparison.OrdinalIgnoreCase) || ext == ".m4v") return "M4V";
        if (ext == ".mov") return "MOV";
        return "MP4";
    }

    static string MapVideoCodec(string fourcc) => fourcc switch
    {
        "avc1" or "avc3" => "H.264",
        "hvc1" or "hev1" => "H.265",
        "vp09" => "VP9",
        "av01" => "AV1",
        "mp4v" => "MPEG-4",
        "apch" or "apcn" or "apcs" or "apco" or "ap4h" => "ProRes",
        "dvh1" or "dvhe" => "Dolby Vision",
        "jpeg" => "Motion JPEG",
        _ => FriendlyFourCc(fourcc),
    };

    static string MapAudioCodec(string fourcc) => fourcc switch
    {
        "mp4a" => "AAC",
        "Opus" or "opus" => "Opus",
        "alac" => "ALAC",
        "ac-3" => "AC-3",
        "ec-3" => "E-AC-3",
        "fLaC" or "FLAC" or "flac" => "FLAC",
        "mp3 " or ".mp3" => "MP3",
        "sowt" or "twos" or "lpcm" => "PCM",
        "samr" => "AMR-NB",
        "sawb" => "AMR-WB",
        _ => FriendlyFourCc(fourcc),
    };

    static bool IsVideoFormat(string fourcc) => fourcc is
        "avc1" or "avc3" or "hvc1" or "hev1" or "vp08" or "vp09" or "av01" or "mp4v" or "apch" or "apcn" or "apcs" or "apco" or "ap4h" or "jpeg";

    static bool IsAudioFormat(string fourcc) => fourcc is
        "mp4a" or "Opus" or "opus" or "alac" or "ac-3" or "ec-3" or "fLaC" or "FLAC" or "flac" or "mp3 " or ".mp3" or "sowt" or "twos" or "lpcm" or "samr" or "sawb";

    static string FriendlyFourCc(string fourcc)
    {
        string trimmed = fourcc.Trim();
        if (trimmed.Length == 0) return "";
        char[] chars = trimmed.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
            if (chars[i] < 32 || chars[i] > 126) chars[i] = '?';
        return new string(chars).ToUpperInvariant();
    }

    // ---- Shared helpers ----------------------------------------------------------------------------

    static int BitrateFromSize(long size, TimeSpan? duration)
    {
        if (size <= 0 || duration is null || duration.Value.TotalSeconds <= 0) return 0;
        double kbps = size * 8d / duration.Value.TotalSeconds / 1000d;
        if (!double.IsFinite(kbps) || kbps <= 0) return 0;
        if (kbps >= int.MaxValue) return int.MaxValue;
        return (int)Math.Round(kbps);
    }

    static bool Matches(ReadOnlySpan<byte> data, int offset, string ascii)
    {
        if (offset < 0 || offset + ascii.Length > data.Length) return false;
        for (int i = 0; i < ascii.Length; i++)
            if (data[offset + i] != (byte)ascii[i]) return false;
        return true;
    }

    static string FourCc(ReadOnlySpan<byte> data) => Encoding.Latin1.GetString(data);

    static string? CleanTag(string? value)
    {
        if (string.IsNullOrEmpty(value)) return null;
        var builder = new StringBuilder(value.Length);
        foreach (char c in value)
        {
            if (c == '\0' || c == '\uFEFF') continue;
            if (char.IsControl(c))
            {
                if (c is '\r' or '\n' or '\t') builder.Append(' ');
                continue;
            }
            builder.Append(c);
        }
        string cleaned = builder.ToString().Trim();
        if (cleaned.Length == 0) return null;
        return cleaned.Length > 200 ? cleaned[..200] : cleaned;
    }

    static int? ParseYear(string? value)
    {
        if (string.IsNullOrEmpty(value)) return null;
        int run = 0;
        int start = -1;
        for (int i = 0; i < value.Length; i++)
        {
            if (value[i] >= '0' && value[i] <= '9')
            {
                if (run == 0) start = i;
                run++;
                if (run == 4)
                {
                    int year = (value[start] - '0') * 1000 + (value[start + 1] - '0') * 100
                        + (value[start + 2] - '0') * 10 + (value[start + 3] - '0');
                    return year is >= 1000 and <= 2999 ? year : null;
                }
            }
            else
            {
                run = 0;
                start = -1;
            }
        }
        return null;
    }
}

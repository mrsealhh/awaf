using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace Awaf.Core;

internal static partial class MediaMetadataParser
{
    // ---- Ogg (Vorbis / Opus) -----------------------------------------------------------------------

    const int MaxOggHeaderScanBytes = 1024 * 1024;
    const int MaxOggPacketBytes = 512 * 1024;
    const int MaxOggTailBytes = 256 * 1024;
    const int MaxOggStreams = 16;

    struct OggPageInfo
    {
        public int SegmentCount;
        public int HeaderLength;
        public int PayloadLength;
        public int TotalLength;
        public byte Flags;
        public long Granule;
        public uint Serial;
    }

    sealed class OggStreamState
    {
        public readonly List<byte> Pending = [];
        public string Codec = "";
        public int SampleRate;
        public int Channels;
        public int PreSkip;
        public bool HasComments;
        public string? Title;
        public string? Artist;
        public string? Album;
        public int? Year;
    }

    static bool TryParseOggPage(ReadOnlySpan<byte> data, int offset, out OggPageInfo page)
    {
        page = default;
        if (offset < 0 || offset + 27 > data.Length) return false;
        if (data[offset] != (byte)'O' || data[offset + 1] != (byte)'g' ||
            data[offset + 2] != (byte)'g' || data[offset + 3] != (byte)'S') return false;
        if (data[offset + 4] != 0) return false;
        byte flags = data[offset + 5];
        if ((flags & 0xF8) != 0) return false;
        int segmentCount = data[offset + 26];
        int headerLength = 27 + segmentCount;
        if (offset + headerLength > data.Length) return false;
        int payloadLength = 0;
        for (int i = 0; i < segmentCount; i++)
            payloadLength += data[offset + 27 + i];
        int totalLength = headerLength + payloadLength;
        if (offset + totalLength > data.Length) return false;
        page.SegmentCount = segmentCount;
        page.HeaderLength = headerLength;
        page.PayloadLength = payloadLength;
        page.TotalLength = totalLength;
        page.Flags = flags;
        page.Granule = BinaryPrimitives.ReadInt64LittleEndian(data.Slice(offset + 6, 8));
        page.Serial = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset + 14, 4));
        return true;
    }

    static MediaMetadata? ParseOgg(MediaSource source, CancellationToken ct)
    {
        long length = source.Length;
        if (length < 27) return null;
        int scanLength = (int)Math.Min(length, MaxOggHeaderScanBytes);
        byte[] scan = new byte[scanLength];
        int got = source.Read(0, scan);
        if (got < 27) return null;
        ReadOnlySpan<byte> data = scan.AsSpan(0, got);

        var states = new Dictionary<uint, OggStreamState>();
        uint audioSerial = 0;
        OggStreamState? audioState = null;
        int offset = 0;
        int pageCount = 0;
        while (offset + 27 <= data.Length && pageCount++ < 4096)
        {
            ct.ThrowIfCancellationRequested();
            if (!TryParseOggPage(data, offset, out OggPageInfo page))
            {
                if (pageCount == 1) return null;
                break;
            }
            if (!states.TryGetValue(page.Serial, out OggStreamState? state))
            {
                if (states.Count >= MaxOggStreams)
                {
                    offset += page.TotalLength;
                    continue;
                }
                state = new OggStreamState();
                states[page.Serial] = state;
            }

            int payloadPos = offset + page.HeaderLength;
            for (int i = 0; i < page.SegmentCount; i++)
            {
                int lacing = data[offset + 27 + i];
                if (state.Pending.Count + lacing <= MaxOggPacketBytes)
                {
                    for (int b = 0; b < lacing; b++) state.Pending.Add(data[payloadPos + b]);
                }
                else
                {
                    state.Pending.Clear();
                }
                payloadPos += lacing;
                if (lacing < 255)
                {
                    if (state.Pending.Count > 0)
                    {
                        byte[] packet = state.Pending.ToArray();
                        FeedOggPacket(state, packet);
                        if (audioState is null && state.Codec.Length > 0)
                        {
                            audioSerial = page.Serial;
                            audioState = state;
                        }
                    }
                    state.Pending.Clear();
                }
            }
            offset += page.TotalLength;
            if (audioState is not null && audioState.HasComments) break;
        }

        if (audioState is null || audioState.Codec.Length == 0) return null;
        if (audioState.SampleRate <= 0 || audioState.Channels <= 0) return null;

        long lastGranule = FindLastOggGranule(source, audioSerial, ct);
        TimeSpan? duration = null;
        if (lastGranule > 0)
        {
            double seconds;
            if (audioState.Codec == "Opus")
            {
                long samples = Math.Max(0, lastGranule - audioState.PreSkip);
                seconds = samples / 48000d;
            }
            else
            {
                seconds = lastGranule / (double)audioState.SampleRate;
            }
            if (seconds > 0 && double.IsFinite(seconds) && seconds <= TimeSpan.MaxValue.TotalSeconds)
                duration = TimeSpan.FromSeconds(seconds);
        }

        int bitrate = BitrateFromSize(length, duration);
        return new MediaMetadata("OGG", duration, 0, 0, "", audioState.Codec, bitrate,
            audioState.SampleRate, audioState.Channels,
            audioState.Title, audioState.Artist, audioState.Album, audioState.Year);
    }

    static void FeedOggPacket(OggStreamState state, byte[] packet)
    {
        if (state.Codec.Length == 0)
        {
            if (packet.Length >= 19 && Matches(packet, 0, "OpusHead"))
            {
                int channels = packet[9];
                if (channels <= 0) return;
                state.Codec = "Opus";
                state.Channels = channels;
                state.PreSkip = BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(10, 2));
                state.SampleRate = 48000;
            }
            else if (packet.Length >= 30 && packet[0] == 1 && Matches(packet, 1, "vorbis"))
            {
                int channels = packet[11];
                uint rate = BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(12, 4));
                if (channels <= 0 || rate == 0 || rate > int.MaxValue) return;
                state.Codec = "Vorbis";
                state.Channels = channels;
                state.SampleRate = (int)rate;
            }
            return;
        }

        if (state.HasComments) return;
        if (state.Codec == "Vorbis")
        {
            if (packet.Length >= 7 && packet[0] == 3 && Matches(packet, 1, "vorbis"))
            {
                string? title = state.Title, artist = state.Artist, album = state.Album;
                int? year = state.Year;
                ParseVorbisComment(packet.AsSpan(7), ref title, ref artist, ref album, ref year);
                state.Title = title;
                state.Artist = artist;
                state.Album = album;
                state.Year = year;
                state.HasComments = true;
            }
        }
        else if (state.Codec == "Opus")
        {
            if (packet.Length >= 8 && Matches(packet, 0, "OpusTags"))
            {
                string? title = state.Title, artist = state.Artist, album = state.Album;
                int? year = state.Year;
                ParseVorbisComment(packet.AsSpan(8), ref title, ref artist, ref album, ref year);
                state.Title = title;
                state.Artist = artist;
                state.Album = album;
                state.Year = year;
                state.HasComments = true;
            }
        }
    }

    static long FindLastOggGranule(MediaSource source, uint serial, CancellationToken ct)
    {
        long length = source.Length;
        if (length < 27) return -1;
        int tailLength = (int)Math.Min(length, MaxOggTailBytes);
        long tailStart = length - tailLength;
        byte[] tail = new byte[tailLength];
        int got = source.Read(tailStart, tail);
        if (got < 27) return -1;
        long last = -1;
        int pos = 0;
        while (pos + 27 <= got)
        {
            ct.ThrowIfCancellationRequested();
            int idx = -1;
            for (int i = pos; i + 4 <= got; i++)
            {
                if (tail[i] == (byte)'O' && tail[i + 1] == (byte)'g' && tail[i + 2] == (byte)'g' && tail[i + 3] == (byte)'S')
                {
                    idx = i;
                    break;
                }
            }
            if (idx < 0) break;
            if (TryParseOggPage(tail.AsSpan(0, got), idx, out OggPageInfo page))
            {
                if (page.Serial == serial && page.Granule >= 0) last = page.Granule;
                pos = idx + page.TotalLength;
            }
            else
            {
                pos = idx + 1;
            }
        }
        return last;
    }

    // ---- Matroska / WebM ---------------------------------------------------------------------------

    const int MaxMatroskaScanBytes = 8 * 1024 * 1024;

    sealed class MatroskaState
    {
        public string DocType = "";
        public ulong TimecodeScale = 1_000_000UL;
        public double? DurationUnits;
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
        public bool VideoTrackFound;
        public bool AudioTrackFound;
    }

    static MediaMetadata? ParseMatroska(MediaSource source, CancellationToken ct)
    {
        long length = source.Length;
        if (length < 8) return null;
        bool fullFileLoaded = length <= MaxMatroskaScanBytes;
        int scanLength = (int)Math.Min(length, MaxMatroskaScanBytes);
        byte[] buffer = new byte[scanLength];
        int got = source.Read(0, buffer);
        if (got < 8) return null;
        ReadOnlySpan<byte> data = buffer.AsSpan(0, got);

        int pos = 0;
        if (!TryReadMatroskaElement(data, ref pos, out uint headerId, out long headerSize, out bool headerUnknown) ||
            headerId != 0x1A45DFA3 || headerUnknown || headerSize < 0 || headerSize > data.Length - pos)
            return null;
        ReadOnlySpan<byte> headerPayload = data.Slice(pos, (int)headerSize);
        pos += (int)headerSize;
        var state = new MatroskaState();
        if (!ParseMatroskaEbmlHeader(headerPayload, state, ct)) return null;
        bool isWebm = state.DocType.Equals("webm", StringComparison.OrdinalIgnoreCase);
        bool isMatroska = state.DocType.Equals("matroska", StringComparison.OrdinalIgnoreCase);
        if (!isWebm && !isMatroska) return null;

        // Locate the Segment element after the EBML header (skipping Void/CRC elements).
        bool foundSegment = false;
        int segmentGuard = 0;
        while (pos + 2 <= data.Length && segmentGuard++ < 32)
        {
            ct.ThrowIfCancellationRequested();
            int elemStart = pos;
            if (!TryReadMatroskaElement(data, ref pos, out uint id, out long size, out bool unknown)) break;
            if (id == 0x18538067)
            {
                int segmentEnd;
                if (unknown)
                {
                    segmentEnd = data.Length;
                }
                else if (size > data.Length - pos)
                {
                    if (fullFileLoaded) return null;
                    segmentEnd = data.Length;
                }
                else
                {
                    segmentEnd = pos + (int)size;
                }
                if (!ParseMatroskaSegment(data.Slice(pos, segmentEnd - pos), state, isWebm, fullFileLoaded, ct))
                    return null;
                foundSegment = true;
                break;
            }
            if (unknown) return null;
            if (size < 0 || size > data.Length - pos)
            {
                if (fullFileLoaded) return null;
                break;
            }
            pos += (int)size;
            if (pos <= elemStart) break;
        }
        if (!foundSegment) return null;
        if (!state.VideoTrackFound && !state.AudioTrackFound) return null;

        TimeSpan? duration = null;
        if (state.DurationUnits is { } units && units > 0 && double.IsFinite(units))
        {
            double seconds = units * state.TimecodeScale / 1_000_000_000d;
            if (seconds > 0 && double.IsFinite(seconds) && seconds <= TimeSpan.MaxValue.TotalSeconds)
                duration = TimeSpan.FromSeconds(seconds);
        }
        string container = isWebm ? "WebM" : "MKV";
        int bitrate = BitrateFromSize(length, duration);
        return new MediaMetadata(container, duration, state.Width, state.Height,
            state.VideoCodec, state.AudioCodec, bitrate, state.SampleRate, state.Channels,
            state.Title, state.Artist, state.Album, state.Year);
    }

    static bool ParseMatroskaEbmlHeader(ReadOnlySpan<byte> payload, MatroskaState state, CancellationToken ct)
    {
        int pos = 0;
        int count = 0;
        while (pos < payload.Length && count++ < 64)
        {
            ct.ThrowIfCancellationRequested();
            if (!TryReadMatroskaElement(payload, ref pos, out uint id, out long size, out bool unknown)) return false;
            if (unknown || size < 0 || size > payload.Length - pos) return false;
            ReadOnlySpan<byte> value = payload.Slice(pos, (int)size);
            if (id == 0x4282) state.DocType = CleanTag(Encoding.UTF8.GetString(value)) ?? "";
            pos += (int)size;
        }
        return state.DocType.Length > 0;
    }

    static bool ParseMatroskaSegment(ReadOnlySpan<byte> segment, MatroskaState state, bool isWebm, bool fullFileLoaded, CancellationToken ct)
    {
        int pos = 0;
        int count = 0;
        while (pos < segment.Length && count++ < 256)
        {
            ct.ThrowIfCancellationRequested();
            int elemStart = pos;
            if (!TryReadMatroskaElement(segment, ref pos, out uint id, out long size, out bool unknown))
            {
                if (fullFileLoaded) return false;
                break;
            }
            if (id == 0x1F43B675) break; // Cluster: metadata elements normally precede clusters.
            if (unknown) return false;
            if (size < 0 || size > segment.Length - pos)
            {
                if (fullFileLoaded) return false;
                break;
            }
            ReadOnlySpan<byte> payload = segment.Slice(pos, (int)size);
            bool ok = true;
            switch (id)
            {
                case 0x1549A966: // Info
                    ok = ParseMatroskaInfo(payload, state, ct);
                    break;
                case 0x1654AE6B: // Tracks
                    ok = ParseMatroskaTracks(payload, state, ct);
                    break;
                case 0x1254C367: // Tags
                    ParseMatroskaTagContainer(payload, state, 0, ct);
                    break;
            }
            if (!ok) return false;
            pos += (int)size;
            if (pos <= elemStart || id == 0x1C53BB6B) break; // Cues means metadata scan can stop.
        }
        return true;
    }

    static bool ParseMatroskaInfo(ReadOnlySpan<byte> info, MatroskaState state, CancellationToken ct)
    {
        int pos = 0;
        int count = 0;
        while (pos < info.Length && count++ < 128)
        {
            ct.ThrowIfCancellationRequested();
            if (!TryReadMatroskaElement(info, ref pos, out uint id, out long size, out bool unknown)) return false;
            if (unknown || size < 0 || size > info.Length - pos) return false;
            ReadOnlySpan<byte> value = info.Slice(pos, (int)size);
            switch (id)
            {
                case 0x2AD7B1: // TimecodeScale (ns per tick, default 1,000,000)
                    if (TryReadMatroskaUnsigned(value, out ulong scale) && scale > 0) state.TimecodeScale = scale;
                    break;
                case 0x4489: // Duration (float in TimecodeScale units)
                    if (TryReadMatroskaFloat(value, out double duration) && duration > 0 && double.IsFinite(duration))
                        state.DurationUnits = duration;
                    break;
                case 0x7BA9: // Title
                    state.Title ??= CleanTag(Encoding.UTF8.GetString(value));
                    break;
            }
            pos += (int)size;
        }
        return true;
    }

    static bool ParseMatroskaTracks(ReadOnlySpan<byte> tracks, MatroskaState state, CancellationToken ct)
    {
        int pos = 0;
        int count = 0;
        while (pos < tracks.Length && count++ < 128)
        {
            ct.ThrowIfCancellationRequested();
            if (!TryReadMatroskaElement(tracks, ref pos, out uint id, out long size, out bool unknown)) return false;
            if (unknown || size < 0 || size > tracks.Length - pos) return false;
            ReadOnlySpan<byte> payload = tracks.Slice(pos, (int)size);
            if (id == 0xAE && !ParseMatroskaTrackEntry(payload, state, ct)) return false;
            pos += (int)size;
        }
        return true;
    }

    static bool ParseMatroskaTrackEntry(ReadOnlySpan<byte> entry, MatroskaState state, CancellationToken ct)
    {
        int trackType = 0;
        string codecId = "";
        int pixelWidth = 0, pixelHeight = 0, displayWidth = 0, displayHeight = 0;
        double sampleRate = 0, outputSampleRate = 0;
        int channels = 0;
        bool audioSeen = false;
        int pos = 0;
        int count = 0;
        while (pos < entry.Length && count++ < 128)
        {
            ct.ThrowIfCancellationRequested();
            if (!TryReadMatroskaElement(entry, ref pos, out uint id, out long size, out bool unknown)) return false;
            if (unknown || size < 0 || size > entry.Length - pos) return false;
            ReadOnlySpan<byte> value = entry.Slice(pos, (int)size);
            switch (id)
            {
                case 0x83: // TrackType
                    if (TryReadMatroskaUnsigned(value, out ulong type) && type <= int.MaxValue) trackType = (int)type;
                    break;
                case 0x86: // CodecID
                    codecId = CleanTag(Encoding.UTF8.GetString(value)) ?? "";
                    break;
                case 0xE0: // Video
                    ParseMatroskaVideo(value, ref pixelWidth, ref pixelHeight, ref displayWidth, ref displayHeight, ct);
                    break;
                case 0xE1: // Audio
                    audioSeen = true;
                    ParseMatroskaAudio(value, ref sampleRate, ref outputSampleRate, ref channels, ct);
                    break;
            }
            pos += (int)size;
        }

        bool isVideo = trackType == 1 || (trackType == 0 && codecId.StartsWith("V_", StringComparison.OrdinalIgnoreCase));
        bool isAudio = trackType == 2 || (trackType == 0 && codecId.StartsWith("A_", StringComparison.OrdinalIgnoreCase));
        if (isVideo && !state.VideoTrackFound)
        {
            state.VideoTrackFound = true;
            state.VideoCodec = MapMatroskaVideoCodec(codecId);
            state.Width = pixelWidth > 0 ? pixelWidth : displayWidth;
            state.Height = pixelHeight > 0 ? pixelHeight : displayHeight;
        }
        else if (isAudio && !state.AudioTrackFound)
        {
            state.AudioTrackFound = true;
            state.AudioCodec = MapMatroskaAudioCodec(codecId);
            double rate = sampleRate > 0 ? sampleRate : outputSampleRate;
            if (rate > 0 && double.IsFinite(rate) && rate <= int.MaxValue) state.SampleRate = (int)Math.Round(rate);
            state.Channels = channels > 0 ? channels : (audioSeen ? 1 : 0);
        }
        return true;
    }

    static void ParseMatroskaVideo(ReadOnlySpan<byte> data, ref int pixelWidth, ref int pixelHeight,
        ref int displayWidth, ref int displayHeight, CancellationToken ct)
    {
        int pos = 0;
        int count = 0;
        while (pos < data.Length && count++ < 32)
        {
            ct.ThrowIfCancellationRequested();
            if (!TryReadMatroskaElement(data, ref pos, out uint id, out long size, out bool unknown)) return;
            if (unknown || size < 0 || size > data.Length - pos) return;
            ReadOnlySpan<byte> value = data.Slice(pos, (int)size);
            if (TryReadMatroskaUnsigned(value, out ulong number) && number <= int.MaxValue)
            {
                switch (id)
                {
                    case 0xB0: pixelWidth = (int)number; break;
                    case 0xBA: pixelHeight = (int)number; break;
                    case 0x54B0: displayWidth = (int)number; break;
                    case 0x54BA: displayHeight = (int)number; break;
                }
            }
            pos += (int)size;
        }
    }

    static void ParseMatroskaAudio(ReadOnlySpan<byte> data, ref double sampleRate, ref double outputSampleRate,
        ref int channels, CancellationToken ct)
    {
        int pos = 0;
        int count = 0;
        while (pos < data.Length && count++ < 32)
        {
            ct.ThrowIfCancellationRequested();
            if (!TryReadMatroskaElement(data, ref pos, out uint id, out long size, out bool unknown)) return;
            if (unknown || size < 0 || size > data.Length - pos) return;
            ReadOnlySpan<byte> value = data.Slice(pos, (int)size);
            switch (id)
            {
                case 0xB5:
                    if (TryReadMatroskaFloat(value, out double rate) && rate > 0 && double.IsFinite(rate)) sampleRate = rate;
                    break;
                case 0x78B5:
                    if (TryReadMatroskaFloat(value, out double outputRate) && outputRate > 0 && double.IsFinite(outputRate)) outputSampleRate = outputRate;
                    break;
                case 0x9F:
                    if (TryReadMatroskaUnsigned(value, out ulong channelCount) && channelCount is > 0 and <= 255) channels = (int)channelCount;
                    break;
            }
            pos += (int)size;
        }
    }

    static void ParseMatroskaTagContainer(ReadOnlySpan<byte> data, MatroskaState state, int depth, CancellationToken ct)
    {
        if (depth > 6) return;
        int pos = 0;
        int count = 0;
        while (pos < data.Length && count++ < 256)
        {
            ct.ThrowIfCancellationRequested();
            if (!TryReadMatroskaElement(data, ref pos, out uint id, out long size, out bool unknown)) return;
            if (unknown || size < 0 || size > data.Length - pos) return;
            ReadOnlySpan<byte> value = data.Slice(pos, (int)size);
            if (id == 0x7373 || id == 0x63C0) // Tag / Targets
            {
                if (id == 0x7373) ParseMatroskaTagContainer(value, state, depth + 1, ct);
            }
            else if (id == 0x67C8) // SimpleTag
            {
                ParseMatroskaSimpleTag(value, state, depth + 1, ct);
            }
            pos += (int)size;
        }
    }

    static void ParseMatroskaSimpleTag(ReadOnlySpan<byte> data, MatroskaState state, int depth, CancellationToken ct)
    {
        if (depth > 8) return;
        string? name = null;
        string? value = null;
        int pos = 0;
        int count = 0;
        while (pos < data.Length && count++ < 64)
        {
            ct.ThrowIfCancellationRequested();
            if (!TryReadMatroskaElement(data, ref pos, out uint id, out long size, out bool unknown)) return;
            if (unknown || size < 0 || size > data.Length - pos) return;
            ReadOnlySpan<byte> payload = data.Slice(pos, (int)size);
            if (id == 0x45A3) name = Encoding.UTF8.GetString(payload).Trim();
            else if (id == 0x4487) value = Encoding.UTF8.GetString(payload);
            else if (id == 0x67C8) ParseMatroskaSimpleTag(payload, state, depth + 1, ct);
            pos += (int)size;
        }
        if (name is null || value is null) return;
        string cleaned = CleanTag(value) ?? "";
        if (cleaned.Length == 0) return;
        switch (name.ToUpperInvariant())
        {
            case "TITLE": state.Title ??= cleaned; break;
            case "ARTIST" or "ARTISTS": state.Artist ??= cleaned; break;
            case "ALBUM": state.Album ??= cleaned; break;
            case "DATE" or "YEAR" or "RELEASE_DATE" or "ORIGINALDATE" or "ORIGINAL_YEAR":
                state.Year ??= ParseYear(cleaned);
                break;
        }
    }

    static string MapMatroskaVideoCodec(string codecId)
    {
        string id = codecId.Trim();
        return id.ToUpperInvariant() switch
        {
            "V_VP9" => "VP9",
            "V_VP8" => "VP8",
            "V_AV1" => "AV1",
            "V_MPEG4/ISO/AVC" => "H.264",
            "V_MPEGH/ISO/HEVC" => "H.265",
            "V_MPEG2" => "MPEG-2",
            "V_MPEG1" => "MPEG-1",
            "V_MPEG4/ISO/ASP" or "V_MPEG4/ISO/SP" or "V_MPEG4/ISO/AP" => "MPEG-4",
            "V_THEORA" => "Theora",
            "V_PRORES" => "ProRes",
            "V_MJPEG" => "Motion JPEG",
            "V_FFV1" => "FFV1",
            "V_MS/VFW/FOURCC" => "VFW",
            _ => id.StartsWith("V_", StringComparison.OrdinalIgnoreCase) ? id[2..] : id,
        };
    }

    static string MapMatroskaAudioCodec(string codecId)
    {
        string id = codecId.Trim();
        string upper = id.ToUpperInvariant();
        if (upper.StartsWith("A_AAC", StringComparison.Ordinal)) return "AAC";
        if (upper.StartsWith("A_PCM/", StringComparison.Ordinal)) return "PCM";
        return upper switch
        {
            "A_OPUS" => "Opus",
            "A_VORBIS" => "Vorbis",
            "A_MPEG/L3" => "MP3",
            "A_MPEG/L2" => "MP2",
            "A_MPEG/L1" => "MP1",
            "A_FLAC" => "FLAC",
            "A_AC3" => "AC-3",
            "A_EAC3" => "E-AC-3",
            "A_DTS" => "DTS",
            "A_TRUEHD" => "TrueHD",
            "A_MLP" => "MLP",
            "A_ALAC" => "ALAC",
            "A_WAVPACK4" => "WavPack",
            _ => id.StartsWith("A_", StringComparison.OrdinalIgnoreCase) ? id[2..] : id,
        };
    }

    static bool TryReadMatroskaElement(ReadOnlySpan<byte> data, ref int pos, out uint id, out long size, out bool unknown)
    {
        id = 0;
        size = 0;
        unknown = false;
        if (pos < 0 || pos >= data.Length) return false;

        int idStart = pos;
        byte first = data[pos];
        int idLength = BitOperations.LeadingZeroCount((uint)first) - 24 + 1;
        if (first == 0 || idLength is < 1 or > 4 || idStart + idLength > data.Length) return false;
        for (int i = 0; i < idLength; i++) id = (id << 8) | data[idStart + i];
        pos += idLength;

        if (pos >= data.Length) return false;
        int sizeStart = pos;
        byte sizeFirst = data[pos];
        int sizeLength = BitOperations.LeadingZeroCount((uint)sizeFirst) - 24 + 1;
        if (sizeFirst == 0 || sizeLength is < 1 or > 8 || sizeStart + sizeLength > data.Length) return false;
        int dataBits = 8 - sizeLength;
        int mask = dataBits == 0 ? 0 : (1 << dataBits) - 1;
        ulong value = (ulong)(sizeFirst & mask);
        bool allOnes = (sizeFirst & mask) == mask;
        for (int i = 1; i < sizeLength; i++)
        {
            byte b = data[sizeStart + i];
            if (b != 0xFF) allOnes = false;
            value = (value << 8) | b;
        }
        if (value > long.MaxValue) return false;
        pos += sizeLength;
        size = (long)value;
        unknown = allOnes;
        return true;
    }

    static bool TryReadMatroskaUnsigned(ReadOnlySpan<byte> data, out ulong value)
    {
        value = 0;
        if (data.Length is < 1 or > 8) return false;
        for (int i = 0; i < data.Length; i++) value = (value << 8) | data[i];
        return true;
    }

    static bool TryReadMatroskaFloat(ReadOnlySpan<byte> data, out double value)
    {
        value = 0;
        if (data.Length == 4)
        {
            value = BinaryPrimitives.ReadSingleBigEndian(data);
            return true;
        }
        if (data.Length == 8)
        {
            value = BinaryPrimitives.ReadDoubleBigEndian(data);
            return true;
        }
        return false;
    }
}

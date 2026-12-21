using System.Buffers.Binary;
using System.Text;
using Awaf.App;
using Awaf.Core;
using AwAUI.Platform;

namespace Awaf.Tests;

public sealed class MediaMetadataTests
{
    [Fact]
    public void Wav_ParsesFormatDataDurationAndInfoTags()
    {
        byte[] data = BuildWav();
        var meta = MediaMetadata.TryRead(data);

        Assert.NotNull(meta);
        Assert.Equal("WAV", meta!.Container);
        Assert.Equal(TimeSpan.FromSeconds(1), meta.Duration);
        Assert.Equal(0, meta.Width);
        Assert.Equal(0, meta.Height);
        Assert.Equal("", meta.VideoCodec);
        Assert.Equal("PCM", meta.AudioCodec);
        Assert.Equal(1411, meta.BitrateKbps);
        Assert.Equal(44100, meta.SampleRate);
        Assert.Equal(2, meta.Channels);
        Assert.Equal("Test Tone", meta.Title);
        Assert.Equal("Awaf QA", meta.Artist);
        Assert.Equal("Unit Suite", meta.Album);
        Assert.Equal(2024, meta.Year);
        Assert.True(meta.HasAudio);
        Assert.False(meta.HasVideo);
        Assert.Equal("0:01", meta.DurationText);
        Assert.Equal("44.1 kHz", meta.SampleRateText);
        Assert.Equal("立体声", meta.ChannelsText);
    }

    [Fact]
    public void Mp3_ParsesId3v2AndXingFrameCount()
    {
        byte[] data = BuildMp3WithXing();
        var meta = MediaMetadata.TryRead(data);

        Assert.NotNull(meta);
        Assert.Equal("MP3", meta!.Container);
        Assert.Equal("MP3", meta.AudioCodec);
        Assert.Equal("", meta.VideoCodec);
        Assert.Equal(128, meta.BitrateKbps);
        Assert.Equal(44100, meta.SampleRate);
        Assert.Equal(2, meta.Channels);
        Assert.NotNull(meta.Duration);
        Assert.InRange(meta.Duration!.Value.TotalSeconds, 2.60, 2.62);
        Assert.Equal("Test Track", meta.Title);
        Assert.Equal("Awaf Band", meta.Artist);
        Assert.Equal("Media Suite", meta.Album);
        Assert.Equal(2023, meta.Year);
    }

    [Fact]
    public void Mp3_CbrEstimateWithoutXing()
    {
        byte[] data = BuildMp3Cbr(frameCount: 10);
        var meta = MediaMetadata.TryRead(data);

        Assert.NotNull(meta);
        Assert.Equal("MP3", meta!.Container);
        Assert.Equal(128, meta.BitrateKbps);
        Assert.Equal(44100, meta.SampleRate);
        Assert.Equal(2, meta.Channels);
        Assert.NotNull(meta.Duration);
        Assert.InRange(meta.Duration!.Value.TotalSeconds, 0.25, 0.27);
    }

    [Fact]
    public void Flac_ParsesStreamInfoAndVorbisComment()
    {
        byte[] data = BuildFlac();
        var meta = MediaMetadata.TryRead(data);

        Assert.NotNull(meta);
        Assert.Equal("FLAC", meta!.Container);
        Assert.Equal("FLAC", meta.AudioCodec);
        Assert.Equal("", meta.VideoCodec);
        Assert.Equal(48000, meta.SampleRate);
        Assert.Equal(2, meta.Channels);
        Assert.Equal(TimeSpan.FromSeconds(2), meta.Duration);
        Assert.True(meta.BitrateKbps > 0);
        Assert.Equal("Signal Flow", meta.Title);
        Assert.Equal("Generator", meta.Artist);
        Assert.Equal("Test Pressing", meta.Album);
        Assert.Equal(2022, meta.Year);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Mp4_ParsesMovieTracksCodecsAndIlstTags(bool moovFirst)
    {
        byte[] data = BuildMp4(moovFirst);
        var meta = MediaMetadata.TryRead(data);

        Assert.NotNull(meta);
        Assert.Equal("MP4", meta!.Container);
        Assert.Equal(TimeSpan.FromSeconds(12.5), meta.Duration);
        Assert.Equal(1920, meta.Width);
        Assert.Equal(1080, meta.Height);
        Assert.Equal("H.264", meta.VideoCodec);
        Assert.Equal("AAC", meta.AudioCodec);
        Assert.Equal(48000, meta.SampleRate);
        Assert.Equal(2, meta.Channels);
        Assert.True(meta.BitrateKbps > 0);
        Assert.Equal("Flow Demo", meta.Title);
        Assert.Equal("Awaf Studio", meta.Artist);
        Assert.Equal("v0.4 Sessions", meta.Album);
        Assert.Equal(2021, meta.Year);
        Assert.True(meta.HasVideo);
        Assert.True(meta.HasAudio);
        Assert.Equal("1920 × 1080", meta.ResolutionText);
        Assert.Equal("48 kHz", meta.SampleRateText);
    }

    [Fact]
    public void TryRead_MalformedTruncatedOrUnknown_ReturnsNullWithoutThrowing()
    {
        Assert.Null(MediaMetadata.TryRead(ReadOnlySpan<byte>.Empty));
        Assert.Null(MediaMetadata.TryRead(Encoding.ASCII.GetBytes("not media")));
        Assert.Null(MediaMetadata.TryRead(new byte[] { 0, 1, 2, 3, 4, 5, 6, 7 }));

        byte[] wav = BuildWav();
        Assert.Null(MediaMetadata.TryRead(wav.AsSpan(0, wav.Length - 20000)));
        Assert.Null(MediaMetadata.TryRead(wav.AsSpan(0, 20)));

        byte[] mp3 = BuildMp3WithXing();
        Assert.Null(MediaMetadata.TryRead(mp3.AsSpan(0, 12)));
        Assert.Null(MediaMetadata.TryRead(mp3.AsSpan(0, mp3.Length - 200)));

        byte[] flac = BuildFlac();
        Assert.Null(MediaMetadata.TryRead(flac.AsSpan(0, 20)));

        byte[] mp4 = BuildMp4();
        Assert.Null(MediaMetadata.TryRead(mp4.AsSpan(0, mp4.Length - 16)));
        Assert.Null(MediaMetadata.TryRead(mp4.AsSpan(0, 16)));

        Assert.Null(MediaMetadata.TryRead(Path.Combine(Path.GetTempPath(), "awaf-missing-" + Guid.NewGuid().ToString("N") + ".wav")));
    }

    [Fact]
    public void TryRead_RespectsCancellation()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        byte[] wav = BuildWav();
        Assert.Throws<OperationCanceledException>(() => MediaMetadata.TryRead(wav, cts.Token));
        Assert.Throws<OperationCanceledException>(() => MediaMetadata.TryRead("whatever.wav", 0, cts.Token));
    }

    [Fact]
    public void PreviewService_LoadsMediaMetadata_ForAudioAndVideoFiles()
    {
        using var ws = new TempWorkspace("media-preview");
        string wav = ws.WriteBytes("tone.wav", BuildWav());
        string mp4 = ws.WriteBytes("clip.mp4", BuildMp4());
        string mp3 = ws.WriteBytes("track.mp3", BuildMp3WithXing());
        string flac = ws.WriteBytes("signal.flac", BuildFlac());

        var wavPreview = PreviewService.Load(wav);
        Assert.Equal(PreviewKind.Media, wavPreview.Kind);
        Assert.Equal(FileKind.Audio, wavPreview.FileKind);
        Assert.NotNull(wavPreview.Media);
        Assert.Equal("WAV", wavPreview.Media!.Container);
        Assert.Equal("PCM", wavPreview.Media.AudioCodec);
        Assert.Equal(44100, wavPreview.Media.SampleRate);
        Assert.Null(wavPreview.ImageBytes);
        Assert.Null(wavPreview.Text);

        var mp4Preview = PreviewService.Load(mp4);
        Assert.Equal(PreviewKind.Media, mp4Preview.Kind);
        Assert.Equal(FileKind.Video, mp4Preview.FileKind);
        Assert.NotNull(mp4Preview.Media);
        Assert.Equal("MP4", mp4Preview.Media!.Container);
        Assert.Equal("H.264", mp4Preview.Media.VideoCodec);
        Assert.Equal("AAC", mp4Preview.Media.AudioCodec);
        Assert.Equal(1920, mp4Preview.Media.Width);
        Assert.Equal(1080, mp4Preview.Media.Height);
        Assert.Null(mp4Preview.ImageBytes);

        var mp3Preview = PreviewService.Load(mp3);
        Assert.Equal(PreviewKind.Media, mp3Preview.Kind);
        Assert.Equal(FileKind.Audio, mp3Preview.FileKind);
        Assert.Equal("MP3", mp3Preview.Media!.Container);
        Assert.Equal("Test Track", mp3Preview.Media.Title);

        var flacPreview = PreviewService.Load(flac);
        Assert.Equal(PreviewKind.Media, flacPreview.Kind);
        Assert.Equal("FLAC", flacPreview.Media!.Container);

        var byPath = MediaMetadata.TryRead(mp4, new FileInfo(mp4).Length);
        Assert.NotNull(byPath);
        Assert.Equal("MP4", byPath!.Container);

        string broken = ws.Write("broken.mkv", "not a container");
        var unsupported = PreviewService.Load(broken);
        Assert.Equal(PreviewKind.Unsupported, unsupported.Kind);
        Assert.NotEmpty(unsupported.Message);
        Assert.Null(unsupported.Media);

        string empty = ws.WriteBytes("empty.wav", []);
        var emptyPreview = PreviewService.Load(empty);
        Assert.Equal(PreviewKind.Unsupported, emptyPreview.Kind);
        Assert.NotEmpty(emptyPreview.Message);

        string txt = ws.Write("note.txt", "hello world");
        Assert.Equal(PreviewKind.Text, PreviewService.Load(txt).Kind);
    }

    [Fact]
    public void MediaPreview_RendersCardInPaneAndQuickLook_WithZeroDiagnostics()
    {
        using var ws = new TempWorkspace("ui-media-preview");
        string data = ws.Dir("media");
        string wavPath = ws.WriteBytes("media/tone.wav", BuildWav());
        string mp4Path = ws.WriteBytes("media/clip.mp4", BuildMp4());

        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        using var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(data));
        app.Pump(3);

        Assert.True(store.SelectPath(wavPath));
        Assert.True(app.WaitUntil(() => !store.Preview.Peek().Loading && store.Preview.Peek().Data is { Kind: PreviewKind.Media }),
            "wav preview never resolved");
        app.Pump(3);

        var wavPreview = store.Preview.Peek().Data!;
        Assert.Equal("tone.wav", wavPreview.Name);
        Assert.NotNull(wavPreview.Media);
        Assert.Equal("PCM", wavPreview.Media!.AudioCodec);
        Assert.Null(app.FindById("preview-loading"));
        Assert.NotNull(app.FindById("preview-open"));

        var wavCard = app.Descendants().FirstOrDefault(e => e.HasClass("preview-media-card"));
        Assert.NotNull(wavCard);
        Assert.Contains("WAV", wavCard!.TextContent);
        Assert.Contains("0:01", wavCard.TextContent);
        Assert.Contains("PCM", wavCard.TextContent);
        Assert.Contains("Test Tone", wavCard.TextContent);

        Assert.True(store.SelectPath(mp4Path));
        Assert.True(app.WaitUntil(() => !store.Preview.Peek().Loading && store.Preview.Peek().Data is { Kind: PreviewKind.Media, Name: "clip.mp4" }),
            "mp4 preview never resolved");
        app.Pump(3);

        var mp4Card = app.Descendants().FirstOrDefault(e => e.HasClass("preview-media-card"));
        Assert.NotNull(mp4Card);
        Assert.Equal("clip.mp4", store.Preview.Peek().Data!.Name);
        Assert.Contains("1920 × 1080", mp4Card!.TextContent);
        Assert.Contains("H.264", mp4Card.TextContent);
        Assert.Contains("AAC", mp4Card.TextContent);
        Assert.Contains("0:12", mp4Card.TextContent);
        Assert.Contains("Flow Demo", mp4Card.TextContent);

        app.PressKey(PhysicalKey.Space);
        Assert.True(store.QuickLookOpen.Peek());
        Assert.True(app.WaitUntil(() => !store.QuickLook.Peek().Loading && store.QuickLook.Peek().Data is { Kind: PreviewKind.Media }),
            "quick look media preview never resolved");
        app.Pump(3);

        var largeCard = app.Descendants().FirstOrDefault(e => e.HasClass("preview-media-card") && e.HasClass("is-large"));
        Assert.NotNull(largeCard);
        Assert.Contains("1920 × 1080", largeCard!.TextContent);
        Assert.Contains("H.264", largeCard.TextContent);
        Assert.Contains("Flow Demo", largeCard.TextContent);
        Assert.Contains("2021", largeCard.TextContent);

        store.SetLight(true);
        app.Pump(4);
        Assert.NotNull(app.Descendants().FirstOrDefault(e => e.HasClass("preview-media-card") && e.HasClass("is-large")));
        store.SetLight(false);
        store.SetAccent("violet");
        app.Pump(4);

        app.PressKey(PhysicalKey.Escape);
        app.Pump(2);
        Assert.False(store.QuickLookOpen.Peek());
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    // ---- Synthetic container builders --------------------------------------------------------------

    static byte[] BuildWav(int sampleRate = 44100, int channels = 2, int bits = 16, double seconds = 1.0)
    {
        int blockAlign = channels * bits / 8;
        int byteRate = sampleRate * blockAlign;
        int dataSize = (int)Math.Round(byteRate * seconds);

        var list = new List<byte>();
        WriteAscii(list, "INFO");
        AddInfo(list, "INAM", "Test Tone");
        AddInfo(list, "IART", "Awaf QA");
        AddInfo(list, "IPRD", "Unit Suite");
        AddInfo(list, "ICRD", "2024-05-01");
        byte[] info = list.ToArray();

        var body = new List<byte>();
        WriteAscii(body, "fmt ");
        WriteU32LE(body, 16);
        WriteU16LE(body, 1);
        WriteU16LE(body, channels);
        WriteU32LE(body, (uint)sampleRate);
        WriteU32LE(body, (uint)byteRate);
        WriteU16LE(body, blockAlign);
        WriteU16LE(body, bits);

        WriteAscii(body, "data");
        WriteU32LE(body, (uint)dataSize);
        body.AddRange(new byte[dataSize]);

        WriteAscii(body, "LIST");
        WriteU32LE(body, (uint)info.Length);
        body.AddRange(info);
        if ((info.Length & 1) != 0) body.Add(0);

        var file = new List<byte>();
        WriteAscii(file, "RIFF");
        WriteU32LE(file, (uint)(4 + body.Count));
        WriteAscii(file, "WAVE");
        file.AddRange(body);
        return file.ToArray();
    }

    static void AddInfo(List<byte> list, string id, string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        WriteAscii(list, id);
        WriteU32LE(list, (uint)bytes.Length);
        list.AddRange(bytes);
        if ((bytes.Length & 1) != 0) list.Add(0);
    }

    static byte[] BuildId3v23(params (string Id, string Value)[] frames)
    {
        var body = new List<byte>();
        foreach (var (id, value) in frames)
        {
            byte[] text = Encoding.UTF8.GetBytes(value);
            WriteAscii(body, id);
            WriteU32BE(body, (uint)(text.Length + 1));
            body.Add(0);
            body.Add(0);
            body.Add(3);
            body.AddRange(text);
        }

        int size = body.Count;
        var file = new List<byte>();
        WriteAscii(file, "ID3");
        file.Add(3);
        file.Add(0);
        file.Add(0);
        file.Add((byte)((size >> 21) & 0x7F));
        file.Add((byte)((size >> 14) & 0x7F));
        file.Add((byte)((size >> 7) & 0x7F));
        file.Add((byte)(size & 0x7F));
        file.AddRange(body);
        return file.ToArray();
    }

    static byte[] BuildMp3WithXing(int frameCount = 100)
    {
        var file = new List<byte>(BuildId3v23(
            ("TIT2", "Test Track"),
            ("TPE1", "Awaf Band"),
            ("TALB", "Media Suite"),
            ("TDRC", "2023-04-05")));

        byte[] frame = new byte[417];
        frame[0] = 0xFF;
        frame[1] = 0xFB;
        frame[2] = 0x90;
        frame[3] = 0x00;
        int xing = 4 + 32;
        frame[xing] = (byte)'X';
        frame[xing + 1] = (byte)'i';
        frame[xing + 2] = (byte)'n';
        frame[xing + 3] = (byte)'g';
        frame[xing + 7] = 1;
        BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(xing + 8, 4), (uint)frameCount);
        file.AddRange(frame);
        return file.ToArray();
    }

    static byte[] BuildMp3Cbr(int frameCount = 10)
    {
        var file = new List<byte>(BuildId3v23());
        for (int i = 0; i < frameCount; i++)
        {
            byte[] frame = new byte[417];
            if (i == 0)
            {
                frame[0] = 0xFF;
                frame[1] = 0xFB;
                frame[2] = 0x90;
                frame[3] = 0x00;
            }
            file.AddRange(frame);
        }
        return file.ToArray();
    }

    static byte[] BuildFlac()
    {
        var file = new List<byte>();
        WriteAscii(file, "fLaC");

        file.Add(0x00);
        file.Add(0);
        file.Add(0);
        file.Add(34);
        byte[] streamInfo = new byte[34];
        BinaryPrimitives.WriteUInt16BigEndian(streamInfo.AsSpan(0, 2), 4096);
        BinaryPrimitives.WriteUInt16BigEndian(streamInfo.AsSpan(2, 2), 4096);
        ulong packed = ((ulong)48000 << 44) | ((ulong)(2 - 1) << 41) | ((ulong)(16 - 1) << 36) | 96000UL;
        BinaryPrimitives.WriteUInt64BigEndian(streamInfo.AsSpan(10, 8), packed);
        file.AddRange(streamInfo);

        var comments = new List<byte>();
        WriteU32LE(comments, 4);
        comments.AddRange(Encoding.ASCII.GetBytes("awaf"));
        string[] values =
        [
            "TITLE=Signal Flow",
            "ARTIST=Generator",
            "ALBUM=Test Pressing",
            "DATE=2022-07-04",
        ];
        WriteU32LE(comments, (uint)values.Length);
        foreach (string value in values)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value);
            WriteU32LE(comments, (uint)bytes.Length);
            comments.AddRange(bytes);
        }
        file.Add(0x84);
        file.Add((byte)((comments.Count >> 16) & 0xFF));
        file.Add((byte)((comments.Count >> 8) & 0xFF));
        file.Add((byte)(comments.Count & 0xFF));
        file.AddRange(comments);
        return file.ToArray();
    }

    static byte[] BuildMp4(bool moovFirst = false)
    {
        byte[] ftypPayload = Concat(
            Encoding.ASCII.GetBytes("isom"),
            new byte[] { 0, 0, 2, 0 },
            Encoding.ASCII.GetBytes("isommp42"));
        byte[] ftyp = Box("ftyp", ftypPayload);
        byte[] mvhd = Mvhd(1000, 12500);
        byte[] videoTrak = Box("trak", Concat(
            Tkhd(1, 12500, 1920, 1080),
            Box("mdia", Concat(
                Mdhd(90000, 1125000),
                Hdlr("vide"),
                Minf(Stsd(Avc1Entry()))))));
        byte[] audioTrak = Box("trak", Concat(
            Tkhd(2, 12500, 0, 0),
            Box("mdia", Concat(
                Mdhd(44100, 551250),
                Hdlr("soun"),
                Minf(Stsd(Mp4aEntry()))))));
        byte[] moov = Box("moov", Concat(mvhd, videoTrak, audioTrak, Udta()));
        byte[] mdat = Box("mdat", new byte[256]);
        return moovFirst ? Concat(ftyp, moov, mdat) : Concat(ftyp, mdat, moov);
    }

    static byte[] Mvhd(uint timescale, uint duration)
    {
        byte[] payload = new byte[100];
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(12, 4), timescale);
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(16, 4), duration);
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(20, 4), 0x00010000);
        return Box("mvhd", payload);
    }

    static byte[] Tkhd(uint trackId, uint duration, int width, int height)
    {
        byte[] payload = new byte[84];
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(12, 4), trackId);
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(20, 4), duration);
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(76, 4), (uint)(width << 16));
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(80, 4), (uint)(height << 16));
        return Box("tkhd", payload);
    }

    static byte[] Mdhd(uint timescale, uint duration)
    {
        byte[] payload = new byte[24];
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(12, 4), timescale);
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(16, 4), duration);
        return Box("mdhd", payload);
    }

    static byte[] Hdlr(string handler)
    {
        byte[] payload = new byte[25];
        Encoding.ASCII.GetBytes(handler).CopyTo(payload, 8);
        return Box("hdlr", payload);
    }

    static byte[] Minf(byte[] stsd) => Box("minf", Box("stbl", stsd));

    static byte[] Stsd(params byte[][] entries)
    {
        byte[] payload = new byte[8 + entries.Sum(e => e.Length)];
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(4, 4), (uint)entries.Length);
        int pos = 8;
        foreach (byte[] entry in entries)
        {
            entry.CopyTo(payload, pos);
            pos += entry.Length;
        }
        return Box("stsd", payload);
    }

    static byte[] Avc1Entry()
    {
        byte[] payload = new byte[78];
        BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(6, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(24, 2), 1920);
        BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(26, 2), 1080);
        BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(40, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(74, 2), 24);
        BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(76, 2), 0xFFFF);
        return Box("avc1", payload);
    }

    static byte[] Mp4aEntry()
    {
        byte[] payload = new byte[28];
        BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(6, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(16, 2), 2);
        BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(18, 2), 16);
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(24, 4), 48000u << 16);
        return Box("mp4a", payload);
    }

    static byte[] IlstTag(string type, string value)
    {
        byte[] valueBytes = Encoding.UTF8.GetBytes(value);
        byte[] dataPayload = new byte[8 + valueBytes.Length];
        BinaryPrimitives.WriteUInt32BigEndian(dataPayload.AsSpan(0, 4), 1);
        valueBytes.CopyTo(dataPayload, 8);
        return Box(type, Box("data", dataPayload));
    }

    static byte[] Udta()
    {
        byte[] ilst = Box("ilst", Concat(
            IlstTag("\u00A9nam", "Flow Demo"),
            IlstTag("\u00A9ART", "Awaf Studio"),
            IlstTag("\u00A9alb", "v0.4 Sessions"),
            IlstTag("\u00A9day", "2021-03-01")));
        byte[] meta = Box("meta", Concat(new byte[4], Hdlr("mdir"), ilst));
        return Box("udta", meta);
    }

    static byte[] Box(string type, byte[] payload)
    {
        byte[] result = new byte[8 + payload.Length];
        BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(0, 4), (uint)result.Length);
        byte[] typeBytes = Encoding.Latin1.GetBytes(type);
        Assert.Equal(4, typeBytes.Length);
        typeBytes.CopyTo(result, 4);
        payload.CopyTo(result, 8);
        return result;
    }

    static byte[] Concat(params byte[][] parts)
    {
        byte[] result = new byte[parts.Sum(p => p.Length)];
        int pos = 0;
        foreach (byte[] part in parts)
        {
            part.CopyTo(result, pos);
            pos += part.Length;
        }
        return result;
    }

    static void WriteU16LE(List<byte> list, int value)
    {
        list.Add((byte)(value & 0xFF));
        list.Add((byte)((value >> 8) & 0xFF));
    }

    static void WriteU32LE(List<byte> list, uint value)
    {
        list.Add((byte)(value & 0xFF));
        list.Add((byte)((value >> 8) & 0xFF));
        list.Add((byte)((value >> 16) & 0xFF));
        list.Add((byte)((value >> 24) & 0xFF));
    }

    static void WriteU32BE(List<byte> list, uint value)
    {
        list.Add((byte)((value >> 24) & 0xFF));
        list.Add((byte)((value >> 16) & 0xFF));
        list.Add((byte)((value >> 8) & 0xFF));
        list.Add((byte)(value & 0xFF));
    }

    static void WriteAscii(List<byte> list, string text) => list.AddRange(Encoding.ASCII.GetBytes(text));
}

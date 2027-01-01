using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Awaf.Core;

public enum DocumentFormat
{
    Unknown,
    Pdf,
    Docx,
    Xlsx,
    Pptx,
}

public sealed record DocumentSheetPreview(string Name, IReadOnlyList<IReadOnlyList<string>> Rows);

/// <summary>Bounded metadata / text summary extracted from a PDF, DOCX, XLSX or PPTX document.</summary>
public sealed record DocumentSummary
{
    public bool Succeeded { get; init; }
    public DocumentFormat Format { get; init; }
    public string FormatLabel { get; init; } = "";
    public string? PdfVersion { get; init; }
    public int PageCount { get; init; }
    public int WordCount { get; init; }
    public int SlideCount { get; init; }
    public bool Encrypted { get; init; }
    public bool Truncated { get; init; }
    public string? Title { get; init; }
    public string? Author { get; init; }
    public string? Subject { get; init; }
    public string? Keywords { get; init; }
    public string? Creator { get; init; }
    public string? Producer { get; init; }
    public string? Application { get; init; }
    public string? Created { get; init; }
    public string? Modified { get; init; }
    public IReadOnlyList<string> Paragraphs { get; init; } = [];
    public IReadOnlyList<string> SheetNames { get; init; } = [];
    public IReadOnlyList<DocumentSheetPreview> Sheets { get; init; } = [];
    public IReadOnlyList<string> SlideTitles { get; init; } = [];
    public string Text { get; init; } = "";
    public string Message { get; init; } = "";
}

/// <summary>
/// Dependency-free, NativeAOT-friendly document metadata readers.
/// - PDF: bounded header/trailer/info scan (whole file up to 8 MB, otherwise 4 MB head + 4 MB tail),
///   literal/hex strings with escaped parentheses and UTF-16BE/LE BOM decoding, page count by
///   /Type /Page scan and /Encrypt flag detection. File size cap 128 MB.
/// - OOXML (DOCX/XLSX/PPTX): ZipArchive with strict caps (2000 entries, 8 MB per entry,
///   16 MB total uncompressed read), DTD-prohibited XML parsing, bounded paragraphs/rows/slides.
/// </summary>
public static class DocumentMetadata
{
    public const long MaxDocumentFileBytes = 128L * 1024 * 1024;
    public const int MaxPdfScanBytes = 8 * 1024 * 1024;
    public const int MaxOoxmlEntries = 2000;
    public const long MaxOoxmlEntryBytes = 8L * 1024 * 1024;
    public const long MaxOoxmlTotalBytes = 16L * 1024 * 1024;
    public const int MaxParagraphs = 80;
    public const int MaxParagraphChars = 8000;
    public const int MaxSheetNames = 32;
    public const int MaxSheetRows = 8;
    public const int MaxSheetColumns = 8;
    public const int MaxSlideTitles = 12;
    const int MaxSharedStrings = 20000;

    public static bool IsSupportedDocument(string? pathOrName)
    {
        if (string.IsNullOrWhiteSpace(pathOrName)) return false;
        string ext = Path.GetExtension(pathOrName.Trim()).ToLowerInvariant();
        return ext is ".pdf" or ".docx" or ".xlsx" or ".pptx";
    }

    /// <summary>
    /// Reads a bounded summary for a supported document. Returns null for unsupported extensions;
    /// malformed / encrypted / oversized documents return Succeeded=false with a friendly Message.
    /// </summary>
    public static DocumentSummary? TryRead(string path, CancellationToken ct = default)
    {
        string full;
        try { full = PathUtil.NormalizeOrThrow(path); }
        catch (Exception ex) { return Failure(DocumentFormat.Unknown, Awaf.Core.Loc.T("文档"), Awaf.Core.Loc.T("文件路径无效：") + ex.Message); }
        string ext = Path.GetExtension(full).ToLowerInvariant();
        DocumentFormat format = ext switch
        {
            ".pdf" => DocumentFormat.Pdf,
            ".docx" => DocumentFormat.Docx,
            ".xlsx" => DocumentFormat.Xlsx,
            ".pptx" => DocumentFormat.Pptx,
            _ => DocumentFormat.Unknown,
        };
        if (format == DocumentFormat.Unknown) return null;
        string label = Label(format);
        try
        {
            var info = new FileInfo(full);
            if (!info.Exists) return Failure(format, label, Awaf.Core.Loc.T($"找不到{label}文件。"));
            long size = info.Length;
            if (size == 0) return Failure(format, label, Awaf.Core.Loc.T($"{label} 文件为空。"));
            if (size > MaxDocumentFileBytes)
                return Failure(format, label, Awaf.Core.Loc.T($"文件过大（{Formatting.Size(size)}），超过 {Formatting.Size(MaxDocumentFileBytes)} 的文档解析上限。"));
            return format switch
            {
                DocumentFormat.Pdf => ReadPdf(full, size, ct),
                DocumentFormat.Docx => ReadOoxml(full, size, format, label, ct),
                DocumentFormat.Xlsx => ReadOoxml(full, size, format, label, ct),
                DocumentFormat.Pptx => ReadOoxml(full, size, format, label, ct),
                _ => Failure(format, label, Awaf.Core.Loc.T("不支持的文档格式。")),
            };
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or InvalidDataException or XmlException)
        {
            return Failure(format, label, Awaf.Core.Loc.T($"无法读取{label}文档：") + ex.Message);
        }
    }

    static string Label(DocumentFormat format) => format switch
    {
        DocumentFormat.Pdf => "PDF",
        DocumentFormat.Docx => "Word",
        DocumentFormat.Xlsx => "Excel",
        DocumentFormat.Pptx => "PowerPoint",
        _ => Awaf.Core.Loc.T("文档"),
    };

    static DocumentSummary Failure(DocumentFormat format, string label, string message) => new()
    {
        Succeeded = false,
        Format = format,
        FormatLabel = label,
        Message = message,
    };

    // ---- PDF -----------------------------------------------------------------------------------------

    static DocumentSummary ReadPdf(string full, long fileSize, CancellationToken ct)
    {
        byte[] scan;
        bool scanTruncated = false;
        try
        {
            using var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (fileSize <= MaxPdfScanBytes)
            {
                scan = ReadBytes(stream, (int)Math.Min(fileSize, MaxPdfScanBytes), ct);
            }
            else
            {
                int part = MaxPdfScanBytes / 2;
                byte[] head = ReadBytes(stream, part, ct);
                stream.Seek(fileSize - part, SeekOrigin.Begin);
                byte[] tail = ReadBytes(stream, part, ct);
                scan = new byte[head.Length + tail.Length];
                Buffer.BlockCopy(head, 0, scan, 0, head.Length);
                Buffer.BlockCopy(tail, 0, scan, head.Length, tail.Length);
                scanTruncated = true;
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return Failure(DocumentFormat.Pdf, "PDF", Awaf.Core.Loc.T("无法读取 PDF 文件：") + ex.Message);
        }

        int headLength = Math.Min(scan.Length, 1024);
        string asciiHead = Encoding.Latin1.GetString(scan, 0, headLength);
        int header = asciiHead.IndexOf("%PDF-", StringComparison.Ordinal);
        if (header < 0)
            return Failure(DocumentFormat.Pdf, "PDF", Awaf.Core.Loc.T("无法读取 PDF 文档：文件已损坏或不是有效的 PDF 文件。"));

        string? version = ParsePdfVersion(asciiHead, header + 5);
        int pageCount = CountPdfPages(scan);
        bool encrypted = ContainsAscii(scan, "/Encrypt");
        bool hasEof = ContainsAscii(scan, "%%EOF");
        var info = ParsePdfInfo(scan);

        var notes = new List<string>();
        if (encrypted) notes.Add(Awaf.Core.Loc.T("文档已加密，仅显示可读取的头信息，页面与元数据可能不完整"));
        if (scanTruncated) notes.Add(Awaf.Core.Loc.T("文件较大，仅扫描了开头与结尾部分"));
        if (!hasEof) notes.Add(Awaf.Core.Loc.T("未找到文件结束标记，文件可能不完整或已损坏"));
        if (!encrypted && info.Count == 0) notes.Add(Awaf.Core.Loc.T("未找到可读取的文档信息字典"));

        return new DocumentSummary
        {
            Succeeded = true,
            Format = DocumentFormat.Pdf,
            FormatLabel = "PDF",
            PdfVersion = version,
            PageCount = pageCount,
            Encrypted = encrypted,
            Truncated = scanTruncated,
            Title = info.GetValueOrDefault("Title"),
            Author = info.GetValueOrDefault("Author"),
            Subject = info.GetValueOrDefault("Subject"),
            Keywords = info.GetValueOrDefault("Keywords"),
            Creator = info.GetValueOrDefault("Creator"),
            Producer = info.GetValueOrDefault("Producer"),
            Created = NormalizePdfDate(info.GetValueOrDefault("CreationDate")),
            Modified = NormalizePdfDate(info.GetValueOrDefault("ModDate")),
            Message = notes.Count == 0 ? "" : string.Join("；", notes) + "。",
        };
    }

    static byte[] ReadBytes(Stream stream, int count, CancellationToken ct)
    {
        byte[] buffer = new byte[Math.Max(0, count)];
        int read = 0;
        while (read < buffer.Length)
        {
            ct.ThrowIfCancellationRequested();
            int n = stream.Read(buffer, read, Math.Min(64 * 1024, buffer.Length - read));
            if (n <= 0) break;
            read += n;
        }
        if (read < buffer.Length) Array.Resize(ref buffer, read);
        return buffer;
    }

    static string? ParsePdfVersion(string head, int start)
    {
        int index = start;
        var builder = new StringBuilder();
        while (index < head.Length && builder.Length < 12)
        {
            char c = head[index];
            if (char.IsAsciiDigit(c) || c == '.') { builder.Append(c); index++; }
            else break;
        }
        string value = builder.ToString().Trim('.');
        return value.Length > 0 && char.IsAsciiDigit(value[0]) ? value : null;
    }

    static bool ContainsAscii(byte[] data, string token)
    {
        byte[] needle = Encoding.ASCII.GetBytes(token);
        return data.AsSpan().IndexOf(needle) >= 0;
    }

    static int CountPdfPages(byte[] scan)
    {
        byte[] typeToken = Encoding.ASCII.GetBytes("/Type");
        byte[] pageToken = Encoding.ASCII.GetBytes("/Page");
        int count = 0;
        int position = 0;
        while (position < scan.Length)
        {
            int found = scan.AsSpan(position).IndexOf(typeToken);
            if (found < 0) break;
            int index = position + found;
            position = index + typeToken.Length;
            int cursor = position;
            if (cursor < scan.Length && !IsPdfWhitespace(scan[cursor]) && scan[cursor] != (byte)'/') continue;
            while (cursor < scan.Length && IsPdfWhitespace(scan[cursor])) cursor++;
            if (cursor + pageToken.Length > scan.Length) continue;
            if (!scan.AsSpan(cursor, pageToken.Length).SequenceEqual(pageToken)) continue;
            int after = cursor + pageToken.Length;
            if (after < scan.Length)
            {
                byte next = scan[after];
                if (char.IsAsciiLetter((char)next) || char.IsAsciiDigit((char)next) || next == (byte)'_') continue;
            }
            count++;
        }
        return count;
    }

    static bool IsPdfWhitespace(byte value) => value is 0 or 9 or 10 or 12 or 13 or 32;

    static bool IsPdfDelimiter(byte value) => value is (byte)'(' or (byte)')' or (byte)'<' or (byte)'>' or (byte)'[' or (byte)']' or (byte)'{' or (byte)'}' or (byte)'/' or (byte)'%';

    static int SkipPdfWhitespace(byte[] data, int index)
    {
        while (index < data.Length)
        {
            if (IsPdfWhitespace(data[index])) { index++; continue; }
            if (data[index] == (byte)'%')
            {
                while (index < data.Length && data[index] != (byte)'\n' && data[index] != (byte)'\r') index++;
                continue;
            }
            break;
        }
        return index;
    }

    static Dictionary<string, string> ParsePdfInfo(byte[] scan)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        string[] keys = ["Title", "Author", "Subject", "Keywords", "Creator", "Producer", "CreationDate", "ModDate"];

        byte[] infoKey = Encoding.ASCII.GetBytes("/Info");
        int searchFrom = 0;
        int infoPos = -1;
        while (true)
        {
            int found = scan.AsSpan(searchFrom).IndexOf(infoKey);
            if (found < 0) break;
            int index = searchFrom + found;
            int after = index + infoKey.Length;
            if (after < scan.Length && (char.IsAsciiLetter((char)scan[after]) || char.IsAsciiDigit((char)scan[after]))) { searchFrom = after; continue; }
            infoPos = after;
            searchFrom = after;
        }
        if (infoPos >= 0)
        {
            int cursor = SkipPdfWhitespace(scan, infoPos);
            int numStart = cursor;
            while (cursor < scan.Length && char.IsAsciiDigit((char)scan[cursor])) cursor++;
            if (cursor > numStart && int.TryParse(Encoding.ASCII.GetString(scan, numStart, cursor - numStart), out int objectNumber))
            {
                cursor = SkipPdfWhitespace(scan, cursor);
                int genStart = cursor;
                while (cursor < scan.Length && char.IsAsciiDigit((char)scan[cursor])) cursor++;
                if (cursor > genStart && int.TryParse(Encoding.ASCII.GetString(scan, genStart, cursor - genStart), out int generation))
                {
                    cursor = SkipPdfWhitespace(scan, cursor);
                    if (cursor < scan.Length && scan[cursor] == (byte)'R')
                    {
                        int objectStart = FindPdfObject(scan, objectNumber, generation);
                        if (objectStart >= 0)
                        {
                            int dictStart = scan.AsSpan(objectStart).IndexOf("<<"u8);
                            if (dictStart >= 0)
                                ParsePdfDictionary(scan, objectStart + dictStart, result, keys);
                        }
                    }
                }
            }
        }

        if (result.Count < keys.Length)
        {
            foreach (string key in keys)
            {
                if (result.ContainsKey(key)) continue;
                byte[] token = Encoding.ASCII.GetBytes("/" + key);
                int search = 0;
                while (search < scan.Length)
                {
                    int found = scan.AsSpan(search).IndexOf(token);
                    if (found < 0) break;
                    int index = search + found;
                    int after = index + token.Length;
                    search = after;
                    if (after < scan.Length)
                    {
                        byte next = scan[after];
                        if (char.IsAsciiLetter((char)next) || char.IsAsciiDigit((char)next)) continue;
                        if (!IsPdfWhitespace(next) && !IsPdfDelimiter(next) && next != (byte)'/' && next != (byte)'(' && next != (byte)'<') continue;
                    }
                    if (!TryParsePdfValue(scan, after, out string value, out _)) continue;
                    value = CleanText(value, 512) ?? "";
                    if (value.Length == 0) continue;
                    result[key] = value;
                    break;
                }
            }
        }
        return result;
    }

    static int FindPdfObject(byte[] scan, int objectNumber, int generation)
    {
        string numText = objectNumber.ToString(CultureInfo.InvariantCulture);
        string genText = generation.ToString(CultureInfo.InvariantCulture);
        int search = 0;
        while (search < scan.Length)
        {
            int found = scan.AsSpan(search).IndexOf(Encoding.ASCII.GetBytes(numText));
            if (found < 0) break;
            int index = search + found;
            search = index + numText.Length;
            if (index > 0 && char.IsAsciiDigit((char)scan[index - 1])) continue;
            int cursor = index + numText.Length;
            if (cursor >= scan.Length || !IsPdfWhitespace(scan[cursor])) continue;
            cursor = SkipPdfWhitespace(scan, cursor);
            if (cursor + genText.Length > scan.Length) continue;
            if (!scan.AsSpan(cursor, genText.Length).SequenceEqual(Encoding.ASCII.GetBytes(genText))) continue;
            cursor += genText.Length;
            if (cursor >= scan.Length || !IsPdfWhitespace(scan[cursor])) continue;
            cursor = SkipPdfWhitespace(scan, cursor);
            if (cursor + 3 <= scan.Length && scan.AsSpan(cursor, 3).SequenceEqual("obj"u8)) return cursor + 3;
        }
        return -1;
    }

    static void ParsePdfDictionary(byte[] scan, int dictStart, Dictionary<string, string> result, string[] keys)
    {
        if (dictStart + 1 >= scan.Length || scan[dictStart] != (byte)'<' || scan[dictStart + 1] != (byte)'<') return;
        int cursor = dictStart + 2;
        while (cursor < scan.Length)
        {
            cursor = SkipPdfWhitespace(scan, cursor);
            if (cursor + 1 < scan.Length && scan[cursor] == (byte)'>' && scan[cursor + 1] == (byte)'>') break;
            if (cursor >= scan.Length || scan[cursor] != (byte)'/')
            {
                cursor++;
                continue;
            }
            int nameStart = ++cursor;
            while (cursor < scan.Length && !IsPdfWhitespace(scan[cursor]) && !IsPdfDelimiter(scan[cursor])) cursor++;
            string name = Encoding.Latin1.GetString(scan, nameStart, cursor - nameStart);
            if (name.Contains('#', StringComparison.Ordinal)) name = DecodePdfName(name);
            if (!keys.Contains(name, StringComparer.Ordinal))
            {
                // Skip one value token (strings/dicts included) and continue scanning the dictionary.
                if (TryParsePdfValue(scan, cursor, out _, out int next)) cursor = next;
                continue;
            }
            if (TryParsePdfValue(scan, cursor, out string value, out int valueEnd))
            {
                cursor = valueEnd;
                value = CleanText(value, 512) ?? "";
                if (value.Length > 0 && !result.ContainsKey(name)) result[name] = value;
            }
            else
            {
                cursor++;
            }
        }
    }

    static string DecodePdfName(string name)
    {
        var bytes = new List<byte>(name.Length);
        for (int i = 0; i < name.Length; i++)
        {
            if (name[i] == '#' && i + 2 < name.Length && byte.TryParse(name.AsSpan(i + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
            {
                bytes.Add(b);
                i += 2;
            }
            else
            {
                bytes.Add((byte)name[i]);
            }
        }
        return Encoding.Latin1.GetString(bytes.ToArray());
    }

    static bool TryParsePdfValue(byte[] scan, int start, out string value, out int end)
    {
        value = "";
        end = start;
        int cursor = SkipPdfWhitespace(scan, start);
        if (cursor >= scan.Length) return false;
        byte b = scan[cursor];
        if (b == (byte)'(')
        {
            var bytes = new List<byte>();
            int depth = 1;
            cursor++;
            while (cursor < scan.Length && depth > 0)
            {
                byte c = scan[cursor++];
                if (c == (byte)'\\')
                {
                    if (cursor >= scan.Length) break;
                    byte next = scan[cursor++];
                    switch (next)
                    {
                        case (byte)'n': bytes.Add((byte)'\n'); break;
                        case (byte)'r': bytes.Add((byte)'\r'); break;
                        case (byte)'t': bytes.Add((byte)'\t'); break;
                        case (byte)'b': bytes.Add((byte)'\b'); break;
                        case (byte)'f': bytes.Add((byte)'\f'); break;
                        case (byte)'(': bytes.Add((byte)'('); break;
                        case (byte)')': bytes.Add((byte)')'); break;
                        case (byte)'\\': bytes.Add((byte)'\\'); break;
                        case (byte)'\r': if (cursor < scan.Length && scan[cursor] == (byte)'\n') cursor++; break;
                        case (byte)'\n': break;
                        case >= (byte)'0' and <= (byte)'7':
                        {
                            int octal = next - (byte)'0';
                            for (int k = 0; k < 2 && cursor < scan.Length && scan[cursor] >= (byte)'0' && scan[cursor] <= (byte)'7'; k++)
                                octal = octal * 8 + (scan[cursor++] - (byte)'0');
                            bytes.Add((byte)(octal & 0xFF));
                            break;
                        }
                        default: bytes.Add(next); break;
                    }
                    continue;
                }
                if (c == (byte)'(') { depth++; bytes.Add(c); continue; }
                if (c == (byte)')') { depth--; if (depth > 0) bytes.Add(c); continue; }
                bytes.Add(c);
            }
            value = DecodePdfString(bytes.ToArray());
            end = cursor;
            return true;
        }
        if (b == (byte)'<' && !(cursor + 1 < scan.Length && scan[cursor + 1] == (byte)'<'))
        {
            var hex = new List<byte>();
            cursor++;
            char? high = null;
            while (cursor < scan.Length)
            {
                byte c = scan[cursor++];
                if (c == (byte)'>') break;
                if (!IsHexByte(c)) continue;
                if (high is null) high = (char)c;
                else
                {
                    hex.Add((byte)((HexValue(high.Value) << 4) | HexValue((char)c)));
                    high = null;
                }
            }
            if (high is not null) hex.Add((byte)(HexValue(high.Value) << 4));
            value = DecodePdfString(hex.ToArray());
            end = cursor;
            return true;
        }
        if (b == (byte)'/')
        {
            int nameStart = ++cursor;
            while (cursor < scan.Length && !IsPdfWhitespace(scan[cursor]) && !IsPdfDelimiter(scan[cursor])) cursor++;
            string name = Encoding.Latin1.GetString(scan, nameStart, cursor - nameStart);
            value = name.Contains('#', StringComparison.Ordinal) ? DecodePdfName(name) : name;
            end = cursor;
            return true;
        }
        if (b == (byte)'<' && cursor + 1 < scan.Length && scan[cursor + 1] == (byte)'<')
        {
            // Nested dictionary: consume through the matching ">>" (bounded depth).
            int depth = 0;
            while (cursor + 1 < scan.Length)
            {
                if (scan[cursor] == (byte)'<' && scan[cursor + 1] == (byte)'<') { depth++; cursor += 2; continue; }
                if (scan[cursor] == (byte)'>' && scan[cursor + 1] == (byte)'>')
                {
                    depth--;
                    cursor += 2;
                    if (depth == 0) break;
                    continue;
                }
                cursor++;
            }
            value = "";
            end = cursor;
            return true;
        }
        int tokenStart = cursor;
        while (cursor < scan.Length && !IsPdfWhitespace(scan[cursor]) && !IsPdfDelimiter(scan[cursor])) cursor++;
        if (cursor == tokenStart) return false;
        value = Encoding.Latin1.GetString(scan, tokenStart, cursor - tokenStart);
        end = cursor;
        return true;
    }

    static bool IsHexByte(byte value) =>
        value is >= (byte)'0' and <= (byte)'9' or >= (byte)'a' and <= (byte)'f' or >= (byte)'A' and <= (byte)'F';

    static int HexValue(char c) => c <= '9' ? c - '0' : (c <= 'F' ? c - 'A' + 10 : c - 'a' + 10);

    static string DecodePdfString(byte[] bytes)
    {
        if (bytes.Length == 0) return "";
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        try
        {
            return new UTF8Encoding(false, true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }

    static string? NormalizePdfDate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string text = raw.Trim();
        if (text.StartsWith("D:", StringComparison.Ordinal)) text = text[2..];
        if (text.Length >= 4 && int.TryParse(text.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out int year) && year >= 1900 && year <= 2999)
        {
            int month = text.Length >= 6 && int.TryParse(text.AsSpan(4, 2), NumberStyles.None, CultureInfo.InvariantCulture, out int m) ? Math.Clamp(m, 1, 12) : 1;
            int day = text.Length >= 8 && int.TryParse(text.AsSpan(6, 2), NumberStyles.None, CultureInfo.InvariantCulture, out int d) ? Math.Clamp(d, 1, DateTime.DaysInMonth(year, month)) : 1;
            int hour = text.Length >= 10 && int.TryParse(text.AsSpan(8, 2), NumberStyles.None, CultureInfo.InvariantCulture, out int h) ? Math.Clamp(h, 0, 23) : 0;
            int minute = text.Length >= 12 && int.TryParse(text.AsSpan(10, 2), NumberStyles.None, CultureInfo.InvariantCulture, out int mi) ? Math.Clamp(mi, 0, 59) : 0;
            int second = text.Length >= 14 && int.TryParse(text.AsSpan(12, 2), NumberStyles.None, CultureInfo.InvariantCulture, out int s) ? Math.Clamp(s, 0, 59) : 0;
            return new DateTime(year, month, day, hour, minute, second).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        }
        return CleanText(raw, 64);
    }

    static string? CleanText(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value)) return null;
        var builder = new StringBuilder(Math.Min(value.Length, maxLength));
        bool lastSpace = false;
        foreach (char c in value)
        {
            if (c == '\0' || (char.IsControl(c) && c is not '\n' and not '\r' and not '\t')) continue;
            char normalized = c is '\r' or '\n' or '\t' ? ' ' : c;
            if (normalized == ' ')
            {
                if (lastSpace) continue;
                lastSpace = true;
            }
            else
            {
                lastSpace = false;
            }
            builder.Append(normalized);
            if (builder.Length >= maxLength) break;
        }
        string text = builder.ToString().Trim();
        return text.Length == 0 ? null : text;
    }

    // ---- OOXML (DOCX / XLSX / PPTX) -------------------------------------------------------------------

    sealed class DocumentLimitException(string message) : Exception(message);
    sealed class OoxmlBudget { public long TotalRead; }

    sealed class OoxmlProperties
    {
        public string? Title;
        public string? Author;
        public string? Subject;
        public string? Keywords;
        public string? Creator;
        public string? Created;
        public string? Modified;
        public string? Application;
        public int Pages;
        public int Words;
    }

    static DocumentSummary ReadOoxml(string full, long fileSize, DocumentFormat format, string label, CancellationToken ct)
    {
        if (fileSize > MaxDocumentFileBytes)
            return Failure(format, label, Awaf.Core.Loc.T($"文件过大（{Formatting.Size(fileSize)}），超过 {Formatting.Size(MaxDocumentFileBytes)} 的文档解析上限。"));
        try
        {
            using var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);
            if (archive.Entries.Count > MaxOoxmlEntries)
                return Failure(format, label, Awaf.Core.Loc.T($"文档包含 {archive.Entries.Count} 个压缩条目，超过上限 {MaxOoxmlEntries}，已停止解析。"));
            var budget = new OoxmlBudget();
            OoxmlProperties props = ReadOoxmlProperties(archive, budget, ct);
            return format switch
            {
                DocumentFormat.Docx => ReadDocxBody(archive, budget, props, ct),
                DocumentFormat.Xlsx => ReadXlsxBody(archive, budget, props, ct),
                DocumentFormat.Pptx => ReadPptxBody(archive, budget, props, ct),
                _ => Failure(format, label, Awaf.Core.Loc.T("不支持的 Office 文档格式。")),
            };
        }
        catch (OperationCanceledException) { throw; }
        catch (DocumentLimitException ex)
        {
            return Failure(format, label, Awaf.Core.Loc.T("文档内容超过解析上限：") + ex.Message);
        }
        catch (InvalidDataException)
        {
            return Failure(format, label, Awaf.Core.Loc.T($"无法读取 {label} 文档：文件不是有效的 Office 文档，或已加密/损坏。"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or XmlException or ArgumentException or InvalidOperationException)
        {
            return Failure(format, label, Awaf.Core.Loc.T($"无法读取 {label} 文档：文件已损坏或格式无效。"));
        }
    }

    static byte[]? ReadOoxmlEntry(ZipArchive archive, string entryName, OoxmlBudget budget, CancellationToken ct)
    {
        ZipArchiveEntry? match = null;
        foreach (var entry in archive.Entries)
        {
            if (string.Equals(entry.FullName.Replace('\\', '/'), entryName, StringComparison.OrdinalIgnoreCase)) { match = entry; break; }
        }
        if (match is null) return null;
        long declared;
        try { declared = match.Length; } catch { declared = -1; }
        if (declared > MaxOoxmlEntryBytes)
            throw new DocumentLimitException(Awaf.Core.Loc.T($"条目“{entryName}”大小超过上限 {Formatting.Size(MaxOoxmlEntryBytes)}。"));
        if (declared > 0 && budget.TotalRead + declared > MaxOoxmlTotalBytes)
            throw new DocumentLimitException(Awaf.Core.Loc.T($"解压后总大小超过上限 {Formatting.Size(MaxOoxmlTotalBytes)}。"));
        using var input = match.Open();
        using var memory = new MemoryStream(declared > 0 && declared <= int.MaxValue ? (int)declared : 4096);
        byte[] buffer = new byte[64 * 1024];
        long entryRead = 0;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            int read = input.Read(buffer, 0, buffer.Length);
            if (read <= 0) break;
            entryRead += read;
            if (entryRead > MaxOoxmlEntryBytes)
                throw new DocumentLimitException(Awaf.Core.Loc.T($"条目“{entryName}”超过单条目上限 {Formatting.Size(MaxOoxmlEntryBytes)}。"));
            budget.TotalRead += read;
            if (budget.TotalRead > MaxOoxmlTotalBytes)
                throw new DocumentLimitException(Awaf.Core.Loc.T($"解压后总大小超过上限 {Formatting.Size(MaxOoxmlTotalBytes)}。"));
            memory.Write(buffer, 0, read);
        }
        return memory.ToArray();
    }

    static XDocument? ParseXml(byte[] bytes)
    {
        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                IgnoreComments = true,
                IgnoreProcessingInstructions = true,
                IgnoreWhitespace = true,
                MaxCharactersInDocument = MaxOoxmlEntryBytes,
                MaxCharactersFromEntities = 0,
            };
            using var stream = new MemoryStream(bytes, writable: false);
            using var reader = XmlReader.Create(stream, settings);
            return XDocument.Load(reader, LoadOptions.None);
        }
        catch (XmlException)
        {
            return null;
        }
    }

    static OoxmlProperties ReadOoxmlProperties(ZipArchive archive, OoxmlBudget budget, CancellationToken ct)
    {
        var props = new OoxmlProperties();
        byte[]? coreBytes = ReadOoxmlEntry(archive, "docProps/core.xml", budget, ct);
        if (coreBytes is not null)
        {
            var doc = ParseXml(coreBytes);
            if (doc?.Root is not null)
            {
                foreach (var element in doc.Root.Elements())
                {
                    string text = element.Value.Trim();
                    if (text.Length == 0) continue;
                    switch (element.Name.LocalName)
                    {
                        case "title": props.Title = CleanText(text, 512); break;
                        case "creator":
                            props.Author = CleanText(text, 512);
                            props.Creator = props.Author;
                            break;
                        case "subject": props.Subject = CleanText(text, 512); break;
                        case "keywords": props.Keywords = CleanText(text, 512); break;
                        case "created": props.Created = NormalizeIsoDate(text); break;
                        case "modified": props.Modified = NormalizeIsoDate(text); break;
                    }
                }
            }
        }
        byte[]? appBytes = ReadOoxmlEntry(archive, "docProps/app.xml", budget, ct);
        if (appBytes is not null)
        {
            var doc = ParseXml(appBytes);
            if (doc?.Root is not null)
            {
                foreach (var element in doc.Root.Elements())
                {
                    string text = element.Value.Trim();
                    if (text.Length == 0) continue;
                    switch (element.Name.LocalName)
                    {
                        case "Application": props.Application = CleanText(text, 256); break;
                        case "Pages": props.Pages = ParseNonNegativeInt(text); break;
                        case "Words": props.Words = ParseNonNegativeInt(text); break;
                    }
                }
            }
        }
        return props;
    }

    static int ParseNonNegativeInt(string text) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) && value > 0 ? value : 0;

    static string? NormalizeIsoDate(string text)
    {
        string cleaned = text.Trim();
        if (DateTime.TryParse(cleaned, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AssumeUniversal, out DateTime parsed))
            return parsed.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        return CleanText(cleaned, 64);
    }

    static DocumentSummary BuildOoxmlSummary(
        DocumentFormat format,
        string label,
        OoxmlProperties props) => new()
        {
            Succeeded = true,
            Format = format,
            FormatLabel = label,
            Title = props.Title,
            Author = props.Author ?? props.Creator,
            Subject = props.Subject,
            Keywords = props.Keywords,
            Creator = props.Creator,
            Application = props.Application,
            Created = props.Created,
            Modified = props.Modified,
            WordCount = props.Words,
            PageCount = props.Pages,
        };

    static DocumentSummary ReadDocxBody(ZipArchive archive, OoxmlBudget budget, OoxmlProperties props, CancellationToken ct)
    {
        byte[]? bodyBytes = ReadOoxmlEntry(archive, "word/document.xml", budget, ct);
        if (bodyBytes is null)
            return Failure(DocumentFormat.Docx, "Word", Awaf.Core.Loc.T("无法读取 Word 文档：缺少正文内容（word/document.xml）。"));
        var doc = ParseXml(bodyBytes);
        if (doc?.Root is null)
            return Failure(DocumentFormat.Docx, "Word", Awaf.Core.Loc.T("无法读取 Word 文档：正文内容已损坏。"));

        var paragraphs = new List<string>();
        var builder = new StringBuilder();
        bool truncated = false;
        foreach (var paragraph in doc.Descendants().Where(e => e.Name.LocalName == "p"))
        {
            ct.ThrowIfCancellationRequested();
            string text = ExtractWordParagraph(paragraph);
            if (text.Length == 0) continue;
            if (paragraphs.Count >= MaxParagraphs)
            {
                truncated = true;
                break;
            }
            int separatorLength = builder.Length > 0 ? 2 : 0;
            int remaining = MaxParagraphChars - builder.Length - separatorLength;
            if (remaining <= 0)
            {
                truncated = true;
                break;
            }
            string toAdd = text.Length > remaining ? text[..remaining] : text;
            if (toAdd.Length < text.Length) truncated = true;
            paragraphs.Add(toAdd);
            if (builder.Length > 0) builder.Append("\n\n");
            builder.Append(toAdd);
            if (builder.Length >= MaxParagraphChars) truncated = true;
        }
        string message = truncated ? Awaf.Core.Loc.T($"正文较长，仅显示前 {paragraphs.Count} 段 / {MaxParagraphChars} 字符。") : "";
        return BuildOoxmlSummary(DocumentFormat.Docx, "Word", props) with
        {
            Paragraphs = paragraphs,
            Text = builder.ToString(),
            Truncated = truncated,
            Message = message,
        };
    }

    static string ExtractWordParagraph(XElement paragraph)
    {
        var builder = new StringBuilder();
        foreach (var node in paragraph.Descendants())
        {
            if (node.Parent is not null && node.Parent.Name.LocalName == "p" && node.Name.LocalName == "p") continue;
            switch (node.Name.LocalName)
            {
                case "t": builder.Append(node.Value); break;
                case "tab": builder.Append(' '); break;
                case "br":
                case "cr": builder.Append(' '); break;
            }
        }
        return CleanText(builder.ToString(), MaxParagraphChars) ?? "";
    }

    static DocumentSummary ReadXlsxBody(ZipArchive archive, OoxmlBudget budget, OoxmlProperties props, CancellationToken ct)
    {
        byte[]? workbookBytes = ReadOoxmlEntry(archive, "xl/workbook.xml", budget, ct);
        if (workbookBytes is null)
            return Failure(DocumentFormat.Xlsx, "Excel", Awaf.Core.Loc.T("无法读取 Excel 工作簿：缺少工作簿信息（xl/workbook.xml）。"));
        var workbook = ParseXml(workbookBytes);
        if (workbook?.Root is null)
            return Failure(DocumentFormat.Xlsx, "Excel", Awaf.Core.Loc.T("无法读取 Excel 工作簿：工作簿信息已损坏。"));

        var sheets = new List<(string Name, string? RelId)>();
        bool sheetNamesTruncated = false;
        foreach (var sheet in workbook.Descendants().Where(e => e.Name.LocalName == "sheet"))
        {
            ct.ThrowIfCancellationRequested();
            string name = sheet.Attributes().FirstOrDefault(a => a.Name.LocalName == "name")?.Value?.Trim() ?? "";
            if (name.Length == 0) name = $"Sheet{sheets.Count + 1}";
            if (sheets.Count >= MaxSheetNames) { sheetNamesTruncated = true; continue; }
            string? relId = sheet.Attributes().FirstOrDefault(a => a.Name.LocalName == "id" && !string.IsNullOrEmpty(a.Name.NamespaceName))?.Value;
            sheets.Add((name, relId));
        }
        if (sheets.Count == 0)
            return Failure(DocumentFormat.Xlsx, "Excel", Awaf.Core.Loc.T("无法读取 Excel 工作簿：没有工作表。"));

        var rels = ReadRelationships(archive, "xl/_rels/workbook.xml.rels", budget, "xl", ct);
        string firstTarget = sheets[0].RelId is not null && rels.TryGetValue(sheets[0].RelId!, out string? firstMapped) && !string.IsNullOrWhiteSpace(firstMapped)
            ? firstMapped
            : "xl/worksheets/sheet1.xml";

        var sharedStrings = new List<string>();
        byte[]? sharedBytes = ReadOoxmlEntry(archive, "xl/sharedStrings.xml", budget, ct);
        if (sharedBytes is not null)
        {
            var sharedDoc = ParseXml(sharedBytes);
            if (sharedDoc?.Root is not null)
            {
                foreach (var item in sharedDoc.Root.Elements().Where(e => e.Name.LocalName == "si"))
                {
                    ct.ThrowIfCancellationRequested();
                    if (sharedStrings.Count >= MaxSharedStrings) break;
                    sharedStrings.Add(FlattenText(item));
                }
            }
        }

        var rows = new List<IReadOnlyList<string>>();
        bool truncated = sheetNamesTruncated;
        byte[]? sheetBytes = ReadOoxmlEntry(archive, firstTarget, budget, ct);
        if (sheetBytes is not null)
        {
            var sheetDoc = ParseXml(sheetBytes);
            if (sheetDoc?.Root is not null)
            {
                foreach (var row in sheetDoc.Descendants().Where(e => e.Name.LocalName == "row"))
                {
                    ct.ThrowIfCancellationRequested();
                    var cells = new List<string>();
                    foreach (var cell in row.Elements().Where(e => e.Name.LocalName == "c"))
                    {
                        ct.ThrowIfCancellationRequested();
                        if (cells.Count >= MaxSheetColumns) { truncated = true; continue; }
                        cells.Add(ReadCellText(cell, sharedStrings));
                    }
                    while (cells.Count > 0 && cells[^1].Length == 0) cells.RemoveAt(cells.Count - 1);
                    if (cells.Count == 0) continue;
                    if (rows.Count >= MaxSheetRows) { truncated = true; continue; }
                    rows.Add(cells);
                }
            }
        }

        string sheetNamesNote = sheetNamesTruncated ? Awaf.Core.Loc.T($"仅列出前 {MaxSheetNames} 个工作表。") : "";
        string rowNote = truncated ? Awaf.Core.Loc.T($"工作簿内容较长，仅预览首个工作表的前 {MaxSheetRows} 行 / {MaxSheetColumns} 列。") : "";
        if (sheetBytes is null) rowNote = Awaf.Core.Loc.T("缺少首个工作表数据，无法生成单元格预览。");
        string message = string.Join(" ", new[] { sheetNamesNote, rowNote }.Where(s => s.Length > 0));
        string previewText = string.Join("\n", rows.Select(r => string.Join(" | ", r)));
        return BuildOoxmlSummary(DocumentFormat.Xlsx, "Excel", props) with
        {
            SheetNames = sheets.Select(s => s.Name).ToArray(),
            Sheets = [new DocumentSheetPreview(sheets[0].Name, rows)],
            Text = previewText,
            Truncated = truncated || sheetNamesTruncated,
            Message = message,
        };
    }

    static string ReadCellText(XElement cell, List<string> sharedStrings)
    {
        string type = cell.Attributes().FirstOrDefault(a => a.Name.LocalName == "t")?.Value ?? "";
        if (type == "inlineStr")
        {
            var inline = cell.Elements().FirstOrDefault(e => e.Name.LocalName == "is");
            return inline is null ? "" : CleanCell(FlattenText(inline));
        }
        string raw = cell.Elements().FirstOrDefault(e => e.Name.LocalName == "v")?.Value ?? "";
        if (type == "s")
        {
            if (int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int index) && index >= 0 && index < sharedStrings.Count)
                return CleanCell(sharedStrings[index]);
            return "";
        }
        if (type == "b") return raw.Trim() == "1" ? "TRUE" : "FALSE";
        return CleanCell(raw);
    }

    static string CleanCell(string text)
    {
        string cleaned = CleanText(text, 160) ?? "";
        return cleaned;
    }

    static string FlattenText(XElement element)
    {
        var builder = new StringBuilder();
        foreach (var node in element.Descendants())
        {
            if (node.Name.LocalName == "t") builder.Append(node.Value);
            else if (node.Name.LocalName == "tab") builder.Append(' ');
            else if (node.Name.LocalName == "br") builder.Append('\n');
        }
        return builder.ToString();
    }

    static Dictionary<string, string> ReadRelationships(ZipArchive archive, string relsPath, OoxmlBudget budget, string baseDirectory, CancellationToken ct)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        byte[]? bytes = ReadOoxmlEntry(archive, relsPath, budget, ct);
        if (bytes is null) return map;
        var doc = ParseXml(bytes);
        if (doc?.Root is null) return map;
        foreach (var rel in doc.Root.Elements().Where(e => e.Name.LocalName == "Relationship"))
        {
            string? id = rel.Attributes().FirstOrDefault(a => a.Name.LocalName == "Id")?.Value;
            string? target = rel.Attributes().FirstOrDefault(a => a.Name.LocalName == "Target")?.Value;
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(target)) continue;
            string? resolved = ResolveTarget(baseDirectory, target);
            if (resolved is not null) map[id] = resolved;
        }
        return map;
    }

    static string? ResolveTarget(string baseDirectory, string? target)
    {
        if (string.IsNullOrWhiteSpace(target)) return null;
        string normalized = target.Trim().Replace('\\', '/');
        if (normalized.Contains("://", StringComparison.Ordinal)) return null;
        if (normalized.StartsWith('/')) return normalized.TrimStart('/');
        var parts = new List<string>();
        foreach (string segment in baseDirectory.Split('/', StringSplitOptions.RemoveEmptyEntries)) parts.Add(segment);
        foreach (string segment in normalized.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == ".") continue;
            if (segment == "..")
            {
                if (parts.Count <= 1) return null;
                parts.RemoveAt(parts.Count - 1);
                continue;
            }
            if (segment.Contains(':', StringComparison.Ordinal)) return null;
            parts.Add(segment);
        }
        return string.Join('/', parts);
    }

    static DocumentSummary ReadPptxBody(ZipArchive archive, OoxmlBudget budget, OoxmlProperties props, CancellationToken ct)
    {
        byte[]? presentationBytes = ReadOoxmlEntry(archive, "ppt/presentation.xml", budget, ct);
        if (presentationBytes is null)
            return Failure(DocumentFormat.Pptx, "PowerPoint", Awaf.Core.Loc.T("无法读取 PowerPoint 演示文稿：缺少演示文稿信息（ppt/presentation.xml）。"));
        var presentation = ParseXml(presentationBytes);
        if (presentation?.Root is null)
            return Failure(DocumentFormat.Pptx, "PowerPoint", Awaf.Core.Loc.T("无法读取 PowerPoint 演示文稿：演示文稿信息已损坏。"));

        var relIds = new List<string?>();
        foreach (var slideId in presentation.Descendants().Where(e => e.Name.LocalName == "sldId"))
        {
            ct.ThrowIfCancellationRequested();
            string? relId = slideId.Attributes().FirstOrDefault(a => a.Name.LocalName == "id" && !string.IsNullOrEmpty(a.Name.NamespaceName))?.Value;
            relIds.Add(relId);
        }
        int slideCount = relIds.Count;
        if (slideCount == 0)
        {
            slideCount = archive.Entries.Count(e =>
            {
                string name = e.FullName.Replace('\\', '/');
                return name.StartsWith("ppt/slides/slide", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase);
            });
        }
        if (slideCount == 0)
            return Failure(DocumentFormat.Pptx, "PowerPoint", Awaf.Core.Loc.T("无法读取 PowerPoint 演示文稿：没有幻灯片。"));

        var rels = ReadRelationships(archive, "ppt/_rels/presentation.xml.rels", budget, "ppt", ct);
        var titles = new List<string>();
        int limit = Math.Min(slideCount, MaxSlideTitles);
        for (int i = 0; i < limit; i++)
        {
            ct.ThrowIfCancellationRequested();
            string? target = i < relIds.Count && relIds[i] is not null && rels.TryGetValue(relIds[i]!, out string? mapped) ? mapped : null;
            target ??= $"ppt/slides/slide{i + 1}.xml";
            string? title = null;
            byte[]? slideBytes = ReadOoxmlEntry(archive, target, budget, ct);
            if (slideBytes is not null)
            {
                var slide = ParseXml(slideBytes);
                if (slide?.Root is not null) title = ExtractSlideTitle(slide);
            }
            titles.Add(string.IsNullOrWhiteSpace(title) ? Awaf.Core.Loc.T("（无标题）") : title!);
        }
        bool truncated = slideCount > MaxSlideTitles;
        string message = truncated ? Awaf.Core.Loc.T($"仅显示前 {MaxSlideTitles} 张幻灯片标题，共 {slideCount} 张。") : "";
        return BuildOoxmlSummary(DocumentFormat.Pptx, "PowerPoint", props) with
        {
            SlideCount = slideCount,
            SlideTitles = titles,
            Text = string.Join("\n", titles),
            Truncated = truncated,
            Message = message,
        };
    }

    static string? ExtractSlideTitle(XDocument slide)
    {
        string? fallback = null;
        foreach (var shape in slide.Descendants().Where(e => e.Name.LocalName == "sp"))
        {
            var placeholder = shape.Descendants().FirstOrDefault(e => e.Name.LocalName == "ph");
            string? type = placeholder?.Attributes().FirstOrDefault(a => a.Name.LocalName == "type")?.Value;
            var texts = shape.Descendants().Where(e => e.Name.LocalName == "t").Select(e => e.Value).ToList();
            string combined = CleanText(string.Join(" ", texts), 160) ?? "";
            if (combined.Length == 0) continue;
            if (type is "title" or "ctrTitle") return combined;
            fallback ??= combined;
        }
        if (fallback is not null) return fallback;
        var allTexts = slide.Descendants().Where(e => e.Name.LocalName == "t").Select(e => e.Value).ToList();
        return CleanText(string.Join(" ", allTexts), 160);
    }
}

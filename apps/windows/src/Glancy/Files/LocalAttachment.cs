using System.IO;
using System.Text;

namespace Glancy.Files;

internal enum AttachmentAction { Reject, Reveal, Open, CheckImage }

internal sealed record LocalAttachment(AttachmentAction Action, byte[]? Image = null)
{
    private enum Kind { Unknown, Text, PropertyList, Image, Markup, Rtf, Compound, Package }

    private static Kind Type(string extension) => extension switch
    {
        "" or ".txt" or ".text" or ".log" or ".csv" or ".tsv" or ".json" or ".jsonc" or ".yaml" or ".yml"
            or ".toml" or ".ini" or ".conf" or ".cfg" or ".swift" or ".h" or ".hpp" or ".c" or ".cc"
            or ".cpp" or ".cxx" or ".m" or ".mm" or ".cs" or ".go" or ".rs" or ".java" or ".kt" or ".scala" => Kind.Text,
        ".plist" => Kind.PropertyList,
        ".jpg" or ".jpeg" or ".png" or ".gif" or ".webp" or ".tif" or ".tiff" or ".heic" or ".bmp" => Kind.Image,
        ".html" or ".htm" or ".xml" or ".svg" or ".css" => Kind.Markup,
        ".rtf" => Kind.Rtf,
        ".doc" or ".xls" or ".ppt" => Kind.Compound,
        ".docx" or ".xlsx" or ".pptx" or ".pages" or ".numbers" or ".key" or ".odt" or ".ods" or ".odp" => Kind.Package,
        _ => Kind.Unknown
    };

    internal static string Extension(string path) => Path.GetExtension(path).ToLowerInvariant();
    internal static bool Supports(string path) => Type(Extension(path)) != Kind.Unknown;

    internal static int InspectionSize(string ext, long size)
    {
        Kind kind = Type(ext);
        if (size <= 0 || kind == Kind.Unknown) return 0;
        int limit = (kind == Kind.Image ? 32 : 4) * 1024 * 1024;
        return (int)(kind is Kind.Markup or Kind.Compound or Kind.Package || size > limit
            ? Math.Min(size, 4096) : size);
    }

    // Only after an explicit link activation. Hold no file across a prompt.
    internal static LocalAttachment Inspect(string path, FileRevision stamp, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var ext = Extension(path);
        var size = InspectionSize(ext, stamp.Size);
        if (size == 0) return new(AttachmentAction.Reject);
        using var handle = LocalFile.Open(path, out _);
        if (handle == null || LocalFile.Revision(handle) != stamp)
            throw new IOException("The attachment changed.");
        var bytes = new byte[size];
        using var stream = new FileStream(handle, FileAccess.Read, bufferSize: 1);
        for (int p = 0; p < size; p += 65536)
        {
            token.ThrowIfCancellationRequested();
            stream.ReadExactly(bytes.AsSpan(p, Math.Min(size - p, 65536)));
        }
        var action = Evaluate(ext, stamp.Size, bytes, token);
        if (LocalFile.Revision(handle) != stamp || !DocumentMonitor.Matches(path, stamp))
            throw new IOException("The attachment changed.");
        return new(action, action == AttachmentAction.CheckImage ? bytes : null);
    }

    internal static AttachmentAction Evaluate(string ext, long size, ReadOnlySpan<byte> bytes,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (bytes.IsEmpty || bytes.Length != InspectionSize(ext, size))
            return AttachmentAction.Reject;
        bool prefix = bytes.Length != size;
        switch (Type(ext))
        {
            case Kind.Package:
                return bytes.StartsWith("PK\x03\x04"u8) ? AttachmentAction.Reveal : AttachmentAction.Reject;
            case Kind.Compound:
                return bytes.StartsWith((ReadOnlySpan<byte>)[0xd0, 0xcf, 0x11, 0xe0, 0xa1, 0xb1, 0x1a, (byte)0xe1])
                    ? AttachmentAction.Reveal : AttachmentAction.Reject;
            case Kind.Markup:
                return !bytes.Contains((byte)0) && !Start(bytes).StartsWith("#!", StringComparison.Ordinal) && !bytes.StartsWith("MZ"u8)
                    ? AttachmentAction.Reveal : AttachmentAction.Reject;
            case Kind.Rtf:
                if (!bytes.StartsWith("{\\rtf1"u8)) return AttachmentAction.Reject;
                return !prefix && SimpleRtf(bytes) ? AttachmentAction.Open : AttachmentAction.Reveal;
            case Kind.PropertyList:
                if (!prefix) return PropertyList.Valid(bytes, token) ? AttachmentAction.Open : AttachmentAction.Reject;
                var head = Start(bytes);
                return bytes.StartsWith("bplist00"u8) || head.StartsWith("<plist>", StringComparison.Ordinal) ||
                    head.StartsWith("<plist ", StringComparison.Ordinal) || head.StartsWith("<?xml ", StringComparison.Ordinal) &&
                        (head.Contains("<plist>") || head.Contains("<plist "))
                    ? AttachmentAction.Reveal : AttachmentAction.Reject;
            case Kind.Image:
                if (!ImageHeader(ext, bytes)) return AttachmentAction.Reject;
                return prefix ? AttachmentAction.Reveal : AttachmentAction.CheckImage;
            case Kind.Text:
                if (!Plain(bytes, prefix)) return AttachmentAction.Reject;
                if (!prefix && ext is (".csv" or ".tsv") && PossibleFormula(bytes)) return AttachmentAction.Reveal;
                return prefix ? AttachmentAction.Reveal : AttachmentAction.Open;
            default: return AttachmentAction.Reject;
        }
    }

    private static string Start(ReadOnlySpan<byte> bytes)
    {
        var value = Encoding.UTF8.GetString(bytes);
        int i = 0;
        while (i < value.Length && (value[i] == '\ufeff' || char.IsWhiteSpace(value[i]))) i++;
        return value.Substring(i, Math.Min(4096, value.Length - i)).ToLowerInvariant();
    }

    private static bool Plain(ReadOnlySpan<byte> bytes, bool prefix)
    {
        foreach (byte b in bytes)
            if (b < 32 && b is not (9 or 10 or 13)) return false;
        if (!prefix && !System.Text.Unicode.Utf8.IsValid(bytes)) return false;
        var text = Start(bytes);
        return text.Length != 0 && !text.StartsWith("mz", StringComparison.Ordinal) && !text.StartsWith("#!", StringComparison.Ordinal) && !text.StartsWith("<?", StringComparison.Ordinal) &&
            !text.StartsWith("<html", StringComparison.Ordinal) && !text.StartsWith("<script", StringComparison.Ordinal) && !text.StartsWith("<svg", StringComparison.Ordinal) &&
            !text.StartsWith("<!doctype", StringComparison.Ordinal) && !text.StartsWith("[internetshortcut]", StringComparison.Ordinal) &&
            !text.StartsWith("%pdf-", StringComparison.Ordinal) && !text.StartsWith("{\\rtf", StringComparison.Ordinal) && !text.StartsWith("bplist00", StringComparison.Ordinal) &&
            !text.StartsWith("begin tell", StringComparison.Ordinal) && !text.StartsWith("tell application", StringComparison.Ordinal) &&
            !text.StartsWith("@echo", StringComparison.Ordinal) && !text.StartsWith("windows registry editor", StringComparison.Ordinal) &&
            !text.StartsWith("regedit4", StringComparison.Ordinal) && !text.StartsWith("[shell]", StringComparison.Ordinal) && !text.StartsWith("[.shellclassinfo]", StringComparison.Ordinal);
    }

    // Importers differ on quoting, separators and whitespace. When the
    // bytes could introduce a formula, do not start an associated program.
    private static bool PossibleFormula(ReadOnlySpan<byte> data)
    {
        var text = Encoding.UTF8.GetString(data);
        for (int i = 0; i < text.Length; ++i)
        {
            char c = text[i];
            if (c is '=' or '+' or '@' or '＝' or '＋' or '－' or '＠') return true;
            if (c == '-' && (i == 0 || !char.IsAsciiLetterOrDigit(text[i - 1]))) return true;
        }
        return false;
    }

    private static bool ImageHeader(string ext, ReadOnlySpan<byte> data) => data.Length >= 12 && ext switch
    {
        ".png" => data[0] == 137 && data[1..].StartsWith("PNG\r\n\x1a\n"u8),
        ".jpg" or ".jpeg" => data[0] == 255 && data[1] == 216 && data[2] == 255,
        ".gif" => data.StartsWith("GIF87a"u8) || data.StartsWith("GIF89a"u8),
        ".webp" => data.StartsWith("RIFF"u8) && data[8..].StartsWith("WEBP"u8),
        ".bmp" => data.StartsWith("BM"u8),
        ".tiff" or ".tif" => data.StartsWith("II*\0"u8) || data.StartsWith("MM\0*"u8),
        ".heic" => data[4..].StartsWith("ftypheic"u8) || data[4..].StartsWith("ftypheix"u8) ||
            data[4..].StartsWith("ftypmif1"u8) && data[12..Math.Min(data.Length, 96)].IndexOf("heic"u8) >= 0,
        _ => false
    };

    // No destinations, fields, objects, binary data or unknown controls.
    // More complex RTF remains eligible for a confirmed Explorer selection.
    private static bool SimpleRtf(ReadOnlySpan<byte> data)
    {
        Span<char> control = stackalloc char[10];
        int depth = 0;
        for (int i = 0; i < data.Length;)
        {
            int c = data[i++];
            if (c == '{')
            {
                if (++depth > 64) return false;
            }
            else if (c == '}')
            {
                if (--depth != 0) continue;
                foreach (byte rest in data[i..])
                    if (rest is not (9 or 10 or 13 or 32)) return false;
                return true;
            }
            else if (c == '\\')
            {
                if (i == data.Length) return false;
                if (data[i] is 92 or 123 or 125) { i++; continue; }
                int start = i;
                while (i < data.Length && char.IsAsciiLetter((char)data[i])) ++i;
                if (i - start is 0 or > 10) return false;
                int chars = Encoding.ASCII.GetChars(data[start..i], control);
                ReadOnlySpan<char> word = control[..chars];
                if (word is not ("rtf" or "ansi" or "ansicpg" or "deff" or "fonttbl" or "f" or "fnil"
                    or "fswiss" or "froman" or "fmodern" or "fcharset" or "colortbl" or "red" or "green"
                    or "blue" or "cf" or "fs" or "b" or "i" or "ul" or "ulnone" or "plain" or "pard"
                    or "par" or "line" or "tab" or "uc" or "u" or "lang")) return false;
            }
            else if (c is not (9 or 10 or 13 or >= 32 and <= 126)) return false;
        }
        return false;
    }
}

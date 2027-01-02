using System.IO;
using System.Text;

namespace Glancy.Reading;

// Explorer supplies the stream. There is deliberately no base path,
// URL resolver, document session, script host or personal state here.
internal sealed record PreviewDocument(ReadingDocument Model, bool Partial, string? Raw)
{
    internal const int ByteLimit = 2 * 1024 * 1024;
    private const int Lines = 32768, RawLimit = 16384;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    internal static PreviewDocument Read(ReadOnlySpan<byte> bytes, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        bytes = bytes[..Math.Min(bytes.Length, ByteLimit + 1)];
        if (bytes.IndexOf((byte)0) >= 0) throw new InvalidDataException();
        int end = Math.Min(bytes.Length, ByteLimit);
        int lines = 0;
        for (int i = 0; i < end; ++i)
        {
            if (bytes[i] != '\n' && (bytes[i] != '\r' || i + 1 < end && bytes[i + 1] == '\n')) continue;
            if (++lines > Lines) { end = i; break; }
        }

        string? original = null;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            bool partial = end < bytes.Length;
            if (partial)
            {
                int limit = Math.Max(0, end - 3);
                while (end > limit && (bytes[end] & 0xc0) == 0x80) --end;
            }
            var prefix = bytes[..end];
            if (prefix.StartsWith("\uFEFF"u8)) prefix = prefix[3..];
            string source;
            try { source = Utf8.GetString(prefix); }
            catch (DecoderFallbackException error) when (error.Index > 0)
            {
                // A malformed tail must never activate resources from the
                // preceding text. Show only a short, valid literal prefix.
                int stop = Math.Min(RawLimit, error.Index);
                while (stop > 0 && stop < prefix.Length && (prefix[stop] & 0xc0) == 0x80) --stop;
                if (stop == 0) throw;
                return new(new("", []), true, Utf8.GetString(prefix[..stop]));
            }
            original ??= source;
            var parsed = MarkdownReader.Parse(source, partial);
            token.ThrowIfCancellationRequested();
            if (Fits(parsed))
            {
                if (!partial || parsed.Blocks.Count > 0) return new(parsed, partial, null);
                // One incomplete list, fence, paragraph or other subtree.
                // Expose only a bounded literal, never reparse a clipped tail.
                int count = Math.Min(RawLimit, original.Length);
                if (count > 0 && char.IsHighSurrogate(original[count - 1])) --count;
                return new(new("", []), true, original[..count]);
            }
            end /= 2;
        }
    }

    // Limit WPF object count separately from stream size. Retry on a
    // shorter prefix so a single dense table/list cannot be split in half.
    private static bool Fits(ReadingDocument model)
    {
        if (model.Blocks.Count > 1200) return false;
        int objects = 0, cells = 0, characters = 0, pictures = 0;
        foreach (var block in model.Blocks)
        {
            objects += block.Inlines.Count;
            if (block.Rows != null)
                foreach (var row in block.Rows) cells += row.Cells.Count;
            // A stand-alone image stores its address in Literal. What
            // the user sees in a pathless preview is its alternative.
            int text = 0;
            foreach (var span in block.Inlines)
            {
                text += span.Text.Length;
                if (span.ImageUrl != null && ++pictures > 128) return false;
            }
            if (block.Literal is { } literal)
            {
                text = Math.Max(text, literal.Length);
                objects += 2 * literal.AsSpan().Count('\n');
            }
            characters += text;
            if (objects > 8192 || cells > 2048 || characters > 256 * 1024) return false;
        }
        return true;
    }
}

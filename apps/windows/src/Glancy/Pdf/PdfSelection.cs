using System.Text;
using Glancy.Reading;

namespace Glancy.Pdf;

internal sealed record PdfResult(TextAccess Access, IReadOnlyList<ReadingRange> Matches, int Current);

internal sealed partial class PdfBook
{
    internal async Task<PdfResult> Find(string query, int preferred, CancellationToken token,
        Action<ReadingRange>? first = null)
    {
        token.ThrowIfCancellationRequested();
        if (!CanCopy) return new(TextAccess.Restricted, [], -1);
        string term = query.Trim();
        if (term.Length == 0) return new(TextAccess.Empty, [], -1);
        int start = Math.Clamp(preferred, 0, _sizes.Length - 1);
        var page = await Text(start, false, token, PdfPriority.Visible).ConfigureAwait(false);
        var index = page.Value.IndexOf(term, StringComparison.OrdinalIgnoreCase);
        if (index >= 0)
            first?.Invoke(new(new(start, index), new(start, index + term.Length)));
        var result = new TextSearch(term.Length);
        var access = TextAccess.Empty;
        int current = -1;
        for (int i = 0; i < _sizes.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var text = i == start ? page : await Text(i, false, token).ConfigureAwait(false);
            if (text.Access == TextAccess.Unreadable) access = TextAccess.Unreadable;
            if (text.Access != TextAccess.Available) continue;
            if (access == TextAccess.Empty) access = TextAccess.Available;
            if (i == start && index >= 0) current = result.Count;
            bool notify = index < 0 && result.Count == 0;
            if (!result.Append(i, text.Value, term, token, 4_000_000))
                throw new PdfException(PdfIssue.Unsupported);
            if (notify && result.Count != 0) first?.Invoke(result[0]);
        }
        token.ThrowIfCancellationRequested();
        return new(access, result, result.Count == 0 ? -1 : Math.Max(0, current));
    }

    internal ReadingRange AllText => new(default, new(_sizes.Length - 1, int.MaxValue));

    internal async Task<string?> SelectedText(ReadingRange selection, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (selection.IsEmpty || !CanCopy || selection.Start.Block < 0 || selection.End.Block >= _sizes.Length)
            return null;
        var result = new StringBuilder();
        for (int i = selection.Start.Block; i <= selection.End.Block; i++)
        {
            var text = await Text(i, false, token, PdfPriority.Nearby).ConfigureAwait(false);
            if (text.Access is TextAccess.Restricted or TextAccess.Unreadable) return null;
            int a = i == selection.Start.Block ? selection.Start.Offset : 0;
            int b = i == selection.End.Block && selection.End.Offset != int.MaxValue ? selection.End.Offset : text.Value.Length;
            if (a < 0 || b < a || b > text.Value.Length || result.Length + b - a > 16 * 1024 * 1024)
                return null;
            if (b == a) continue;
            if (result.Length > 0) result.Append('\n');
            result.Append(text.Value, a, b - a);
        }
        token.ThrowIfCancellationRequested();
        return result.Length == 0 ? null : result.ToString();
    }
}

internal static class PdfSelection
{
    internal static int? Offset(PdfText page, PdfPoint point, bool nearest, bool insertion = true)
    {
        int? result = null;
        double best = nearest ? double.MaxValue : 1;
        foreach (var glyph in page.Glyphs)
        {
            var b = glyph.Box;
            double dx = point.X - Math.Clamp(point.X, b.Left, b.Right);
            double dy = point.Y - Math.Clamp(point.Y, b.Top, b.Bottom);
            double distance = dx * dx + dy * dy;
            if (distance > best) continue;
            best = distance;
            var center = new PdfPoint((b.Left + b.Right) / 2, (b.Top + b.Bottom) / 2);
            bool after = glyph.Direction switch
            {
                1 => point.Y >= center.Y,
                2 => point.X <= center.X,
                3 => point.Y <= center.Y,
                _ => point.X >= center.X
            };
            result = insertion && after ? glyph.End : glyph.Start;
            if (distance == 0) break;
        }
        return result;
    }

    internal static string? ShortTerm(PdfText text, ReadingRange selection)
    {
        if (selection.Start.Block != selection.End.Block || selection.IsEmpty || selection.Start.Offset < 0 ||
            selection.End.Offset > text.Value.Length) return null;
        var value = text.Value.AsSpan(selection.Start.Offset, selection.End.Offset - selection.Start.Offset).Trim();
        return value.Length is > 0 and <= 48 && !value.Contains('\n') ? value.ToString() : null;
    }

    internal static IEnumerable<PdfRect> Lines(PdfText page, int from, int to)
    {
        var line = new PdfRect();
        int direction = -1;
        for (int i = page.First(from); i < page.Glyphs.Count && page.Glyphs[i].Start < to; ++i)
        {
            var glyph = page.Glyphs[i];
            var b = glyph.Box;
            bool vertical = (glyph.Direction & 1) != 0;
            bool fits = direction == glyph.Direction && (vertical
                ? Math.Abs(line.Left - b.Left) + Math.Abs(line.Right - b.Right) < .45 * b.Width &&
                    Math.Max(b.Top - line.Bottom, line.Top - b.Bottom) < b.Width
                : Math.Abs(line.Top - b.Top) + Math.Abs(line.Bottom - b.Bottom) < .45 * b.Height &&
                    Math.Max(b.Left - line.Right, line.Left - b.Right) < b.Height);
            if (!fits && line.Valid) yield return line;
            line = fits ? line.Union(b) : b;
            direction = glyph.Direction;
        }
        if (line.Valid) yield return line;
    }
}

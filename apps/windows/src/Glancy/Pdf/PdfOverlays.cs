namespace Glancy.Pdf;

internal readonly record struct PdfInk(byte Red, byte Green, byte Blue)
{
    internal static PdfInk Rgb(double r, double g, double b) =>
        new((byte)Math.Round(255 * r), (byte)Math.Round(255 * g), (byte)Math.Round(255 * b));
}

internal sealed record PdfMark(PdfPoint[] Points, PdfInk Color, double Opacity);

internal sealed class PdfOverlays
{
    internal Dictionary<int, List<PdfMark>> Marks { get; } = [];
    internal Dictionary<int, List<PdfField>> Fields { get; } = [];

    internal PdfText WithFields(int index, PdfText content, bool geometry)
    {
        if (!Fields.TryGetValue(index, out var fields) || content.Access == TextAccess.Restricted)
            return content;
        var text = new System.Text.StringBuilder(content.Value);
        var glyphs = new List<PdfGlyph>(content.Glyphs);
        foreach (var field in fields)
        {
            if (text.Length > 0) text.Append('\n');
            if (geometry)
                foreach (var g in field.Glyphs) glyphs.Add(g with { Start = text.Length + g.Start });
            text.Append(field.Value);
        }
        return new(TextAccess.Available, text.ToString(), glyphs);
    }

    internal IReadOnlyList<PdfMark> DisplayMarks(int index, nint page, PageSize size)
    {
        if (!Marks.TryGetValue(index, out var marks)) return [];
        var map = PageTransform.From(page, size);
        return marks.Select(m => m with { Points = m.Points.Select(p => map.Map(p.X, p.Y)).ToArray() }).ToArray();
    }
}

internal sealed partial class PdfStructure
{
    private readonly record struct Boxes(object? Media, object? Crop, object? Rotation);
    private readonly PdfOverlays _overlays = new();

    internal PdfOverlays Inspect(PageSize[] sizes, bool copy, bool print, bool form, bool encrypted,
        Func<char, PdfMetric?>? measure)
    {
        try { return Validate(sizes, copy, print, form, encrypted, measure); }
        catch (PdfException ex) when (ex.Issue == PdfIssue.Unsupported && _catalog.ContainsKey("AcroForm"))
        {
            throw Forms();
        }
    }

    private PdfOverlays Validate(PageSize[] sizes, bool copy, bool print, bool form, bool encrypted,
        Func<char, PdfMetric?>? measure)
    {
        var catalog = _catalog;
        if (catalog.ContainsKey("AA")) throw new PdfException(PdfIssue.Actions);
        var names = Get(catalog, "Names");
        if (catalog.ContainsKey("AF") || catalog.ContainsKey("EmbeddedFiles") ||
            names is PdfMap files && files.ContainsKey("EmbeddedFiles")) throw new PdfException(PdfIssue.Attachments);
        if (catalog.ContainsKey("JavaScript") || names is PdfMap scripts && scripts.ContainsKey("JavaScript"))
            throw new PdfException(PdfIssue.Actions);
        if (names is not (null or DBNull or PdfMap)) throw Unknown();
        bool hasForm = catalog.ContainsKey("AcroForm");
        if (form && !hasForm || hasForm && measure == null) throw Forms();
        bool hasAction = catalog.ContainsKey("OpenAction");
        var special = hasForm || hasAction;
        var failure = hasForm ? PdfIssue.Forms : PdfIssue.Actions;
        if (special && (_encrypted || encrypted || !copy || !print || sizes.Length > 256 ||
            !catalog.Only("Type", "Pages", "Version", "AcroForm", "OpenAction", "Lang", "Metadata")))
            throw new PdfException(failure);
        if (hasForm) ReadFields(Map(Get(catalog, "AcroForm")));
        int index = 0;
        var seen = new HashSet<PdfMap>();
        void Visit(PdfMap page, Boxes boxes, int depth)
        {
            _budget.Consume();
            if (depth > 64 || !seen.Add(page)) throw Unknown();
            if (page.ContainsKey("AA")) throw new PdfException(PdfIssue.Actions);
            if (page.ContainsKey("AF")) throw new PdfException(PdfIssue.Attachments);
            if (special)
                boxes = new(Get(page, "MediaBox") ?? boxes.Media, Get(page, "CropBox") ?? boxes.Crop,
                    Get(page, "Rotate") ?? boxes.Rotation);
            if (page.Is("Type", "Pages"))
            {
                foreach (var child in ArrayOf(Get(page, "Kids"))) Visit(Map(child), boxes, depth + 1);
                return;
            }
            if (index >= sizes.Length || !page.Is("Type", "Page")) throw Unknown();
            if (special)
            {
                if (index == 0 && hasAction && !Initial(Get(catalog, "OpenAction"), page))
                    throw new PdfException(PdfIssue.Actions);
                var size = sizes[index];
                var media = Numbers(boxes.Media, 4);
                if (page.ContainsKey("UserUnit") || boxes.Rotation is not (null or 0d) ||
                    media[0] != 0 || media[1] != 0 || (float)media[2] != size.Width || (float)media[3] != size.Height ||
                    boxes.Crop != null && !Numbers(boxes.Crop, 4).SequenceEqual(media))
                    throw new PdfException(failure);
            }
            if (Get(page, "Annots") is { } annotations and not DBNull)
            {
                foreach (var item in ArrayOf(annotations))
                {
                    _budget.Consume();
                    var entry = Map(item);
                    if (entry.ContainsKey("FS") || entry.ContainsKey("AF") || entry.Is("Subtype", "FileAttachment"))
                        throw new PdfException(PdfIssue.Attachments);
                    if (entry.Is("Subtype", "Widget"))
                    {
                        if (!hasForm || measure == null) throw Forms();
                        PlaceField(index, sizes[index], page, entry, measure);
                        continue;
                    }
                    if (special) throw new PdfException(failure);
                    if (entry.Is("Subtype", "Highlight") && Highlight(entry) is { } mark)
                    {
                        if (!_overlays.Marks.TryGetValue(index, out var list))
                            _overlays.Marks.Add(index, list = []);
                        list.Add(mark);
                    }
                }
            }
            index++;
        }
        Visit(Map(Get(catalog, "Pages")), default, 0);
        if (index != sizes.Length) throw Unknown();
        if (_widgets.Count != 0) throw Forms();
        return _overlays;
    }

    private bool Initial(object? value, PdfMap first)
    {
        if (value is PdfMap action)
        {
            if (action.ContainsKey("Type") && !action.Is("Type", "Action")) return false;
            if (action.Is("S", "Named")) return action.Only("Type", "S", "N") && action.Is("N", "FirstPage");
            if (!action.Is("S", "GoTo") || !action.Only("Type", "S", "D")) return false;
            value = Get(action, "D");
        }
        return value is List<object> { Count: 2 } dest && Resolve(dest[0]) == first &&
            dest[1] is PdfName { Value: "Fit" };
    }

    private double[] Numbers(object? value, int count)
    {
        var list = ArrayOf(value);
        if (list.Count != count) throw Unknown();
        _budget.Consume(count * 8);
        return list.Select(v => Resolve(v) is double d && double.IsFinite(d) ? d : throw Unknown()).ToArray();
    }

    private PdfMark? Highlight(PdfMap mark)
    {
        if (mark.ContainsKey("A") || mark.ContainsKey("AA") || mark.ContainsKey("OC") ||
            (mark.Int("F", 0) & 35) != 0 ||
            Get(mark, "QuadPoints") is not List<object> points || points.Count is 0 or > 32768 ||
            points.Count % 8 != 0 || Get(mark, "Rect") is not List<object> { Count: 4 } rect) return null;
        var r = Numbers(rect, 4);
        if (r[0] >= r[2] || r[1] >= r[3]) return null;
        var numbers = Numbers(points, points.Count);
        if (numbers.Any(n => Math.Abs(n) > 1_000_000)) return null;
        var result = new PdfPoint[numbers.Length / 2];
        for (int i = 0; i < result.Length; ++i) result[i] = new(numbers[2 * i], numbers[2 * i + 1]);
        var color = new PdfInk(255, 255, 0);
        if (Get(mark, "C") is List<object> { Count: 1 or 3 or 4 } colors)
        {
            var c = Numbers(colors, colors.Count);
            if (c.All(x => x is >= 0 and <= 1))
                color = c.Length switch
                {
                    1 => PdfInk.Rgb(c[0], c[0], c[0]),
                    3 => PdfInk.Rgb(c[0], c[1], c[2]),
                    _ => PdfInk.Rgb((1 - c[0]) * (1 - c[3]), (1 - c[1]) * (1 - c[3]), (1 - c[2]) * (1 - c[3]))
                };
        }
        double opacity = Get(mark, "CA") is double a ? Math.Clamp(a, 0, 1) : 1;
        return new(result, color, opacity);
    }
}

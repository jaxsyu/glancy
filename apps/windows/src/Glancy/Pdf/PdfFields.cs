using System.Globalization;
using System.Text;

namespace Glancy.Pdf;

internal readonly record struct PdfMetric(double Advance, double Ascent, double Descent, PdfRect Ink);
internal sealed record PdfField(string Value, PdfRect Area, PdfRect Clip, PdfInk Color, double FontSize, double Baseline,
    PdfGlyph[] Glyphs);
internal sealed partial class PdfStructure
{
    private sealed record Appearance(double Size, PdfInk Color, double X, double Y, PdfRect Clip);
    private static PdfException Forms() => new(PdfIssue.Forms);
    private readonly Dictionary<PdfMap, (string Value, double[] Area, Appearance? Style, double Size)> _widgets = [];

    private string StringOf(PdfMap dict, string key)
    {
        if (Get(dict, key) is not byte[] { Length: > 0 and <= 8192 } bytes) throw Forms();
        if (bytes is [0xfe, 0xff, ..] && bytes.Length > 2 && bytes.Length % 2 == 0)
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Any(b => b is < 32 or > 126)) throw Forms();
        return Encoding.ASCII.GetString(bytes);
    }

    private static bool Printable(char c) => c is >= ' ' and <= '~' or '\u2013' or '\u2014' or '\u2018' or
        '\u2019' or '\u201c' or '\u201d' or '\u2026' or >= '\u3000' and <= '\u303f' or
        >= '\u3400' and <= '\u4dbf' or >= '\u4e00' and <= '\u9fff' or >= '\uff01' and <= '\uff5e' or '\uffe5';

    private double Font(PdfMap resources, string key, string size)
    {
        if (key.Length < 2 || key[0] != '/' || !resources.Only("Font") ||
            Get(resources, "Font") is not PdfMap fonts || Get(fonts, key[1..]) is not PdfMap face ||
            !face.Only("Type", "Subtype", "BaseFont", "Encoding") ||
            face.ContainsKey("Type") && !face.Is("Type", "Font") ||
            !face.Is("Subtype", "Type1") || !face.Is("BaseFont", "Helvetica") ||
            face.ContainsKey("Encoding") && !face.Is("Encoding", "WinAnsiEncoding")) throw Forms();
        double value = Decimal(size);
        return value is >= 4 and <= 72 ? value : throw Forms();
    }

    private static double Decimal(string token) => double.TryParse(token, NumberStyles.AllowLeadingSign |
        NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) ? n : throw Forms();

    private static string[] Words(string s) => s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    private void ReadFields(PdfMap form)
    {
        if (!form.Only("Fields", "DR", "DA", "NeedAppearances") ||
            Get(form, "NeedAppearances") is not (null or bool) ||
            Get(form, "Fields") is not List<object> { Count: > 0 and <= 256 } fields)
            throw Forms();
        double size = 0;
        if (Get(form, "NeedAppearances") is true)
        {
            if (Words(StringOf(form, "DA")) is not [var key, var number, "Tf", "0", "g"]) throw Forms();
            size = Font(Map(Get(form, "DR")), key, number);
        }
        var names = new HashSet<string>(StringComparer.Ordinal);
        int characters = 0;
        foreach (var item in fields)
        {
            _budget.Consume();
            var field = Map(item);
            if (size > 0 ? !field.Only("Type", "Subtype", "FT", "T", "V", "Rect", "P", "F", "Ff") :
                !field.Only("Type", "Subtype", "FT", "T", "V", "Rect", "P", "F", "Ff",
                    "AP", "DA", "DV", "MaxLen", "TU", "Q")) throw Forms();
            if (field.ContainsKey("Type") && !field.Is("Type", "Annot") ||
                !field.Is("Subtype", "Widget") || !field.Is("FT", "Tx") || !names.Add(StringOf(field, "T")) ||
                field.Int("F", 0) is not (0 or 4) || field.Int("Ff", 0) is not (0 or 1)) throw Forms();
            var text = StringOf(field, "V");
            if (!text.All(Printable) || (characters += text.Length) > 65536) throw Forms();
            var area = Numbers(Get(field, "Rect"), 4);
            if (!(area[0] >= 0 && area[1] >= 0 && area[0] < area[2] && area[1] < area[3] &&
                area[2] <= 14400 && area[3] <= 14400)) throw Forms();
            var style = size == 0 ? ReadAppearance(field, text, area[2] - area[0], area[3] - area[1]) : null;
            if (!_widgets.TryAdd(field, (text, area, style, size))) throw Forms();
        }
    }

    // Only one matching Tj in a simple normal appearance. Never execute a
    // supplied display list, path, action or resource.
    private Appearance ReadAppearance(PdfMap field, string value, double width, double height)
    {
        if (value.Any(c => c is > '~' or '\'' or '(' or ')' or '\\' or '\u0060') ||
            Get(field, "AP") is not PdfMap ap || !ap.Only("N") || ap.GetValueOrDefault("N") is not PdfRef id ||
            !_index.TryGetValue(id.Id, out var entry) || entry.Kind != 1) throw Forms();
        var source = Source(id);
        if (source.Read() is not PdfMap stream ||
            !stream.Only("Type", "Subtype", "FormType", "BBox", "Matrix", "Resources", "Length", "Filter") ||
            stream.ContainsKey("Type") && !stream.Is("Type", "XObject") || !stream.Is("Subtype", "Form") ||
            stream.Int("FormType", 1) != 1 || stream.Int("Length") is < 1 or > 4096 ||
            !Numbers(Get(stream, "BBox"), 4).SequenceEqual([0, 0, width, height]) ||
            stream.ContainsKey("Matrix") && !Numbers(Get(stream, "Matrix"), 6).SequenceEqual([1d, 0, 0, 1, 0, 0]) ||
            stream.ContainsKey("Filter") && !stream.Is("Filter", "FlateDecode")) throw Forms();
        var bytes = Decode(stream, source.StreamStart(), 16384);
        if (bytes.Any(b => b > 126 || b < 32 && b is not (9 or 10 or 12 or 13))) throw Forms();
        var body = Encoding.ASCII.GetString(bytes);
        int start = body.IndexOf("(" + value + ")", StringComparison.Ordinal);
        if (start < 0) throw Forms();
        var tokens = new Queue<string>(Words(body[..start]));
        bool Take(string word)
        {
            if (!tokens.TryPeek(out var next) || next != word) return false;
            tokens.Dequeue();
            return true;
        }
        string Pop() => tokens.TryDequeue(out var t) ? t : throw Forms();
        double Number() => Decimal(Pop());
        double Channel() => Number() is >= 0 and <= 1 and var c ? c : throw Forms();
        var tail = Words(body[(start + value.Length + 2)..]);
        bool marked = Take("/Tx");
        if (marked && !Take("BMC") || !Take("q") ||
            (marked ? tail is not ["Tj", "ET", "Q", "EMC"] : tail is not ["Tj", "ET", "Q"])) throw Forms();
        var clip = new PdfRect(0, 0, width, height);
        if (!Take("BT"))
        {
            double x = Number(), y = Number(), w = Number(), h = Number();
            if (w <= 0 || h <= 0 || !Take("re") || !Take("W") || !Take("n") || !Take("BT")) throw Forms();
            clip = new(Math.Max(0, x), Math.Max(0, height - y - h), Math.Min(width, x + w), Math.Min(height, height - y));
            if (!clip.Valid) throw Forms();
        }
        var size = Font(Map(Get(stream, "Resources")), Pop(), Pop());
        if (!Take("Tf")) throw Forms();
        double r = Channel(), g = r, b = r;
        if (!Take("g"))
        {
            g = Channel();
            b = Channel();
            if (!Take("rg")) throw Forms();
        }
        bool matrix = tokens.Count == 7;
        if (matrix && !(Take("1") && Take("0") && Take("0") && Take("1"))) throw Forms();
        double left = Number(), bottom = Number();
        if (!Take(matrix ? "Tm" : "Td") || tokens.Count != 0) throw Forms();
        return new(size, PdfInk.Rgb(r, g, b), left, height - bottom, clip);
    }

    private void PlaceField(int index, PageSize size, PdfMap page, PdfMap widget, Func<char, PdfMetric?> measure)
    {
        if (!_widgets.Remove(widget, out var spec) ||
            widget.ContainsKey("P") && Get(widget, "P") != page) throw Forms();
        var (value, area, style, requestedSize) = spec;
        var rect = new PdfRect(area[0], size.Height - area[3], area[2], size.Height - area[1]);
        if (!rect.Valid || rect.Top < 0 || rect.Right > size.Width) throw Forms();
        if (!_overlays.Fields.TryGetValue(index, out var fields))
            _overlays.Fields.Add(index, fields = []);
        if (fields.Any(f => f.Area.Left < rect.Right && rect.Left < f.Area.Right &&
            f.Area.Top < rect.Bottom && rect.Top < f.Area.Bottom)) throw Forms();

        double fontSize = style?.Size ?? requestedSize;
        var metrics = value.Select(c => measure(c) ?? throw Forms()).ToArray();
        double ascent = metrics.Max(m => m.Ascent) * fontSize, descent = metrics.Max(m => m.Descent) * fontSize;
        if (style == null && (metrics.Sum(m => m.Advance) * fontSize + 4 > rect.Width ||
            ascent + descent + 2 > rect.Height)) throw Forms();
        double baseline = rect.Top + (style?.Y ?? (rect.Height + ascent - descent) / 2);
        double x = rect.Left + (style?.X ?? 2);
        var clip = style?.Clip is { } c
            ? new PdfRect(rect.Left + c.Left, rect.Top + c.Top, rect.Left + c.Right, rect.Top + c.Bottom) : rect;
        var glyphs = new PdfGlyph[value.Length];
        var ink = new PdfRect();
        for (int i = 0; i < metrics.Length; i++)
        {
            var m = metrics[i];
            if (m.Ink.Valid)
                ink = ink.Union(new(x + m.Ink.Left * fontSize, baseline + m.Ink.Top * fontSize,
                    x + m.Ink.Right * fontSize, baseline + m.Ink.Bottom * fontSize));
            double end = x + m.Advance * fontSize;
            if (x < clip.Left || end > clip.Right || end <= x) throw Forms();
            glyphs[i] = new(i, 1, new(x, Math.Max(clip.Top, baseline - ascent), end,
                Math.Min(clip.Bottom, baseline + descent)));
            x = end;
        }
        if (!ink.Valid || !clip.Contains(ink.Left, ink.Top) || !clip.Contains(ink.Right, ink.Bottom)) throw Forms();
        fields.Add(new(value, rect, clip, style?.Color ?? default, fontSize, baseline, glyphs));
    }
}

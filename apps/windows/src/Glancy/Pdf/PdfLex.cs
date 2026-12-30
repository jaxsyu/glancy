using System.Globalization;
using System.Text;

namespace Glancy.Pdf;

internal readonly record struct PdfRef(int Id, int Generation);
internal readonly record struct PdfName(string Value);
internal sealed class PdfMap : Dictionary<string, object>
{
    internal bool Is(string key, string name) => this.GetValueOrDefault(key) is PdfName n && n.Value == name;
    internal bool Only(params ReadOnlySpan<string> keys)
    {
        foreach (var key in Keys)
            if (!keys.Contains(key)) return false;
        return true;
    }
    internal int Int(string key, int fallback = -1) =>
        TryGetValue(key, out var value) ? PdfLex.Integer(value) : fallback;
}

// A bounded reader for structural dictionaries only. No page content, fonts,
// images, executable actions, encryption or error recovery are interpreted here.
internal sealed class PdfBudget(CancellationToken token)
{
    private int _remaining = 2_000_000;
    private int _bytes = 64 << 20;
    internal void Consume(int bytes = 0)
    {
        token.ThrowIfCancellationRequested();
        if (--_remaining < 0 || bytes < 0 || (_bytes -= bytes) < 0)
            throw new PdfException(PdfIssue.Unsupported);
    }
}

internal sealed class PdfLex(byte[] data, int start, PdfBudget budget)
{
    internal int Position { get; private set; } = start;
    private int Peek => (uint)Position < (uint)data.Length ? data[Position] : -1;
    private int Get() => (uint)Position < (uint)data.Length ? data[Position++] : throw Invalid();
    private static PdfException Invalid() => new(PdfIssue.Unsupported);
    private static bool Space(int b) => b is 0 or 9 or 10 or 12 or 13 or 32;
    private static bool Boundary(int b) => Space(b) || b is -1 or '(' or ')' or '<' or '>' or '[' or ']' or '/' or '%';
    private void Skip()
    {
        while (true)
        {
            if (Space(Peek))
                Position++;
            else if (Peek == '%')
            {
                while (Peek is not (-1 or 10 or 13)) Position++;
            }
            else return;
        }
    }

    internal bool Take(ReadOnlySpan<byte> word)
    {
        Skip();
        if (Position < 0 || Position > data.Length || !data.AsSpan(Position).StartsWith(word) ||
            (!Boundary(word[^1]) && Position + word.Length < data.Length && !Boundary(data[Position + word.Length])))
            return false;
        Position += word.Length;
        return true;
    }

    internal void Expect(ReadOnlySpan<byte> word)
    {
        if (!Take(word)) throw Invalid();
    }

    internal int StreamStart()
    {
        Expect("stream"u8);
        if (Peek == 13) Position++;
        if (Get() != 10) throw Invalid();
        return Position;
    }

    internal int Natural()
    {
        Skip();
        int first = Position, value = 0;
        while (Peek is >= '0' and <= '9')
        {
            int digit = Get() - '0';
            if (value > (int.MaxValue - digit) / 10) throw Invalid();
            value = value * 10 + digit;
        }
        if (Position == first || !Boundary(Peek)) throw Invalid();
        return value;
    }

    internal static int Integer(object? value) =>
        value is double d && d is >= 0 and <= int.MaxValue && d == Math.Truncate(d) ? (int)d : throw Invalid();

    private object Number()
    {
        var first = Position;
        while (!Boundary(Peek) && Position - first < 64) Position++;
        if (Position == first || !Boundary(Peek) || !double.TryParse(data.AsSpan(first, Position - first),
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d) ||
            !double.IsFinite(d)) throw Invalid();
        if (d is > 0 and <= int.MaxValue && d == Math.Truncate(d))
        {
            int restore = Position;
            Skip();
            if (Peek is >= '0' and <= '9')
            {
                int gen = 0;
                while (Peek is >= '0' and <= '9' && gen <= 65535) gen = gen * 10 + Get() - '0';
                if (gen <= 65535 && Boundary(Peek) && Take("R"u8))
                    return new PdfRef((int)d, gen);
            }
            Position = restore;
        }
        return d;
    }

    private static int Hex(int b) => b switch
    {
        >= '0' and <= '9' => b - '0',
        >= 'A' and <= 'F' => b - 'A' + 10,
        >= 'a' and <= 'f' => b - 'a' + 10,
        _ => throw Invalid()
    };

    private string Name()
    {
        Skip();
        if (Get() != '/') throw Invalid();
        Span<byte> name = stackalloc byte[512];
        int n = 0;
        while (!Boundary(Peek))
        {
            int b = Get();
            if (b == '#') b = 16 * Hex(Get()) + Hex(Get());
            if (b == 0 || n >= name.Length) throw Invalid();
            name[n++] = (byte)b;
        }
        budget.Consume(n);
        return Encoding.Latin1.GetString(name[..n]);
    }

    private byte[] StringBytes()
    {
        bool hex = Get() == '<';
        var bytes = new List<byte>();
        int depth = 1, lead = -1;
        while (depth != 0)
        {
            if (bytes.Count >= 1 << 20) throw Invalid();
            int b = Get();
            if (hex)
            {
                if (Space(b)) continue;
                if (b == '>')
                {
                    if (lead >= 0) bytes.Add((byte)(lead * 16));
                    break;
                }
                if (lead < 0)
                {
                    lead = Hex(b);
                    continue;
                }
                b = lead * 16 + Hex(b);
                lead = -1;
            }
            else if (b == '(') depth++;
            else if (b == ')' && --depth == 0) break;
            else if (b == '\\')
            {
                b = Get();
                if (b is 10 or 13)
                {
                    if (b == 13 && Peek == 10) Position++;
                    continue;
                }
                if (b is >= '0' and <= '7')
                {
                    b -= '0';
                    for (int i = 0; i < 2 && Peek is >= '0' and <= '7'; i++)
                        b = b * 8 + Get() - '0';
                }
                else b = b switch { 'n' => 10, 'r' => 13, 't' => 9, 'b' => 8, 'f' => 12, _ => b };
            }
            bytes.Add((byte)b);
        }
        budget.Consume(bytes.Count);
        return bytes.ToArray();
    }

    internal object Read(int depth = 0)
    {
        budget.Consume();
        if (depth > 48) throw Invalid();
        Skip();
        if (Take("<<"u8))
        {
            var dict = new PdfMap();
            while (!Take(">>"u8))
                if (dict.Count > 65535 || !dict.TryAdd(Name(), Read(depth + 1))) throw Invalid();
            return dict;
        }
        if (Take("["u8))
        {
            var items = new List<object>();
            while (!Take("]"u8)) items.Add(Read(depth + 1));
            return items;
        }
        if (Peek == '/') return new PdfName(Name());
        if (Peek is '<' or '(') return StringBytes();
        if (Take("true"u8)) return true;
        if (Take("false"u8)) return false;
        if (Take("null"u8)) return DBNull.Value;
        return Number();
    }
}

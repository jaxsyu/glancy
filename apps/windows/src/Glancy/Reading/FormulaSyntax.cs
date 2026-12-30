using System.Text;

namespace Glancy.Reading;

// This is a small expression grammar. There is no expansion engine,
// command dispatch to TeX, lookup of files, fonts, lengths or resources.
internal sealed class FormulaSyntax
{
    internal const int ByteLimit = 4096;
    private readonly string _source;
    private int _pos, _commands, _rows = 1, _cells = 1;
    private FormulaSyntax(string source) => _source = source;
    private sealed class Invalid : Exception;

    internal static MathRow? Parse(string source)
    {
        if (source.Length is 0 or > ByteLimit || Encoding.UTF8.GetByteCount(source) > ByteLimit) return null;
        var parser = new FormulaSyntax(source);
        try
        {
            var result = parser.Row(0);
            return parser._pos == source.Length && result.Parts.Count > 0 ? result : null;
        }
        catch (Invalid) { return null; }
    }

    private char Next => _pos >= _source.Length ? '\0' : _source[_pos];

    private void Skip()
    {
        while (char.IsWhiteSpace(Next)) ++_pos;
    }

    private bool Take(char expected)
    {
        if (Next != expected) return false;
        ++_pos;
        return true;
    }

    private void Require(char expected)
    {
        Skip();
        if (!Take(expected)) throw new Invalid();
    }

    private bool At(string token)
    {
        if (!_source.AsSpan(_pos).StartsWith(token, StringComparison.Ordinal)) return false;
        int end = _pos + token.Length;
        return end >= _source.Length || !char.IsAsciiLetter(_source[end]);
    }

    private string Command()
    {
        if (!Take('\\') || ++_commands > 256 || char.IsControl(Next)) throw new Invalid();
        int start = _pos;
        if (char.IsAsciiLetter(Next))
            while (char.IsAsciiLetter(Next)) ++_pos;
        else ++_pos;
        return _source[start.._pos];
    }

    private MathRow Row(int depth, bool index = false)
    {
        if (depth > 24) throw new Invalid();
        List<Formula> parts = [];
        for (;;)
        {
            Skip();
            if (Next is '\0' or '}' or '&' || index && Next == ']' ||
                Next == '\\' && (At(@"\right") || At(@"\end") || At(@"\cr") ||
                    _source.AsSpan(_pos).StartsWith(@"\\"))) break;
            var item = Atom(depth);
            Skip();
            if (Next is '_' or '^')
            {
                Formula? above = null, below = null;
                do
                {
                    bool top = _source[_pos++] == '^';
                    if (top ? above != null : below != null) throw new Invalid();
                    var argument = Atom(depth + 1);
                    if (top) above = argument; else below = argument;
                    Skip();
                } while (Next is '_' or '^');
                item = new MathScripts(item, above, below);
            }
            parts.Add(item);
        }
        return new(parts);
    }

    private Formula Atom(int depth)
    {
        Skip();
        if (depth > 24 || char.IsControl(Next) || Next is '}' or '&' or '$' or '%' or '#' or '^' or '_')
            throw new Invalid();
        if (Take('{'))
        {
            var group = Row(depth + 1);
            Require('}');
            if (group.Parts.Count == 0) throw new Invalid();
            return group;
        }
        if (Next != '\\')
        {
            if (Take('~')) return new MathSpace(.33);
            if (!Rune.TryGetRuneAt(_source, _pos, out var rune)) throw new Invalid();
            _pos += rune.Utf16SequenceLength;
            return FormulaSymbols.Letter(rune.ToString());
        }

        var name = Command();
        if (FormulaSymbols.Commands.TryGetValue(name, out var known)) return known;
        switch (name)
        {
            case "frac" or "tfrac" or "dfrac" or "binom":
                var fraction = new MathFraction(Atom(depth + 1), Atom(depth + 1), name != "binom");
                return fraction.Bar ? fraction : new MathFence("(", fraction, ")");
            case "sqrt":
                Skip();
                Formula? index = null;
                if (Take('['))
                {
                    index = Row(depth + 1, index: true);
                    Require(']');
                }
                return new MathRoot(Atom(depth + 1), index);
            case "left":
                var left = Delimiter();
                var body = Row(depth + 1);
                if (Command() != "right" || body.Parts.Count == 0) throw new Invalid();
                return new MathFence(left, body, Delimiter());
            case "overline" or "underline" or "bar" or "vec" or "overrightarrow" or "hat" or "widehat" or
                "tilde" or "widetilde" or "dot" or "ddot":
                return new MathAccent(name, Atom(depth + 1));
            case "text" or "textrm" or "textnormal" or "mbox" or "mathrm" or "operatorname" or "mathbf" or "textbf":
                return new MathSymbol(PlainGroup(), name switch
                {
                    "operatorname" => MathRole.Operator, "mathrm" => MathRole.Plain,
                    "mathbf" or "textbf" => MathRole.Bold, _ => MathRole.Text
                });
            case "begin": return Grid(depth + 1);
            case "quad": return new MathSpace(1);
            case "qquad": return new MathSpace(2);
            case "," or "thinspace": return new MathSpace(1d / 6);
            case ":": return new MathSpace(2d / 9);
            case ";": return new MathSpace(5d / 18);
            case " ": return new MathSpace(1d / 3);
            case "!": return new MathSpace(-1d / 6);
            default: throw new Invalid();
        }
    }

    private string PlainGroup()
    {
        Require('{');
        var result = new StringBuilder();
        while (!Take('}'))
        {
            if (Next == '\\')
            {
                var escaped = Command();
                if (escaped is not ("{" or "}" or "$" or "%" or "#" or "&" or "_" or " ")) throw new Invalid();
                result.Append(escaped);
            }
            else
            {
                if (Next is '{' or '$' or '%' or '&' or '#' || char.IsControl(Next)) throw new Invalid();
                result.Append(_source[_pos++]);
            }
        }
        if (result.Length == 0) throw new Invalid();
        return result.ToString();
    }

    private string Delimiter()
    {
        Skip();
        if (Take('.')) return "";
        if (Next is '(' or ')' or '[' or ']' or '|' or '<' or '>')
            return _source[_pos++].ToString();
        if (FormulaSymbols.Commands.TryGetValue(Command(), out var symbol) &&
            (symbol.Role is MathRole.Open or MathRole.Close || symbol.Text is "|" or "‖")) return symbol.Text;
        throw new Invalid();
    }

    private MathGrid Grid(int depth)
    {
        string name = PlainGroup();
        if (name is not ("matrix" or "pmatrix" or "bmatrix" or "Bmatrix" or "vmatrix" or "Vmatrix" or
            "aligned" or "cases")) throw new Invalid();
        List<List<MathRow>> rows = [];
        for (;;)
        {
            List<MathRow> line = [];
            do
            {
                if (line.Count == 16 || line.Count != 0 && ++_cells > 128) throw new Invalid();
                line.Add(Row(depth));
            } while (Take('&'));
            rows.Add(line);
            if (At(@"\end")) break;
            if (Command() is not ("\\" or "cr")) throw new Invalid();
            Skip();
            if (At(@"\end")) break;
            if (++_rows > 16 || ++_cells > 128) throw new Invalid();
        }
        if (Command() != "end" || PlainGroup() != name || rows.All(row => row.All(cell => cell.Parts.Count == 0)))
            throw new Invalid();
        return new(name, rows);
    }
}

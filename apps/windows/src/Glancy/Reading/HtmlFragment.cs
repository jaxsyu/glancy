using System.IO;
using System.Net;
using System.Text;

namespace Glancy.Reading;

internal sealed class HtmlFragment(SourceRange original, bool inline = false, bool cell = false)
{
    internal const int Limit = 256 * 1024;
    private readonly List<HtmlNode> _parents = [new("")];
    private int _nodes;

    internal static void CheckSize(ReadOnlySpan<char> raw)
    {
        if (raw.Length > Limit || Encoding.UTF8.GetByteCount(raw) > Limit || raw.Contains('\0'))
            throw new InvalidDataException();
    }

    internal List<HtmlNode> Finish() => _parents.Count == 1 ? _parents[0].Children : throw new InvalidDataException();

    internal void Append(HtmlNode node)
    {
        if (++_nodes > 4096) throw new InvalidDataException();
        node.Accept(_parents, inline, cell);
        _parents[^1].Children.Add(node);
    }

    private static string Decode(string value)
    {
        if (!value.Contains('&')) return value;
        string decoded = WebUtility.HtmlDecode(value.Replace("&colon;", ":", StringComparison.Ordinal));
        return decoded.Contains('\0') ? throw new InvalidDataException() : decoded;
    }

    internal void Read(string raw, InlineSpan? tag = null, string? code = null)
    {
        int at = 0;
        while (at < raw.Length)
        {
            int start = at;
            if (raw[at] != '<')
            {
                at = raw.IndexOf('<', start);
                if (at < 0) at = raw.Length;
                Append(new("") { Text = Decode(raw[start..at]) });
                continue;
            }
            ++at;
            bool closing = Take('/');
            var name = Name();
            if (!char.IsAsciiLetter(name[0])) throw new InvalidDataException();
            bool empty = HtmlBoundaries.Void(name);
            if (closing)
            {
                Space();
                if (!Take('>') || _parents.Count == 1 || _parents[^1].Name != name)
                    throw new InvalidDataException();
                var closed = _parents[^1];
                _parents.RemoveAt(_parents.Count - 1);
                Append(closed);
                continue;
            }
            Dictionary<string, string> fields = new(StringComparer.Ordinal);
            while (true)
            {
                bool separated = Space();
                if (Take('>')) break;
                if (empty && Take('/'))
                {
                    if (!Take('>')) throw new InvalidDataException();
                    break;
                }
                if (!separated || fields.Count >= 12) throw new InvalidDataException();
                var key = Name();
                int mark = at;
                Space();
                string value;
                if (Take('='))
                {
                    Space();
                    int begin = at;
                    if (Take('"') || Take('\''))
                    {
                        int end = raw.IndexOf(raw[begin], at);
                        if (end < 0 || raw.AsSpan(at, end - at).Contains('<')) throw new InvalidDataException();
                        value = raw[at..end];
                        at = end + 1;
                    }
                    else
                    {
                        while (at < raw.Length && raw[at] is not (' ' or '\t' or '\r' or '\n' or '"' or '\'' or
                            '\u0060' or '=' or '<' or '>')) at++;
                        if (at == begin) throw new InvalidDataException();
                        value = raw[begin..at];
                    }
                }
                else
                {
                    if (key != "open") throw new InvalidDataException();
                    at = mark;
                    value = "";
                }
                if (Encoding.UTF8.GetByteCount(value) > 8192 || !fields.TryAdd(key, Decode(value)))
                    throw new InvalidDataException();
            }
            var node = new HtmlNode(name);
            node.Validate(fields, tag?.Source ?? new(original.Start + start, original.Start + at - 1));
            if (node.Link != null && tag?.Link != null) throw new InvalidDataException();
            if (name is "pre" or "code")
            {
                var body = code;
                if (body == null)
                {
                    string close = "</" + name + ">";
                    var end = raw.IndexOf(close, at, StringComparison.OrdinalIgnoreCase);
                    if (end < 0) throw new InvalidDataException();
                    body = raw[at..end];
                    at = end + close.Length;
                }
                if (name == "pre" && body.StartsWith("<code>", StringComparison.OrdinalIgnoreCase) &&
                    body.EndsWith("</code>", StringComparison.OrdinalIgnoreCase)) body = body[6..^7];
                node.Text = Decode(body).Replace("\r\n", "\n").Replace('\r', '\n');
                if (tag != null) node.Inherit(tag);
                Append(node);
            }
            else if (empty)
            {
                if (tag != null) node.Inherit(tag);
                Append(node);
            }
            else
            {
                if (_parents.Count > 32) throw new InvalidDataException();
                _parents.Add(node);
            }
        }

        bool Take(char c)
        {
            if (at == raw.Length || raw[at] != c) return false;
            at++;
            return true;
        }

        bool Space()
        {
            int i = at;
            while (at < raw.Length && raw[at] is ' ' or '\t' or '\r' or '\n') ++at;
            return at != i;
        }

        string Name()
        {
            int i = at;
            while (at < raw.Length && (char.IsAsciiLetterOrDigit(raw[at]) || raw[at] == '-')) ++at;
            if (at - i is < 1 or > 64) throw new InvalidDataException();
            return raw[i..at].ToLowerInvariant();
        }
    }
}

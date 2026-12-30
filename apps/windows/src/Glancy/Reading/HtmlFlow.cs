using System.Text;

namespace Glancy.Reading;

// Formatting follows the element tree. Text from Markdown is already
// decoded, including any literal markup, and must never be parsed again.
internal readonly record struct HtmlFlow(InlineStyle Flags = InlineStyle.None, int? Color = null,
    int? Background = null, string? Link = null, string? Title = null, CellAlignment Align = CellAlignment.Auto)
{
    internal HtmlFlow Enter(HtmlNode node)
    {
        if (node.Style is not { } style) return this;
        return new(Flags | style.Flags, style.Color ?? Color, style.Background ?? Background,
            node.Link ?? Link, node.Title ?? Title, style.Align == CellAlignment.Auto ? Align : style.Align);
    }

    internal InlineSpan Format(InlineSpan span, SourceRange range)
    {
        var ink = span.Html;
        return span with
        {
            Style = span.Style | Flags, Link = span.Link ?? Link, Title = span.Title ?? Title,
            Html = new(ink?.Original ?? range, ink?.Color ?? Color, ink?.Background ?? Background)
        };
    }

    internal List<InlineSpan> Flatten(IEnumerable<HtmlNode> nodes, SourceRange range)
    {
        List<InlineSpan> spans = [];
        bool gap = false;
        Visit(nodes, this);
        // Markdig splits entities into adjacent leaves. Keep them together
        // in a single Run (and a single native keycap or link).
        int write = 0;
        for (int i = 0; i < spans.Count; ++i)
        {
            var span = spans[i];
            StringBuilder? joined = null;
            while (i + 1 < spans.Count && span.ImageUrl == null && spans[i + 1] is { ImageUrl: null } next &&
                span.Style == next.Style && span.Link == next.Link && span.Title == next.Title &&
                span.Html == next.Html && spans[i].Source.End + 1 == next.Source.Start)
            {
                (joined ??= new(span.Text)).Append(next.Text);
                ++i;
            }
            spans[write++] = joined == null ? span :
                span with { Text = joined.ToString(), Source = new(span.Source.Start, spans[i].Source.End) };
        }
        spans.RemoveRange(write, spans.Count - write);
        return spans;

        void Visit(IEnumerable<HtmlNode> children, HtmlFlow parent)
        {
            foreach (var child in children)
            {
                var flow = parent.Enter(child);
                if (child.Name == "br")
                {
                    gap = false;
                    spans.Add(flow.Format(new("\n", InlineStyle.None, range), range));
                }
                else if (child.Inline is { } span) Add(flow, span);
                else if (child.Name == "code") Add(flow, new(child.Text, InlineStyle.None, range));
                else if (child.Name.Length == 0)
                {
                    // Collapse only HTML whitespace, including indentation
                    // around linked badges, never nonbreaking spaces.
                    var text = child.Text;
                    if (text.Length == 0) continue;
                    if (Space(text[0])) gap = true;
                    if (child.Blank && text.All(Space)) continue;
                    var collapsed = new StringBuilder(text.Length);
                    bool space = false;
                    foreach (var c in text)
                    {
                        if (Space(c)) space = true;
                        else
                        {
                            if (space && collapsed.Length > 0) collapsed.Append(' ');
                            collapsed.Append(c);
                            space = false;
                        }
                    }
                    if (collapsed.Length > 0) Add(flow, new(collapsed.ToString(), InlineStyle.None, range));
                    gap = space;
                }
                else Visit(child.Children, flow);
            }
        }

        void Add(HtmlFlow flow, InlineSpan span)
        {
            if (span.Text.Length == 0) return;
            if (gap && spans.Count > 0 && !spans[^1].Text.EndsWith('\n'))
                spans.Add(new(" ", InlineStyle.None, range, Html: new(range)));
            gap = false;
            spans.Add(flow.Format(span, range));
        }

        static bool Space(char c) => c is ' ' or '\r' or '\n' or '\t' or '\f';
    }
}

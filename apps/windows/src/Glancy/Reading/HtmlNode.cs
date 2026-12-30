using System.Globalization;
using System.IO;
using System.Text;
using Glancy.Files;

namespace Glancy.Reading;

// A temporary tree contains values, never WPF objects or resource requests.
// No child reaches a reader until the whole fragment has been validated.
internal sealed class HtmlNode(string name)
{
    internal string Name { get; } = name;
    internal List<HtmlNode> Children { get; } = [];
    internal HtmlStyle? Style { get; private set; }
    internal InlineSpan? Inline { get; private set; }
    internal ReadingBlock? Markdown { get; private init; }
    internal string? Link { get; private set; }
    internal string? Title { get; private set; }
    internal string Text { get; set; } = "";
    internal bool Open { get; private set; }
    internal bool Blank => Name == "" && Inline == null && string.IsNullOrWhiteSpace(Text);
    internal IEnumerable<HtmlNode> Content => Children.Where(n => !n.Blank);
    internal IEnumerable<HtmlNode> Rows => Content.SelectMany(n => n.Name == "tr" ? [n] : n.Content);
    internal bool Container => Name is "div" or "center" or "blockquote" or "li" or "details" or
        "article" or "section" or "header" or "footer" or "aside" or "figure" or "figcaption" or "main" or "address";
    internal bool Block => Container || Name is "p" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or
        "ul" or "ol" or "pre" or "hr" or "table" or "summary" or "#markdown";
    internal bool Cell => Name is "td" or "th";
    private bool Structural => Name is "table" or "thead" or "tbody" or "tfoot" or "tr" or "ol" or "ul";
    private bool Known => Name is "b" or "strong" or "i" or "em" or "u" or "s" or "del" or "mark" or
        "sub" or "sup" or "kbd" or "small" or "span" or "code" or "br" or "a" or "img";

    // Validate syntax without opening a directory or resolving an address.
    // File access and origin checks still use the real document at point of use.
    private const string Base = @"C:\a\b\c\d\e\f\g\h\i\j\k\l\m\n\o\p\source.md";

    internal static HtmlNode FromInline(InlineSpan span) => new("") { Inline = span };
    internal static HtmlNode FromMarkdown(ReadingBlock block) => new("#markdown") { Markdown = block };

    private static void CheckLink(string? value)
    {
        if (value != null && (Encoding.UTF8.GetByteCount(value) > 8192 ||
            DocumentLink.Parse(Base, value).Kind is LinkKind.Blocked or LinkKind.InvalidPage))
            throw new InvalidDataException();
    }

    private static void CheckImage(string? value)
    {
        if (value != null && ImageAddress.Parse(Base, value).Origin == ImageOrigin.Invalid)
            throw new InvalidDataException();
    }

    internal void Validate(Dictionary<string, string> attributes, SourceRange range)
    {
        if (Name is "script" or "style" or "iframe" or "object" or "embed" or "applet" or "form" or
            "button" or "input" or "select" or "option" or "textarea" or "link" or "meta" or "base" or "svg" or
            "math" or "canvas" or "template" or "noscript" or "frame" or "frameset" or "portal" or "area" or
            "map" or "picture" or "source" or "track" or "param" or "xmp" or "plaintext")
            throw new InvalidDataException();
        foreach (var key in attributes.Keys)
        {
            bool allowed = key switch
            {
                "title" => true,
                "src" or "alt" or "width" or "height" => Name == "img",
                "href" => Name == "a",
                "open" => Name == "details",
                "align" => Block || Cell,
                "style" => Name != "img" && (Block || Cell || Known),
                _ => false
            };
            if (!allowed) throw new InvalidDataException();
        }
        Open = attributes.ContainsKey("open");
        Title = attributes.GetValueOrDefault("title");
        if (Name == "a")
        {
            Link = attributes.GetValueOrDefault("href") ?? throw new InvalidDataException();
            CheckLink(Link);
        }
        if (Name == "img")
        {
            string url = attributes.GetValueOrDefault("src") ?? throw new InvalidDataException();
            CheckImage(url);
            int? Side(string key)
            {
                if (!attributes.TryGetValue(key, out var text)) return null;
                if (int.TryParse(text.AsSpan().Trim(), NumberStyles.None,
                        CultureInfo.InvariantCulture, out int n) && n is > 0 and <= 16384) return n;
                throw new InvalidDataException();
            }
            var alt = attributes.GetValueOrDefault("alt");
            Inline = new(string.IsNullOrEmpty(alt) ? string.IsNullOrEmpty(Title) ? "[图片]" : Title : alt,
                InlineStyle.None, range, url, Title: Title, Width: Side("width"), Height: Side("height"));
        }
        Style = new(Name, attributes.GetValueOrDefault("align"), attributes.GetValueOrDefault("style"), Block || Cell);
    }

    internal void Inherit(InlineSpan tag)
    {
        var flags = tag.Style & ~InlineStyle.Markup;
        if (Inline != null) Inline = Inline with { Style = flags, Link = tag.Link };
        else if (Name is "code" or "br")
            Inline = new(Name == "br" ? "\n" : Text, flags, tag.Source, Link: tag.Link);
    }

    internal void Accept(List<HtmlNode> parents, bool inline, bool cell)
    {
        if (Blank) return;
        var parent = parents[^1];
        bool valid = Name switch
        {
            "tr" => parent.Name is "table" or "thead" or "tbody" or "tfoot",
            "td" or "th" => parent.Name == "tr",
            "thead" or "tbody" or "tfoot" => parent.Name == "table",
            "summary" => parent.Name == "details",
            "li" => parent.Name is "ol" or "ul",
            _ => !parent.Structural
        };
        if (!valid || Block && (inline || parent.Name.Length > 0 && !parent.Container && Name != "li") ||
            Name == "table" && parents.Any(p => p.Name == "table") ||
            Name == "code" && (cell || parents.Any(p => p.Cell)) && Text.AsSpan().ContainsAny('\t', '\r', '\n'))
            throw new InvalidDataException();
        if (Inline != null)
        {
            CheckLink(Inline.Link);
            CheckImage(Inline.ImageUrl);
        }
        if (Markdown != null)
            foreach (var span in Markdown.Inlines)
            {
                CheckLink(span.Link);
                CheckImage(span.ImageUrl);
            }
        if (Link != null || Inline?.Link != null || Inline?.ImageUrl != null)
            foreach (var p in parents)
            {
                if (p.Name == "a" && (Link != null || Inline?.Link != null) ||
                    p.Name != "" && !p.Block && !p.Structural && !p.Known && !p.Cell)
                    throw new InvalidDataException();
            }
        if (Name == "details" && (Content.FirstOrDefault() is not { Name: "summary" } first ||
            !first.Content.Any() || Content.Skip(1).Any(n => n.Name == "summary")))
            throw new InvalidDataException();
        if (Name == "table")
        {
            var rows = Rows.ToArray();
            int columns = rows.FirstOrDefault()?.Content.Count() ?? 0;
            if (columns is < 1 or > 64 || rows.Length > 512 || rows.Any(r => r.Content.Count() != columns))
                throw new InvalidDataException();
        }
    }
}

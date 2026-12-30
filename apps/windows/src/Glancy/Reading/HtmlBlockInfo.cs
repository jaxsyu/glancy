namespace Glancy.Reading;

// Indices refer to the complete document, even if the summary itself is
// currently outside the window's mounted range. Mutable state stays in UI.
internal sealed class Disclosure(int summary, bool open, Disclosure? parent)
{
    internal int Summary { get; } = summary;
    internal int Limit { get; set; } = summary + 1;
    internal bool Open { get; } = open;
    internal Disclosure? Parent { get; } = parent;
    internal bool InitiallyHidden => !Open || Parent?.InitiallyHidden == true;
}

internal sealed record HtmlBlockInfo(SourceRange Original, bool LocalHeading = false,
    CellAlignment Alignment = CellAlignment.Auto, Disclosure? Owner = null, Disclosure? Summary = null,
    HtmlStyle? Box = null, bool First = false, bool Last = false);

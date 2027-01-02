using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Glancy.Reading;

namespace Glancy.View;

internal sealed class BoundReadingView
{
    public required FlowDocument Document { get; init; }
    // Marks, anchors and SizedBlocks use the full model's indices. Only BlockRoots is local.
    public List<Block> BlockRoots { get; } = new();
    public int First { get; internal set; }
    public int Limit => First + BlockRoots.Count;
    public bool Contains(int global) => global >= First && global < Limit;
    public Block RootAt(int global) => BlockRoots[global - First];
    public List<(int Index, Block Text, double Width)> SizedBlocks { get; } = new();
    internal bool HasFlowCells { get; set; }
    internal bool HasWideTables { get; private set; }
    internal bool HasPanels { get; set; }
    internal bool HasFences { get; set; }
    internal bool HasCode { get; set; }
    internal bool HasQuotes { get; set; }
    internal HtmlFolds? Folds { get; set; }

    internal double InnerWidth(int index, double column)
    {
        var margin = RootAt(index).Margin;
        return Math.Max(1, column - margin.Left - margin.Right);
    }
    public bool DeferredFit { get; private set; }
    internal ReadingType Type { get; private set; } = ReadingType.Default;
    internal double AvailableWidth { get; private set; } = double.PositiveInfinity;

    // Replace only newly visible or hidden bodies. Keep the clicked
    // summary in its original text container so keyboard focus survives.
    internal bool UpdateVisibility(ReadingDocument model, InlineResources resources)
    {
        for (var i = First; i < Limit; i++)
            if (model.Blocks[i].Html is { Summary: not null, Box: not null } && RootAt(i) is Paragraph title)
                ReadingDocumentView.Format(title, model, i, Type, AvailableWidth, resources.Folds);
        int index = First;
        for (; index < Limit; ++index)
        {
            bool wasHidden = RootAt(index).Tag is Disclosure;
            if (wasHidden != resources.Folds!.Hidden(model.Blocks[index].Html?.Owner)) break;
        }
        if (index == Limit) return false;

        // A sequence of hidden blocks has one physical zero-height root.
        // Start at its first index when a nested fold splits the sequence.
        while (index > First && RootAt(index) == RootAt(index - 1)) --index;
        var blocks = Document.Blocks;
        for (; index < Limit; ++index)
        {
            var old = RootAt(index);
            if (old.Tag is not Disclosure && !resources.Folds!.Hidden(model.Blocks[index].Html?.Owner)) continue;
            if (old.Parent != null) blocks.Remove(old);
            var previous = index > First ? RootAt(index - 1) : null;
            var replacement = ReadingDocumentView.BuildRoot(this, model, resources, index, previous);
            if (replacement != previous)
            {
                if (previous != null) blocks.InsertAfter(previous, replacement);
                else if (blocks.FirstBlock != null) blocks.InsertBefore(blocks.FirstBlock, replacement);
                else blocks.Add(replacement);
            }
            BlockRoots[index - First] = replacement;
        }
        SizedBlocks.RemoveAll(item => RootAt(item.Index).Tag is Disclosure);
        return true;
    }

    public void ApplyType(ReadingDocument model, ReadingType type, double width)
    {
        var textChanged = Type with { Width = type.Width } != type;
        var headingChanged = ReadingTheme.Top(AvailableWidth) != ReadingTheme.Top(width);
        Type = type;
        AvailableWidth = width;
        if (!headingChanged && !textChanged)
            return;

        if (textChanged)
        {
            Document.FontFamily = type.Family;
            Document.FontSize = type.Size;
            Document.LineHeight = type.LineHeight;
        }
        var sized = 0;
        for (var index = First; index < Limit; ++index)
        {
            var block = model.Blocks[index];
            if (!textChanged && block.Kind != ReadingBlockKind.Heading &&
                (index == 0 || model.Blocks[index - 1].Kind != ReadingBlockKind.Heading))
                continue;
            var root = RootAt(index);
            var paragraph = root;
            if (root is BlockUIContainer { Child: ScrollViewer { Content: FlowDocumentScrollViewer viewer } })
                paragraph = viewer.Document?.Blocks.FirstBlock;
            if (root is BlockUIContainer { Child: SourcePanel })
            {
                ReadingDocumentView.Format(root, model, index, type, width, Folds);
                continue;
            }
            if (paragraph is not (Paragraph or Table))
                continue;
            ReadingDocumentView.Format(paragraph, model, index, type, width, Folds);
            if (root != paragraph)
            {
                root.Margin = paragraph.Margin;
                paragraph.Margin = new Thickness(0);
            }
            if (textChanged && ReadingDocumentView.Sized(block))
            {
                // The diagnostic window may have prepended blocks out of order.
                if (sized < 0 || sized >= SizedBlocks.Count || SizedBlocks[sized].Index != index)
                    sized = SizedBlocks.FindIndex(item => item.Index == index);
                var required = ReadingDocumentView.RequiredWidth(paragraph, ReadingPlain.BlockText(block));
                if (sized >= 0)
                    SizedBlocks[sized++] = (index, paragraph, required);
                if (root is BlockUIContainer { Child: ScrollViewer { Content: FlowDocumentScrollViewer child } })
                {
                    child.Width = required;
                    child.Document.PageWidth = child.Document.ColumnWidth = required;
                }
            }
        }
    }

    // Move only blocks that cross the actual width threshold. Keep the
    // paragraph and its marks, and never detach an active selection.
    public void FitBlocks(double column, FlowDocumentScrollViewer? active)
    {
        if (column <= 0)
        {
            return;
        }

        DeferredFit = false;
        HasWideTables = false;
        foreach (var (index, paragraph, width) in SizedBlocks)
        {
            var old = RootAt(index);
            double available = InnerWidth(index, column);
            if (old is BlockUIContainer { Child: SourcePanel panel })
            {
                panel.Fit(available, Type.Size);
                continue;
            }
            var overflow = width > available;
            var table = TableLayout.For(paragraph);
            if (table != null && (overflow || old is BlockUIContainer)) HasWideTables = true;
            if (overflow == (old is BlockUIContainer))
            {
                if (old is BlockUIContainer { Child: ScrollViewer { Content: FlowDocumentScrollViewer inner } }
                    && Math.Abs(inner.Width - width) > .01)
                {
                    // A changed picture or a new column plan can alter the
                    // overflow extent without changing the container type.
                    inner.Width = width;
                    inner.Document.PageWidth = inner.Document.ColumnWidth = width;
                }
                table?.Arrange(paragraph, available);
                continue;
            }

            if (active?.Document == Document && active.Selection is { IsEmpty: false } selection
                && selection.Start.CompareTo(old.ElementEnd) < 0 && selection.End.CompareTo(old.ElementStart) > 0)
            {
                DeferredFit = true;
                continue;
            }

            if (old is BlockUIContainer { Child: ScrollViewer { Content: FlowDocumentScrollViewer viewer } })
            {
                if (viewer == active && viewer.Selection is { IsEmpty: false })
                {
                    DeferredFit = true;
                    continue;
                }
                viewer.Document.Blocks.Remove(paragraph);
                if (ReadingDocumentView.IsFramedCode(paragraph))
                    paragraph.ClearValue(TextElement.BackgroundProperty);
                paragraph.Margin = old.Margin;
                viewer.Document = null;
            }

            // A selected inner paragraph still occupies its narrow local
            // page. Expand the gaps only when it can actually move out.
            table?.Arrange(paragraph, available);
            var next = old.NextBlock;
            Document.Blocks.Remove(old);
            var replacement = overflow ? ReadingDocumentView.Overflow(paragraph, width) : paragraph;
            if (next is null)
            {
                Document.Blocks.Add(replacement);
            }
            else
            {
                Document.Blocks.InsertBefore(next, replacement);
            }
            BlockRoots[index - First] = replacement;
        }
    }
}

internal sealed record InlineResources(IReadOnlyDictionary<string, BitmapSource>? Prepared,
    Func<InlineSpan, ReadingMark, FrameworkElement>? Picture = null,
    HtmlFolds? Folds = null, Func<Disclosure, string, FrameworkElement>? Summary = null,
    Func<ReadingBlock, int, SourcePanel?>? Panel = null,
    Action<Paragraph, Run, string>? Equation = null, bool Preview = false,
    Func<InlineSpan, ReadingMark, FrameworkElement>? PreviewPicture = null);

internal static class ReadingDocumentView
{
    public static BoundReadingView Create(ReadingDocument document, IReadOnlyDictionary<string, BitmapSource>? images) =>
        Build(document, images == null ? null : new(images));

    internal static BoundReadingView Build(ReadingDocument document, InlineResources? images)
    {
        var bound = CreateEmpty();
        AppendTo(bound, document, images, document.Blocks.Count);
        return bound;
    }

    internal static BoundReadingView CreateEmpty()
    {
        var flow = new FlowDocument
        {
            FontFamily = ReadingTheme.BodyFont,
            FontSize = ReadingTheme.BodyFontSize,
            LineHeight = ReadingTheme.BodyLineHeight,
            Background = Brushes.Transparent,
            TextAlignment = TextAlignment.Left,
            PagePadding = new Thickness(
                ReadingTheme.RegularGutter,
                ReadingTheme.TopPadding,
                ReadingTheme.RegularGutter,
                ReadingTheme.BottomPadding),
            ColumnWidth = ReadingTheme.MaxColumnWidth,
            IsHyphenationEnabled = false,
            IsColumnWidthFlexible = false,
        };

        ReadingTheme.Bind(flow);
        return new BoundReadingView { Document = flow };
    }

    internal static Block BuildRoot(BoundReadingView bound, ReadingDocument document,
        InlineResources? images, int index, Block? neighbor = null)
    {
        var block = document.Blocks[index];
        if (block.Html?.Owner is { } group && (images?.Folds?.Hidden(group) ?? group.InitiallyHidden))
            return neighbor?.Tag is Disclosure ? neighbor : new BlockUIContainer(new Border { Height = 0 })
            {
                Tag = group, Margin = new(0), Padding = new(0), LineHeight = 1,
            };
        if (block.Html?.Box != null) bound.HasPanels = true;
        if (block.Kind == ReadingBlockKind.Quote) bound.HasPanels = bound.HasQuotes = true;
        if (block.Kind == ReadingBlockKind.FencedCode && !string.IsNullOrEmpty(block.Language)) bound.HasFences = true;
        if (block.Kind is ReadingBlockKind.FencedCode or ReadingBlockKind.Formula &&
            images?.Panel?.Invoke(block, index) is { } panel)
        {
            var frame = new BlockUIContainer(panel) { Tag = panel.Tag };
            Format(frame, document, index, bound.Type, bound.AvailableWidth, images.Folds);
            bound.SizedBlocks.Add((index, frame, 0));
            return frame;
        }
        if (images?.Preview != true && block.Kind is ReadingBlockKind.FencedCode or ReadingBlockKind.IndentedCode)
            bound.HasPanels = bound.HasCode = true;
        var element = CreateBlock(block, index, images);
        if (element is System.Windows.Documents.Table) bound.HasFlowCells = true;
        Format(element, document, index, bound.Type, bound.AvailableWidth, images?.Folds);
        if (Sized(block))
        {
            bound.SizedBlocks.Add((index, element, RequiredWidth(element, ReadingPlain.BlockText(block))));
        }
        return element;
    }

    internal static void AppendTo(BoundReadingView bound, ReadingDocument document,
        InlineResources? images, int limit)
    {
        bound.Folds = images?.Folds;
        for (var i = bound.Limit; i < limit; i++)
        {
            var previous = bound.BlockRoots.LastOrDefault();
            var element = BuildRoot(bound, document, images, i, previous);
            bound.BlockRoots.Add(element);
            if (element != previous) bound.Document.Blocks.Add(element);
        }
    }

    private static Block CreateBlock(
        ReadingBlock block,
        int index,
        InlineResources? images)
    {
        return block.Kind switch
        {
            ReadingBlockKind.Heading => Heading(block, index, images),
            ReadingBlockKind.Formula or ReadingBlockKind.FencedCode or ReadingBlockKind.IndentedCode or ReadingBlockKind.Html =>
                Code(block, index, embedded: images?.Preview == true),
            ReadingBlockKind.Table => Table(block, index, images),
            ReadingBlockKind.Rule => Rule(index),
            ReadingBlockKind.Quote => Quote(block, index, images),
            ReadingBlockKind.Image => ImageParagraph(block, index, images),
            _ => Body(block, index, images),
        };
    }

    internal static bool Sized(ReadingBlock block) => block.Kind is ReadingBlockKind.FencedCode
        or ReadingBlockKind.IndentedCode or ReadingBlockKind.Html or ReadingBlockKind.Table or ReadingBlockKind.Formula;

    // Collapse adjacent spaces into a single leading margin. It must be the
    // same when a segment starts halfway through the document.
    internal static void Format(Block paragraph, ReadingDocument document, int index,
        ReadingType type, double width, HtmlFolds? folds)
    {
        var block = document.Blocks[index];
        var previous = index == 0 ? null : document.Blocks[index - 1];
        var em = type.Size;
        var gap = .83 * em;
        var indent = 0.0;
        switch (block.Kind)
        {
            case ReadingBlockKind.Heading:
                var level = block.HeadingLevel;
                var size = type.HeadingSize(level, width);
                paragraph.FontSize = size;
                paragraph.LineHeight = size * (level == 1 ? 1.32 : 1.38);
                gap = size * (level switch { 1 => 1.6, 2 => 1.34, _ => 1.46 });
                break;
            case ReadingBlockKind.Quote:
                paragraph.FontSize = .965 * em;
                paragraph.LineHeight = 1.72 * paragraph.FontSize;
                paragraph.Padding = new Thickness(1.06 * paragraph.FontSize, 0, 0, 0);
                gap = 1.04 * paragraph.FontSize;
                break;
            case ReadingBlockKind.ListItem:
                double Advance(string text) => new FormattedText(text, CultureInfo.CurrentUICulture,
                    FlowDirection.LeftToRight, new Typeface(type.Family, FontStyles.Normal,
                        FontWeights.Normal, FontStretches.Normal), em, Brushes.Black, 1)
                    .WidthIncludingTrailingWhitespace;
                var prefix = IsTask(block) ? 1.65 * em : Advance(ListMarker(block));
                if (((Paragraph)paragraph).Inlines.FirstInline is InlineUIContainer { Child: TaskMarker marker })
                {
                    // Markdig leaves the separating space in the next literal.
                    var space = block.Inlines.Count > 1 && block.Inlines[1].Text.StartsWith(' ') ? Advance(" ") : 0;
                    marker.Resize(em, prefix - space);
                }
                indent = em * 1.45 * Math.Max(0, block.ListLevel - 1) + Math.Max(prefix, em * 1.45);
                ((Paragraph)paragraph).TextIndent = block.Continuation ? 0 : -prefix;
                if (previous?.Kind == ReadingBlockKind.ListItem)
                    gap = .26 * em;
                break;
            case ReadingBlockKind.Rule:
                gap = 1.4 * em;
                break;
            case ReadingBlockKind.Table:
                paragraph.FontSize = .88 * em;
                // Compact rows supply their own centered strut. An explicit
                // line height would scale WPF's ascent and bottom-align text.
                paragraph.LineHeight = paragraph is System.Windows.Documents.Table
                    ? paragraph.FontSize * 1.6 : double.NaN;
                break;
            case ReadingBlockKind.Formula:
            case ReadingBlockKind.FencedCode:
            case ReadingBlockKind.IndentedCode:
            case ReadingBlockKind.Html:
                paragraph.FontSize = .88 * em;
                paragraph.LineHeight = paragraph.FontSize * 1.64;
                break;
        }
        if (previous is null)
            gap = 0;
        else if (previous.Kind == ReadingBlockKind.Heading)
            gap = type.HeadingSize(previous.HeadingLevel, width) * (previous.HeadingLevel == 1 ? .54 : .52);
        else if (previous.Kind == ReadingBlockKind.Quote)
            gap = Math.Max(gap, em * .965 * 1.04);
        else if (previous.Kind == ReadingBlockKind.Rule)
            gap = Math.Max(gap, em * 1.4);
        double right = 0, bottom = 0;
        if (block.Html is { } html)
        {
            paragraph.TextAlignment = html.Alignment switch
            {
                CellAlignment.Center => TextAlignment.Center,
                CellAlignment.Right => TextAlignment.Right,
                _ => TextAlignment.Left
            };
            if (html.Owner != null) indent += 1.18 * em;
            if (html.Box is { } box)
            {
                var inset = box.Side + box.Border + box.Padding;
                indent += inset;
                right = inset;
                if (html.First) gap += box.Margin + box.Padding + box.Border;
                else if (previous?.Html?.Box == box) gap = Math.Min(gap, .54 * em);
                if (html.Last || html.Summary is { } group && !(folds?.Expanded(group) ?? group.Open) &&
                    document.Blocks[group.Limit - 1].Html is { Last: true } end && ReferenceEquals(box, end.Box))
                    bottom = box.Margin + box.Padding + box.Border;
            }
        }
        gap += ReadingBlock.ExtraGap(block.ExtraLinesBefore, type.LineHeight);
        paragraph.Margin = new Thickness(indent, gap, right, bottom);
        if (block.Inlines.Any(span => span.Html != null || span.Style.HasFlag(InlineStyle.Code)))
            foreach (var run in TableLayout.Content(paragraph).OfType<Run>())
            {
                if (run.ReadLocalValue(TextElement.FontFamilyProperty) == ReadingTheme.MonoFont)
                    run.FontSize = .88 * em;
                HtmlPaint.Resize(run, block.Kind is ReadingBlockKind.Heading or ReadingBlockKind.Table
                    ? paragraph.FontSize : em);
            }
    }

    private static Paragraph Heading(ReadingBlock block, int index, InlineResources? images)
    {
        var paragraph = Body(block, index, images);
        paragraph.FontWeight = block.HeadingLevel == 1 ? FontWeights.Bold : FontWeight.FromOpenTypeWeight(650);
        (block.HeadingLevel >= 6 ? ReadingTheme.Secondary : ReadingTheme.Heading)
            .Apply(paragraph, TextElement.ForegroundProperty);
        return paragraph;
    }

    private static Paragraph Body(ReadingBlock block, int index, InlineResources? images)
    {
        var paragraph = new Paragraph
        {
            Tag = new ReadingMark(index, 0, ReadingPlain.BlockText(block).Length, block.Kind, false),
        };
        AddInlines(paragraph, block, index, images);
        return paragraph;
    }

    private static Paragraph Quote(ReadingBlock block, int index, InlineResources? images)
    {
        var paragraph = Body(block, index, images);
        ReadingTheme.Secondary.Apply(paragraph, TextElement.ForegroundProperty);
        ReadingTheme.QuoteBar.Apply(paragraph, Block.BorderBrushProperty);
        return paragraph;
    }

    private static Paragraph ImageParagraph(ReadingBlock block, int index, InlineResources? images)
    {
        var paragraph = new Paragraph
        {
            Tag = new ReadingMark(index, 0, ReadingPlain.BlockText(block).Length, block.Kind, true),
        };
        AddInlines(paragraph, block, index, images);
        return paragraph;
    }

    private const int CodeHeaderHeight = 39;

    internal static Paragraph Code(ReadingBlock block, int index, bool embedded = false)
    {
        bool frame = !embedded && block.Kind is ReadingBlockKind.FencedCode or ReadingBlockKind.IndentedCode;
        var literal = block.Literal ?? string.Empty;
        var paragraph = new Paragraph
        {
            FontFamily = ReadingTheme.MonoFont,
            Padding = frame ? new Thickness(17, CodeHeaderHeight, 17, 15) : new Thickness(16, 12, 20, 16),
            Margin = new Thickness(0),
            TextAlignment = TextAlignment.Left,
            Tag = new ReadingMark(index, 0, literal.Length, block.Kind, false),
        };

        if (!frame) ReadingTheme.Soft.Apply(paragraph, TextElement.BackgroundProperty);
        ReadingTheme.Code.Apply(paragraph, TextElement.ForegroundProperty);
        var offset = 0;
        var lines = literal.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0)
            {
                paragraph.Inlines.Add(new LineBreak
                {
                    Tag = new ReadingMark(index, offset, 1, block.Kind, false),
                });
                offset += 1;
            }

            var run = new Run(lines[i])
            {
                Tag = new ReadingMark(index, offset, lines[i].Length, block.Kind, false),
            };
            paragraph.Inlines.Add(run);
            offset += lines[i].Length;
        }

        return paragraph;
    }

    private static Block Table(ReadingBlock block, int index, InlineResources? images)
    {
        if (FlowCells.Needed(block))
        {
            var table = new System.Windows.Documents.Table
            {
                Tag = new ReadingMark(index, 0, ReadingPlain.BlockText(block).Length, block.Kind, false),
                FontFamily = ReadingTheme.BodyFont, Padding = new(0)
            };
            _ = new TableLayout(table, block, index, images);
            return table;
        }
        var paragraph = new Paragraph
        {
            Tag = new ReadingMark(index, 0, ReadingPlain.BlockText(block).Length, block.Kind, false),
        };
        paragraph.FontFamily = ReadingTheme.BodyFont;
        paragraph.LineStackingStrategy = LineStackingStrategy.MaxHeight;
        paragraph.Padding = new Thickness(0);
        if (block.Rows is { Count: > 0 })
            _ = new TableLayout(paragraph, block, index, images);
        else
            AddInlines(paragraph, block, index, images);
        return paragraph;
    }

    internal static double RequiredWidth(Block paragraph, string text)
    {
        if (TableLayout.For(paragraph) is { } table)
            return table.Measure(paragraph);
        var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(paragraph.FontFamily, paragraph.FontStyle, paragraph.FontWeight, paragraph.FontStretch),
            paragraph.FontSize, Brushes.Black, 1);
        foreach (var inline in TableLayout.Content(paragraph))
        {
            if (inline is Run { Tag: ReadingMark mark } run && mark.Length > 0)
            {
                if (run.FontWeight != paragraph.FontWeight)
                {
                    formatted.SetFontWeight(run.FontWeight, mark.Offset, mark.Length);
                }
                if (run.FontSize != paragraph.FontSize)
                {
                    formatted.SetFontSize(run.FontSize, mark.Offset, mark.Length);
                }
            }
        }
        var natural = Math.Ceiling(formatted.WidthIncludingTrailingWhitespace + paragraph.Padding.Left + paragraph.Padding.Right);
        return ValidPage(natural) ? natural : ReadingTheme.MaxColumnWidth;
    }

    internal static bool ValidPage(double width)
    {
        return width is >= 1 and <= 100000 && FlowDocument.PageWidthProperty.IsValidValue(width) &&
            FlowDocument.ColumnWidthProperty.IsValidValue(width);
    }

    internal static bool IsFramedCode(Block block) =>
        block.Tag is ReadingMark { Kind: ReadingBlockKind.FencedCode or ReadingBlockKind.IndentedCode }
        && block.Padding.Top == CodeHeaderHeight;

    internal static Block Overflow(Block inner, double page)
    {
        var margin = inner.Margin;
        inner.Margin = new Thickness(0);
        var host = OverflowViewer(inner, page);
        if (IsFramedCode(inner))
        {
            // The nested document has its own theme scope. Keep its paper
            // bound while scrolling, inside the outer frame and its border.
            ReadingTheme.Soft.Apply(inner, TextElement.BackgroundProperty);
            host.SizeChanged += static (sender, args) =>
            {
                var size = args.NewSize;
                ((ScrollViewer)sender).Clip = new RectangleGeometry(
                    new Rect(1, 1, Math.Max(0, size.Width - 2), Math.Max(0, size.Height - 2)), 7, 7);
            };
        }
        return new BlockUIContainer(host) { Margin = margin, Tag = inner.Tag };
    }

    internal static ScrollViewer OverflowViewer(Block inner, double page)
    {
        var innerDocument = new FlowDocument(inner)
        {
            FontFamily = inner.FontFamily,
            FontSize = inner.FontSize,
            PagePadding = new Thickness(0),
            PageWidth = page,
            ColumnWidth = page,
            IsColumnWidthFlexible = false,
            TextAlignment = TextAlignment.Left,
            Background = Brushes.Transparent,
        };
        ReadingTheme.Bind(innerDocument);
        var viewer = new FlowDocumentScrollViewer
        {
            Background = Brushes.Transparent,
            IsToolBarVisible = false,
            FocusVisualStyle = null,
            ContextMenu = null,
            IsSelectionEnabled = true,
            IsInactiveSelectionHighlightEnabled = true,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            Width = page,
            Document = innerDocument,
        };
        viewer.SetResourceReference(FlowDocumentScrollViewer.SelectionBrushProperty, "SelectionBrush");
        viewer.SelectionOpacity = .36;
        // Focus, a projected selection and collapsing the old caret can each post
        // a separate MakeVisible. Stop them before the *horizontal* ScrollViewer
        // queues a move. Handling the request on the outer reader is too late.
        viewer.RequestBringIntoView += KeepWideOffset;
        var host = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            FocusVisualStyle = null,
            Focusable = false,
            Content = viewer,
            Tag = inner.Tag,
        };
        if (Application.Current?.TryFindResource("WideBar") is Style bar)
            host.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = bar;
        return host;
    }

    private static void KeepWideOffset(object sender, RequestBringIntoViewEventArgs e)
    {
        var text = (FlowDocumentScrollViewer)sender;
        // Native keyboard caret movement may still reveal its own rectangle.
        // Wheel, thumb and find all address the scroll client directly.
        if (e.TargetObject == text || !text.IsKeyboardFocusWithin || text.SelectionOpacity == 0 ||
            InputManager.Current.MostRecentInputDevice is MouseDevice)
            e.Handled = true;
    }

    private static Paragraph Rule(int index)
    {
        var rule = new Paragraph
        {
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(0),
            FontSize = 1,
            LineHeight = 1,
            Tag = new ReadingMark(index, 0, 0, ReadingBlockKind.Rule, false),
        };
        ReadingTheme.Rule.Apply(rule, Block.BorderBrushProperty);
        return rule;
    }

    // Change only the glyph. Source offsets, plain copy and search keep
    // the same two UTF-16 units for both Markdown and HTML bullets.
    private static string ListMarker(ReadingBlock block) =>
        block is { ListLevel: > 1, ListPrefix: "• " } ? "◦ " : block.ListPrefix ?? "";

    private static bool IsTask(ReadingBlock block) =>
        block.Kind == ReadingBlockKind.ListItem && block.ListPrefix is "☑ " or "☐ ";

    private static void AddInlines(Paragraph paragraph, ReadingBlock block, int index, InlineResources? images)
    {
        if (block.Html?.Summary is { } group && images?.Summary is { } summary)
        {
            paragraph.Inlines.Add(new InlineUIContainer(summary(group, ReadingPlain.BlockText(block)))
            {
                BaselineAlignment = BaselineAlignment.Center,
                Tag = new ReadingMark(index, 0, 0, block.Kind, false)
            });
            paragraph.FontWeight = FontWeights.SemiBold;
        }
        var offset = 0;
        foreach (var span in block.Inlines)
        {
            if (offset == 0 && !block.Continuation && IsTask(block) && span.Text is "☑" or "☐")
            {
                var mark = new ReadingMark(index, 0, 1, block.Kind, true);
                paragraph.Inlines.Add(new InlineUIContainer(new TaskMarker(span.Text == "☑", mark))
                {
                    BaselineAlignment = BaselineAlignment.Center, Tag = mark,
                });
                offset++;
                continue;
            }
            var displayed = offset == 0 && !block.Continuation && block.ListLevel > 1 && span.Text == "• " && span.Text == block.ListPrefix
                ? span with { Text = ListMarker(block) } : span;
            var inline = CreateInline(displayed, index, offset, block.Kind, images);
            paragraph.Inlines.Add(inline);
            if (images?.Equation != null && inline is Run run && FormulaMarkup.Source(span) is { } source)
                images.Equation(paragraph, run, source);
            offset += span.Text.Length;
        }
    }

    internal static Inline CreateInline(InlineSpan span, int index, int offset, ReadingBlockKind kind,
        InlineResources? images)
    {
        // Preview may resolve pictures but never activates document links.
        if (images?.Preview == true && span.Link != null) span = span with { Link = null };
        if (!string.IsNullOrEmpty(span.ImageUrl))
            return CreateImageInline(span, index, offset, kind, images);
        var mark = new ReadingMark(index, offset, span.Text.Length, kind, false, span.Link);
        if (span.Text == "\n")
            return new LineBreak { Tag = mark };
        var run = new Run(span.Text) { Tag = mark };
        ApplyStyle(run, span.Style);
        DecorateLink(run, span.Link);
        if (span.Html != null) HtmlPaint.Bind(run, span);
        return run;
    }

    private static Inline DecorateLink(Inline value, string? link)
    {
        // Preserve one WPF text container and native drag selection, including
        // links with multiple marked-up runs and links inside tables.
        if (string.IsNullOrEmpty(link)) return value;
        value.Cursor = Cursors.Hand;
        value.ForceCursor = true;
        value.Focusable = true;
        value.ToolTip = link;
        if (value is Run text) ReadingTheme.Link.Apply(text, TextElement.ForegroundProperty);
        return value;
    }

    private static Inline CreateImageInline(
        InlineSpan span,
        int index,
        int offset,
        ReadingBlockKind kind,
        InlineResources? images)
    {
        var mark = new ReadingMark(index, offset, span.Text.Length, kind, true, span.Link);
        // A preview must never inherit the reader's directory grants or its image cache.
        if ((images?.Preview == true ? images.PreviewPicture : images?.Picture) is { } create)
        {
            var slot = create(span, mark);
            var inline = new InlineUIContainer(slot)
            {
                BaselineAlignment = BaselineAlignment.Bottom, Tag = mark
            };
            return DecorateLink(inline, span.Link);
        }
        var alt = new Run(span.Text)
        {
            FontSize = 14,
            Tag = mark,
        };

        if (images?.Preview == true || images?.Prepared == null ||
            span.ImageUrl is null || !images.Prepared.TryGetValue(span.ImageUrl, out var bitmap))
        {
            ReadingTheme.Secondary.Apply(alt, TextElement.ForegroundProperty);
            return DecorateLink(alt, span.Link);
        }

        var image = new Image
        {
            Source = bitmap,
            Stretch = Stretch.Uniform,
            MaxWidth = ReadingTheme.MaxColumnWidth,
            MaxHeight = 720,
            SnapsToDevicePixels = true,
            Tag = mark,
            ToolTip = span.Text,
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var container = new InlineUIContainer(image)
        {
            BaselineAlignment = BaselineAlignment.Bottom,
            Tag = mark,
        };
        if (span.Link != null) image.Cursor = Cursors.Hand;
        return DecorateLink(container, span.Link);
    }

    private static void ApplyStyle(Run run, InlineStyle style)
    {
        if (style.HasFlag(InlineStyle.Strong))
        {
            run.FontWeight = FontWeight.FromOpenTypeWeight(650);
            ReadingTheme.Heading.Apply(run, TextElement.ForegroundProperty);
        }

        if (style.HasFlag(InlineStyle.Emphasis))
        {
            run.FontStyle = FontStyles.Italic;
        }

        if (style.HasFlag(InlineStyle.Strikethrough))
        {
            run.TextDecorations = TextDecorations.Strikethrough;
            ReadingTheme.Secondary.Apply(run, TextElement.ForegroundProperty);
        }

        if (style.HasFlag(InlineStyle.Code))
        {
            run.FontFamily = ReadingTheme.MonoFont;
            run.FontSize = ReadingTheme.BodyFontSize * .88;
            ReadingTheme.Soft.Apply(run, TextElement.BackgroundProperty);
        }
    }
}

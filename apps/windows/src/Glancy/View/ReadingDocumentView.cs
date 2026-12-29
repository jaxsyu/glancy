using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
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
    public List<(int Index, Paragraph Text, double Width)> SizedBlocks { get; } = new();
    public bool DeferredFit { get; private set; }

    // Move only blocks that cross the actual width threshold. Keep the
    // paragraph and its marks, and never detach an active selection.
    public void FitBlocks(double column, FlowDocumentScrollViewer? active)
    {
        if (column <= 0)
        {
            return;
        }

        DeferredFit = false;
        foreach (var (index, paragraph, width) in SizedBlocks)
        {
            var old = RootAt(index);
            var overflow = width > column;
            if (overflow == (old is BlockUIContainer))
            {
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
                paragraph.Margin = old.Margin;
                viewer.Document = null;
            }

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

internal static class ReadingDocumentView
{
    public static BoundReadingView Create(ReadingDocument document, IReadOnlyDictionary<string, BitmapSource>? images)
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

    internal static Paragraph BuildRoot(BoundReadingView bound, ReadingDocument document,
        IReadOnlyDictionary<string, BitmapSource>? images, int index)
    {
        var block = document.Blocks[index];
        var element = CreateBlock(block, index, first: index == 0, images);
        if (index > 0 && block.Kind == ReadingBlockKind.Paragraph
            && document.Blocks[index - 1].Kind == ReadingBlockKind.Heading)
        {
            // The heading already specifies its own trailing space.
            element.Margin = new Thickness(0);
        }
        if (block.Kind is ReadingBlockKind.FencedCode or ReadingBlockKind.IndentedCode
            or ReadingBlockKind.Html or ReadingBlockKind.Table)
        {
            bound.SizedBlocks.Add((index, element, RequiredWidth(element, ReadingPlain.BlockText(block))));
        }
        return element;
    }

    internal static void AppendTo(BoundReadingView bound, ReadingDocument document,
        IReadOnlyDictionary<string, BitmapSource>? images, int limit)
    {
        for (var i = bound.Limit; i < limit; i++)
        {
            var element = BuildRoot(bound, document, images, i);
            bound.BlockRoots.Add(element);
            bound.Document.Blocks.Add(element);
        }
    }

    private static Paragraph CreateBlock(
        ReadingBlock block,
        int index,
        bool first,
        IReadOnlyDictionary<string, BitmapSource>? images)
    {
        return block.Kind switch
        {
            ReadingBlockKind.Heading => Heading(block, index, first),
            ReadingBlockKind.FencedCode or ReadingBlockKind.IndentedCode or ReadingBlockKind.Html =>
                Code(block, index, first),
            ReadingBlockKind.Table => Table(block, index, first),
            ReadingBlockKind.Rule => Rule(index, first),
            ReadingBlockKind.Quote => Quote(block, index, first),
            ReadingBlockKind.ListItem => ListItem(block, index, first),
            ReadingBlockKind.Image => ImageParagraph(block, index, first, images),
            _ => Body(block, index, first, images),
        };
    }

    private static Paragraph Heading(ReadingBlock block, int index, bool first)
    {
        var level = Math.Clamp(block.HeadingLevel, 1, 6);
        var paragraph = new Paragraph
        {
            FontFamily = ReadingTheme.HeadingFont,
            FontSize = ReadingTheme.HeadingSize(level),
            FontWeight = level == 1 ? FontWeights.Bold : FontWeights.SemiBold,
            LineHeight = ReadingTheme.HeadingLineHeight(level),
            Margin = ReadingTheme.HeadingMargin(level, first),
            Tag = new ReadingMark(index, 0, ReadingPlain.BlockText(block).Length, block.Kind, false),
        };
        (level >= 6 ? ReadingTheme.Secondary : ReadingTheme.Heading).Apply(paragraph, TextElement.ForegroundProperty);
        AddInlines(paragraph, block, index, images: null);
        return paragraph;
    }

    private static Paragraph Body(ReadingBlock block, int index, bool first, IReadOnlyDictionary<string, BitmapSource>? images)
    {
        var paragraph = new Paragraph
        {
            Margin = new Thickness(0, first ? 0 : ReadingTheme.ParagraphSpace, 0, 0),
            LineHeight = ReadingTheme.BodyLineHeight,
            Tag = new ReadingMark(index, 0, ReadingPlain.BlockText(block).Length, block.Kind, false),
        };
        AddInlines(paragraph, block, index, images);
        return paragraph;
    }

    private static Paragraph Quote(ReadingBlock block, int index, bool first)
    {
        var paragraph = Body(block, index, first, null);
        ReadingTheme.Secondary.Apply(paragraph, TextElement.ForegroundProperty);
        ReadingTheme.QuoteBar.Apply(paragraph, Block.BorderBrushProperty);
        paragraph.BorderThickness = new Thickness(3, 0, 0, 0);
        paragraph.Padding = new Thickness(16, 0, 0, 0);
        paragraph.Margin = new Thickness(0, first ? 0 : 18, 0, 18);
        return paragraph;
    }

    private static Paragraph ListItem(ReadingBlock block, int index, bool first)
    {
        var indent = 8 + (Math.Max(1, block.ListLevel) * 18);
        var paragraph = Body(block, index, first, null);
        paragraph.Margin = new Thickness(indent, first ? 0 : 5, 0, 0);
        return paragraph;
    }

    private static Paragraph ImageParagraph(ReadingBlock block, int index, bool first, IReadOnlyDictionary<string, BitmapSource>? images)
    {
        var paragraph = new Paragraph
        {
            Margin = new Thickness(0, first ? 0 : 16, 0, 0),
            LineHeight = ReadingTheme.BodyLineHeight,
            Tag = new ReadingMark(index, 0, ReadingPlain.BlockText(block).Length, block.Kind, true),
        };
        AddInlines(paragraph, block, index, images);
        return paragraph;
    }

    private static Paragraph Code(ReadingBlock block, int index, bool first)
    {
        var literal = block.Literal ?? string.Empty;
        var paragraph = new Paragraph
        {
            FontFamily = ReadingTheme.MonoFont,
            FontSize = 14.5,
            LineHeight = 23.93,
            Padding = new Thickness(16, 12, 20, 16),
            Margin = new Thickness(0),
            TextAlignment = TextAlignment.Left,
            Tag = new ReadingMark(index, 0, literal.Length, block.Kind, false),
        };

        ReadingTheme.Soft.Apply(paragraph, TextElement.BackgroundProperty);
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

        paragraph.Margin = new Thickness(0, first ? 0 : 16, 0, 0);
        return paragraph;
    }

    private static Paragraph Table(ReadingBlock block, int index, bool first)
    {
        var literal = ReadingPlain.BlockText(block);
        var paragraph = new Paragraph
        {
            FontFamily = ReadingTheme.MonoFont,
            FontSize = 15,
            LineHeight = 23.25,
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0),
            Tag = new ReadingMark(index, 0, literal.Length, block.Kind, false),
        };
        AddInlines(paragraph, block, index, images: null);
        // Style the existing first row, including tab runs. Keep every mark,
        // separator and paragraph in its original text container.
        foreach (Inline inline in paragraph.Inlines)
        {
            if (inline is LineBreak)
                break;
            ReadingTheme.Soft.Apply(inline, TextElement.BackgroundProperty);
        }
        paragraph.Margin = new Thickness(0, first ? 0 : 15, 0, 0);
        return paragraph;
    }

    private static double RequiredWidth(Paragraph paragraph, string text)
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(paragraph.FontFamily, paragraph.FontStyle, paragraph.FontWeight, paragraph.FontStretch),
            paragraph.FontSize, Brushes.Black, 1);
        foreach (var inline in paragraph.Inlines)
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
        return Math.Ceiling(formatted.WidthIncludingTrailingWhitespace + paragraph.Padding.Left + paragraph.Padding.Right);
    }

    internal static Block Overflow(Paragraph inner, double page)
    {
        var margin = inner.Margin;
        inner.Margin = new Thickness(0);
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
            IsSelectionEnabled = true,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            Width = page,
            Document = innerDocument,
        };
        var host = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = viewer,
            Tag = inner.Tag,
        };
        return new BlockUIContainer(host)
        {
            Margin = margin,
            Tag = inner.Tag,
        };
    }

    private static Paragraph Rule(int index, bool first)
    {
        var rule = new Paragraph
        {
            BorderThickness = new Thickness(0, 0, 0, 1),
            Margin = new Thickness(0, first ? 0 : 24, 0, 24),
            Padding = new Thickness(0),
            FontSize = 1,
            LineHeight = 1,
            Tag = new ReadingMark(index, 0, 0, ReadingBlockKind.Rule, false),
        };
        ReadingTheme.Rule.Apply(rule, Block.BorderBrushProperty);
        return rule;
    }

    private static void AddInlines(Paragraph paragraph, ReadingBlock block, int index, IReadOnlyDictionary<string, BitmapSource>? images)
    {
        var offset = 0;
        foreach (var span in block.Inlines)
        {
            if (span.Text == "\n")
            {
                var br = new LineBreak
                {
                    Tag = new ReadingMark(index, offset, 1, block.Kind, false),
                };
                paragraph.Inlines.Add(br);
                offset += 1;
                continue;
            }

            if (!string.IsNullOrEmpty(span.ImageUrl))
            {
                paragraph.Inlines.Add(CreateImageInline(span, index, offset, block.Kind, images));
                offset += span.Text.Length;
                continue;
            }

            var run = new Run(span.Text)
            {
                Tag = new ReadingMark(index, offset, span.Text.Length, block.Kind, false),
            };
            ApplyStyle(run, span.Style);
            paragraph.Inlines.Add(run);
            offset += span.Text.Length;
        }
    }

    private static Inline CreateImageInline(
        InlineSpan span,
        int index,
        int offset,
        ReadingBlockKind kind,
        IReadOnlyDictionary<string, BitmapSource>? images)
    {
        var mark = new ReadingMark(index, offset, span.Text.Length, kind, true);
        var alt = new Run(span.Text)
        {
            FontSize = 14,
            Tag = mark,
        };

        if (images is null || span.ImageUrl is null || !images.TryGetValue(span.ImageUrl, out var bitmap))
        {
            ReadingTheme.Secondary.Apply(alt, TextElement.ForegroundProperty);
            return alt;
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
        return container;
    }

    private static void ApplyStyle(Run run, InlineStyle style)
    {
        if (style.HasFlag(InlineStyle.Strong))
        {
            run.FontWeight = FontWeights.SemiBold;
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
            run.FontSize = 15.13;
            ReadingTheme.InlineCode.Apply(run, TextElement.BackgroundProperty);
        }
    }
}

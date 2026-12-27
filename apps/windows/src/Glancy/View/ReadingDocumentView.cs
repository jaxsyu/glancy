using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Glancy.Files;
using Glancy.Reading;

namespace Glancy.View;

internal sealed class BoundReadingView
{
    public required FlowDocument Document { get; init; }
    public required IReadOnlyList<TextElement> BlockRoots { get; init; }
}

internal static class ReadingDocumentView
{
    public static BoundReadingView Create(ReadingDocument document, string? documentPath)
    {
        var flow = new FlowDocument
        {
            FontFamily = ReadingTheme.BodyFont,
            FontSize = ReadingTheme.BodyFontSize,
            LineHeight = ReadingTheme.BodyLineHeight,
            Foreground = new SolidColorBrush(ReadingTheme.Body),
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

        var roots = new List<TextElement>(document.Blocks.Count);
        if (document.Blocks.Count == 0)
        {
            return new BoundReadingView { Document = flow, BlockRoots = roots };
        }

        var column = ReadingTheme.MaxColumnWidth;
        for (var i = 0; i < document.Blocks.Count; i++)
        {
            var element = CreateBlock(document.Blocks[i], i, first: i == 0, documentPath, column);
            roots.Add(element);
            flow.Blocks.Add(element);
        }

        return new BoundReadingView { Document = flow, BlockRoots = roots };
    }

    public static void ApplyViewport(FlowDocument document, double viewportWidth) =>
        ViewportLayout.TryApply(document, viewportWidth);

    private static Block CreateBlock(
        ReadingBlock block,
        int index,
        bool first,
        string? documentPath,
        double column)
    {
        return block.Kind switch
        {
            ReadingBlockKind.Heading => Heading(block, index, first),
            ReadingBlockKind.FencedCode or ReadingBlockKind.IndentedCode or ReadingBlockKind.Html =>
                Code(block, index, first, column),
            ReadingBlockKind.Table => Table(block, index, first, column),
            ReadingBlockKind.Rule => Rule(index, first),
            ReadingBlockKind.Quote => Quote(block, index, first),
            ReadingBlockKind.ListItem => ListItem(block, index, first),
            ReadingBlockKind.Image => ImageParagraph(block, index, first, documentPath),
            _ => Body(block, index, first, documentPath),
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
            Foreground = new SolidColorBrush(level >= 6 ? ReadingTheme.Secondary : ReadingTheme.Heading),
            LineHeight = ReadingTheme.HeadingLineHeight(level),
            Margin = ReadingTheme.HeadingMargin(level, first),
            Tag = new ReadingMark(index, 0, ReadingPlain.BlockText(block).Length, block.Kind, false),
        };
        AddInlines(paragraph, block, index, documentPath: null);
        return paragraph;
    }

    private static Paragraph Body(ReadingBlock block, int index, bool first, string? documentPath)
    {
        var paragraph = new Paragraph
        {
            Margin = new Thickness(0, first ? 0 : ReadingTheme.ParagraphSpace, 0, 0),
            LineHeight = ReadingTheme.BodyLineHeight,
            Tag = new ReadingMark(index, 0, ReadingPlain.BlockText(block).Length, block.Kind, false),
        };
        AddInlines(paragraph, block, index, documentPath);
        return paragraph;
    }

    private static Paragraph Quote(ReadingBlock block, int index, bool first)
    {
        var paragraph = Body(block, index, first, null);
        paragraph.Foreground = new SolidColorBrush(ReadingTheme.Secondary);
        paragraph.BorderBrush = new SolidColorBrush(ReadingTheme.QuoteBar);
        paragraph.BorderThickness = new Thickness(3, 0, 0, 0);
        paragraph.Padding = new Thickness(16, 0, 0, 0);
        paragraph.Margin = new Thickness(0, first ? 0 : 18, 0, 0);
        return paragraph;
    }

    private static Paragraph ListItem(ReadingBlock block, int index, bool first)
    {
        var indent = 8 + (Math.Max(1, block.ListLevel) * 18);
        var paragraph = Body(block, index, first, null);
        paragraph.Margin = new Thickness(indent, first ? 0 : 5, 0, 0);
        return paragraph;
    }

    private static Paragraph ImageParagraph(ReadingBlock block, int index, bool first, string? documentPath)
    {
        var paragraph = new Paragraph
        {
            Margin = new Thickness(0, first ? 0 : 16, 0, 0),
            LineHeight = ReadingTheme.BodyLineHeight,
            Tag = new ReadingMark(index, 0, ReadingPlain.BlockText(block).Length, block.Kind, true),
        };
        AddInlines(paragraph, block, index, documentPath);
        return paragraph;
    }

    private static Block Code(ReadingBlock block, int index, bool first, double column)
    {
        var literal = block.Literal ?? string.Empty;
        var paragraph = new Paragraph
        {
            FontFamily = ReadingTheme.MonoFont,
            FontSize = 14.5,
            LineHeight = 23.93,
            Background = new SolidColorBrush(ReadingTheme.CodeBackground),
            Padding = new Thickness(16, 12, 20, 16),
            Margin = new Thickness(0),
            TextAlignment = TextAlignment.Left,
            Tag = new ReadingMark(index, 0, literal.Length, block.Kind, false),
        };

        var offset = 0;
        var lines = literal.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0)
            {
                paragraph.Inlines.Add(new LineBreak());
                offset += 1;
            }

            var run = new Run(lines[i])
            {
                Tag = new ReadingMark(index, offset, lines[i].Length, block.Kind, false),
            };
            paragraph.Inlines.Add(run);
            offset += lines[i].Length;
        }

        var widest = lines.Length == 0 ? 0 : lines.Max(line => line.Length);
        if (NeedsOverflow(widest, column, 8.6))
        {
            return Overflow(paragraph, index, first, block.Kind, literal.Length, widest, 8.6);
        }

        paragraph.Margin = new Thickness(0, first ? 0 : 16, 0, 0);
        return paragraph;
    }

    private static Block Table(ReadingBlock block, int index, bool first, double column)
    {
        var literal = ReadingPlain.BlockText(block);
        var paragraph = new Paragraph
        {
            FontFamily = ReadingTheme.MonoFont,
            FontSize = 15,
            LineHeight = 23.25,
            Background = new SolidColorBrush(ReadingTheme.CodeBackground),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0),
            Tag = new ReadingMark(index, 0, literal.Length, block.Kind, false),
        };
        AddInlines(paragraph, block, index, documentPath: null);
        var rows = literal.Split('\n');
        var widest = rows.Length == 0 ? 0 : rows.Max(row => row.Length);
        var columns = rows.Length == 0 ? 0 : rows.Max(row => row.Count(ch => ch == '\t') + 1);
        if (columns >= 4 || NeedsOverflow(widest, column, 8.2))
        {
            return Overflow(paragraph, index, first, block.Kind, literal.Length, Math.Max(widest, columns * 12), 8.2);
        }

        paragraph.Margin = new Thickness(0, first ? 0 : 15, 0, 0);
        return paragraph;
    }

    private static Block Overflow(Paragraph inner, int index, bool first, ReadingBlockKind kind, int length, int widest, double em)
    {
        inner.TextAlignment = TextAlignment.Left;
        var page = Math.Max(ReadingTheme.MaxColumnWidth, (widest * em) + 48);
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
        var viewer = new FlowDocumentScrollViewer
        {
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
            Margin = new Thickness(0, first ? 0 : 15, 0, 0),
            Tag = new ReadingMark(index, 0, length, kind, false),
        };
        return new BlockUIContainer(host)
        {
            Margin = new Thickness(0, first ? 0 : 15, 0, 0),
            Tag = new ReadingMark(index, 0, length, kind, false),
        };
    }

    private static Paragraph Rule(int index, bool first)
    {
        return new Paragraph
        {
            BorderBrush = new SolidColorBrush(ReadingTheme.Rule),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Margin = new Thickness(0, first ? 0 : 24, 0, 24),
            Padding = new Thickness(0),
            FontSize = 1,
            LineHeight = 1,
            Tag = new ReadingMark(index, 0, 0, ReadingBlockKind.Rule, false),
        };
    }

    private static void AddInlines(Paragraph paragraph, ReadingBlock block, int index, string? documentPath)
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
                paragraph.Inlines.Add(CreateImageInline(span, index, offset, block.Kind, documentPath));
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
        string? documentPath)
    {
        var mark = new ReadingMark(index, offset, span.Text.Length, kind, true);
        var alt = new Run(span.Text)
        {
            Foreground = new SolidColorBrush(ReadingTheme.Secondary),
            FontSize = 14,
            Tag = mark,
        };

        if (documentPath is null
            || LocalImage.TryResolve(documentPath, span.ImageUrl, out var resolved) != LocalImageStatus.Ready
            || LocalImage.TryReadPng(resolved, out var bytes) != LocalImageStatus.Ready
            || !TryDecodePng(bytes, out var bitmap))
        {
            alt.Text = string.IsNullOrEmpty(span.Text) ? "[图片]" : span.Text;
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

    private static bool TryDecodePng(byte[] bytes, out BitmapImage bitmap)
    {
        bitmap = null!;
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            image.StreamSource = stream;
            image.EndInit();
            if (image.PixelWidth > LocalImage.MaxDecodeWidth)
            {
                stream.Position = 0;
                var scaled = new BitmapImage();
                scaled.BeginInit();
                scaled.CacheOption = BitmapCacheOption.OnLoad;
                scaled.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                scaled.StreamSource = stream;
                scaled.DecodePixelWidth = LocalImage.MaxDecodeWidth;
                scaled.EndInit();
                scaled.Freeze();
                bitmap = scaled;
                return true;
            }
            image.Freeze();
            bitmap = image;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or InvalidOperationException)
        {
            return false;
        }
    }

    private static bool NeedsOverflow(int widestChars, double column, double em) =>
        widestChars * em > column - 24;

    private static void ApplyStyle(Run run, InlineStyle style)
    {
        if (style.HasFlag(InlineStyle.Strong))
        {
            run.FontWeight = FontWeights.SemiBold;
            run.Foreground = new SolidColorBrush(ReadingTheme.Heading);
        }

        if (style.HasFlag(InlineStyle.Emphasis))
        {
            run.FontStyle = FontStyles.Italic;
        }

        if (style.HasFlag(InlineStyle.Strikethrough))
        {
            run.TextDecorations = TextDecorations.Strikethrough;
            run.Foreground = new SolidColorBrush(ReadingTheme.Secondary);
        }

        if (style.HasFlag(InlineStyle.Code))
        {
            run.FontFamily = ReadingTheme.MonoFont;
            run.FontSize = 15.13;
            run.Background = new SolidColorBrush(ReadingTheme.InlineCodeBackground);
        }
    }
}

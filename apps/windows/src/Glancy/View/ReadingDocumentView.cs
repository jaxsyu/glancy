using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using Glancy.Reading;

namespace Glancy.View;

internal static class ReadingDocumentView
{
    public static FlowDocument Create(ReadingDocument document)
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

        if (document.Blocks.Count == 0)
        {
            return flow;
        }

        for (var i = 0; i < document.Blocks.Count; i++)
        {
            flow.Blocks.Add(CreateBlock(document.Blocks[i], first: i == 0));
        }

        return flow;
    }

    public static void ApplyViewport(FlowDocument document, double viewportWidth)
    {
        var metrics = ReadingTheme.ColumnMetrics(viewportWidth);
        document.PageWidth = viewportWidth;
        document.ColumnWidth = metrics.Column;
        document.PagePadding = new Thickness(
            metrics.Left,
            ReadingTheme.TopPadding,
            metrics.Right,
            ReadingTheme.BottomPadding);
    }

    private static Block CreateBlock(ReadingBlock block, bool first)
    {
        return block.Kind switch
        {
            ReadingBlockKind.Heading => Heading(block, first),
            ReadingBlockKind.FencedCode or ReadingBlockKind.IndentedCode or ReadingBlockKind.Html => Code(block, first),
            ReadingBlockKind.Table => Table(block, first),
            ReadingBlockKind.Rule => Rule(first),
            ReadingBlockKind.Quote => Quote(block, first),
            ReadingBlockKind.ListItem => ListItem(block, first),
            _ => Body(block, first),
        };
    }

    private static Paragraph Heading(ReadingBlock block, bool first)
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
        };
        AddInlines(paragraph, block.Inlines);
        return paragraph;
    }

    private static Paragraph Body(ReadingBlock block, bool first)
    {
        var paragraph = new Paragraph
        {
            Margin = new Thickness(0, first ? 0 : ReadingTheme.ParagraphSpace, 0, 0),
            LineHeight = ReadingTheme.BodyLineHeight,
        };
        AddInlines(paragraph, block.Inlines);
        return paragraph;
    }

    private static Paragraph Quote(ReadingBlock block, bool first)
    {
        var paragraph = Body(block, first);
        paragraph.Foreground = new SolidColorBrush(ReadingTheme.Secondary);
        paragraph.BorderBrush = new SolidColorBrush(ReadingTheme.QuoteBar);
        paragraph.BorderThickness = new Thickness(3, 0, 0, 0);
        paragraph.Padding = new Thickness(16, 0, 0, 0);
        paragraph.Margin = new Thickness(0, first ? 0 : 18, 0, 0);
        return paragraph;
    }

    private static Paragraph ListItem(ReadingBlock block, bool first)
    {
        var indent = 8 + (Math.Max(1, block.ListLevel) * 18);
        var paragraph = Body(block, first);
        paragraph.Margin = new Thickness(indent, first ? 0 : 5, 0, 0);
        return paragraph;
    }

    private static Paragraph Code(ReadingBlock block, bool first)
    {
        var paragraph = new Paragraph
        {
            FontFamily = ReadingTheme.MonoFont,
            FontSize = 14.5,
            LineHeight = 23.93,
            Background = new SolidColorBrush(ReadingTheme.CodeBackground),
            Padding = new Thickness(16, 12, 20, 16),
            Margin = new Thickness(0, first ? 0 : 16, 0, 0),
            TextAlignment = TextAlignment.Left,
        };

        var literal = block.Literal ?? string.Empty;
        var lines = literal.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0)
            {
                paragraph.Inlines.Add(new LineBreak());
            }

            paragraph.Inlines.Add(new Run(lines[i]));
        }

        return paragraph;
    }

    private static Paragraph Table(ReadingBlock block, bool first)
    {
        var paragraph = new Paragraph
        {
            FontFamily = ReadingTheme.MonoFont,
            FontSize = 15,
            LineHeight = 23.25,
            Background = new SolidColorBrush(ReadingTheme.CodeBackground),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, first ? 0 : 15, 0, 0),
        };
        AddInlines(paragraph, block.Inlines);
        return paragraph;
    }

    private static Paragraph Rule(bool first)
    {
        return new Paragraph
        {
            BorderBrush = new SolidColorBrush(ReadingTheme.Rule),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Margin = new Thickness(0, first ? 0 : 24, 0, 24),
            Padding = new Thickness(0),
            FontSize = 1,
            LineHeight = 1,
        };
    }

    private static void AddInlines(Paragraph paragraph, IReadOnlyList<InlineSpan> spans)
    {
        foreach (var span in spans)
        {
            if (span.Text == "\n")
            {
                paragraph.Inlines.Add(new LineBreak());
                continue;
            }

            var run = new Run(span.Text);
            if (span.Style.HasFlag(InlineStyle.Strong))
            {
                run.FontWeight = FontWeights.SemiBold;
                run.Foreground = new SolidColorBrush(ReadingTheme.Heading);
            }

            if (span.Style.HasFlag(InlineStyle.Emphasis))
            {
                run.FontStyle = FontStyles.Italic;
            }

            if (span.Style.HasFlag(InlineStyle.Strikethrough))
            {
                run.TextDecorations = TextDecorations.Strikethrough;
                run.Foreground = new SolidColorBrush(ReadingTheme.Secondary);
            }

            if (span.Style.HasFlag(InlineStyle.Code))
            {
                run.FontFamily = ReadingTheme.MonoFont;
                run.FontSize = 15.13;
                run.Background = new SolidColorBrush(ReadingTheme.InlineCodeBackground);
            }

            paragraph.Inlines.Add(run);
        }
    }
}

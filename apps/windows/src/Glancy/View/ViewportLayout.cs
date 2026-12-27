using System.Windows.Documents;

namespace Glancy.View;

internal static class ViewportLayout
{
    public static double CappedReaderWidth(double hostWidth)
    {
        if (hostWidth <= 0)
        {
            return 0;
        }

        var cap = ReadingTheme.MaxColumnWidth + (2 * ReadingTheme.RegularGutter);
        return hostWidth > cap ? cap : hostWidth;
    }

    public static bool TryApply(FlowDocument document, double readerWidth)
    {
        if (readerWidth <= 0)
        {
            return false;
        }

        var metrics = ReadingTheme.ColumnMetrics(readerWidth);
        var padding = new System.Windows.Thickness(
            metrics.Left,
            ReadingTheme.TopPadding,
            metrics.Right,
            ReadingTheme.BottomPadding);
        var changed = !Near(document.PageWidth, readerWidth)
            || !Near(document.ColumnWidth, metrics.Column)
            || !Near(document.PagePadding.Left, padding.Left)
            || !Near(document.PagePadding.Right, padding.Right);
        if (!changed)
        {
            return false;
        }

        document.PageWidth = readerWidth;
        document.ColumnWidth = metrics.Column;
        document.PagePadding = padding;
        return true;
    }

    private static bool Near(double a, double b) => Math.Abs(a - b) < 0.5;
}

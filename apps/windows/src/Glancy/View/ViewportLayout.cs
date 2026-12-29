using System.Windows;
using System.Windows.Documents;

namespace Glancy.View;

internal static class ViewportLayout
{
    // Only the text presenter is capped. The scroll host spans both margins.
    public static double CappedReaderWidth(double hostWidth, double maxColumn = ReadingTheme.MaxColumnWidth) =>
        Math.Clamp(hostWidth, 0, Math.Max(600, maxColumn + 2 * ReadingTheme.RegularGutter));

    public static bool TryApply(FlowDocument document, double readerWidth,
        double maxColumn = ReadingTheme.MaxColumnWidth)
    {
        if (!(readerWidth > 0))
            return false;

        var metrics = ReadingTheme.ColumnMetrics(readerWidth, maxColumn);
        if (metrics.Column < 1)
            return false;
        var padding = new Thickness(metrics.Left, ReadingTheme.Top(readerWidth),
            metrics.Right, ReadingTheme.BottomPadding);
        if (Math.Abs(document.PageWidth - readerWidth) < .01
            && Math.Abs(document.ColumnWidth - metrics.Column) < .01 && document.PagePadding == padding)
            return false;

        document.PageWidth = readerWidth;
        document.ColumnWidth = metrics.Column;
        document.PagePadding = padding;
        return true;
    }
}

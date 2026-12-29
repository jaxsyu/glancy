namespace Glancy.View;

internal readonly record struct TitleLayout(double Height, double SystemWidth, double LeftInset,
    bool External, bool Scale, bool Name, bool Find, bool Outline, bool Arrow, bool Divider)
{
    public static TitleLayout For(double width, bool pdf, bool empty)
    {
        var narrow = width <= 555;
        return new(empty ? 43 : narrow ? 48 : 52,
            width <= 415 ? 38 : narrow ? 41 : 46,
            width <= 415 ? 5 : width <= 740 ? 9 : 14,
            !empty && width > (pdf ? 850 : 740), !empty && (!pdf || width > 685),
            !empty && (!pdf || width > 575), !empty && width > (pdf ? 575 : 415),
            !empty && (!pdf || width > 430), !narrow, width > 415);
    }
}

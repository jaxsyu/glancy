using System.Windows;
using System.Windows.Media;

namespace Glancy.View;

internal sealed class ThemeSample(AppearanceChoice theme) : FrameworkElement
{
    protected override Size MeasureOverride(Size available)
    {
        double width = Math.Min(108, available.Width);
        return new Size(width, width / 1.56);
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (ActualWidth < 1 || ActualHeight < 1)
            return;
        var frame = new Rect(RenderSize);
        drawing.PushClip(new RectangleGeometry(frame, 6, 6));
        drawing.PushTransform(new ScaleTransform(ActualWidth / 100, ActualHeight / 62));
        switch (theme)
        {
            case AppearanceChoice.Light: Paint(false); break;
            case AppearanceChoice.Dark: Paint(true); break;
            case AppearanceChoice.Warm: Paint(false, true); break;
            default:
                Paint(false);
                drawing.PushClip(new RectangleGeometry(new Rect(50, 0, 50, 62)));
                Paint(true);
                drawing.Pop();
                break;
        }
        drawing.Pop();
        drawing.Pop();

        void Paint(bool dark, bool warm = false)
        {
            Brush Color(int day, int night, int cream) => ReadingTheme.Solid(dark ? night : warm ? cream : day);
            drawing.DrawRectangle(Color(0xBDD6ED, 0x657C9D, 0xF4DCB8), null, new Rect(0, 0, 100, 62));
            drawing.DrawGeometry(Color(0x93B7DD, 0x415D82, 0xE5BA8A), null, Geometry.Parse("M0,4 C32,7 54,63 100,13 V66 H0Z"));
            drawing.DrawGeometry(Color(0x759CCB, 0x344D73, 0xD79B69), null, Geometry.Parse("M0,34 C38,3 50,66 100,20 V66 H0Z"));
            drawing.DrawGeometry(Color(0x527EB6, 0x243C60, 0xBB7853), null, Geometry.Parse("M0,43 C28,22 60,64 100,38 V66 H0Z"));
            drawing.DrawRoundedRectangle(Color(0xFFFFFF, 0x252A32, 0xFFF7E7), null, new Rect(13, 10, 74, 58), 4, 4);
            drawing.DrawRoundedRectangle(Color(0x414E60, 0xEEF1F8, 0x736049), null, new Rect(23, 25, 30, 3.7), 1.8, 1.8);
            for (int y = 37; y <= 47; y += 5)
                drawing.DrawRoundedRectangle(Color(0xA4B3C2, 0x728397, 0xBAA58F), null, new Rect(23, y, 49, 2.3), 1, 1);
        }
    }
}

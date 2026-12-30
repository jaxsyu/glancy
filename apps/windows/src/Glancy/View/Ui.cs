using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Glancy.View;

internal static partial class Ui
{
    internal static Style Style(string key) => (Style)Application.Current.FindResource(key);

    internal static TextBlock Label(string text, double size = 13.5, string ink = "InkBrush", bool bold = false)
    {
        var label = new TextBlock
        {
            Text = text, FontSize = size, VerticalAlignment = VerticalAlignment.Center,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        };
        label.SetResourceReference(TextBlock.ForegroundProperty, ink);
        return label;
    }

    internal static Button Button(object content, string title, Action? click = null, string style = "QuietButton")
    {
        var button = new Button { Style = Style(style), Content = content };
        AutomationProperties.SetName(button, title);
        if (click != null)
            button.Click += (_, _) => click();
        return button;
    }

    internal static FrameworkElement ApplicationIcon(OpenApplication? app, double size)
    {
        if (app?.Icon == null)
            return new Glyph("external", size);
        var image = new Image { Width = size, Height = size, Source = app.Icon, IsHitTestVisible = false };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        return image;
    }

    internal static Button Icon(string id, string title, Action? click, double size = 16, int box = 28)
    {
        var button = Button(new Glyph(id, size), title, click);
        button.Width = button.Height = box;
        button.ToolTip = title;
        return button;
    }

    internal static Button ActionText(string text, Action click)
    {
        var button = Button(text, text, click);
        button.SetResourceReference(Control.ForegroundProperty, "AccentBrush");
        button.FontSize = 12.5;
        button.Height = 27;
        button.Padding = new Thickness(6, 0, 6, 0);
        return button;
    }

    internal static StackPanel Row(params UIElement[] children)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var child in children)
            panel.Children.Add(child);
        return panel;
    }

    internal static DockPanel Pair(UIElement left, UIElement right, double height = double.NaN)
    {
        var panel = new DockPanel { Height = height };
        DockPanel.SetDock(right, Dock.Right);
        panel.Children.Add(right);
        panel.Children.Add(left);
        return panel;
    }

    internal static Border Divider(double gap = 5)
    {
        var line = new Border { Height = 1, Margin = new Thickness(4, gap, 4, gap) };
        line.SetResourceReference(Border.BackgroundProperty, "RuleBrush");
        return line;
    }

    internal static bool Copy(string value)
    {
        if (string.IsNullOrEmpty(value))
            return false;
        try { Clipboard.SetText(value); return true; }
        catch (System.Runtime.InteropServices.ExternalException) { return false; }
    }

    internal static void FocusFirst(UIElement root) =>
        root.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));

    internal static void ShowMenu(ContextMenu menu)
    {
        // A WPF menu inside a ScrollViewer can consume Home/End without
        // giving any item keyboard focus. Let WPF handle arrows and Enter.
        menu.PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers == ModifierKeys.None && MenuEdge(menu, e.Key) is { } item)
                e.Handled = item.Focus();
        };
        menu.IsOpen = true;
    }

    internal static MenuItem? MenuEdge(ContextMenu menu, Key key)
    {
        if (key is not (Key.Home or Key.End)) return null;
        var items = menu.Items.OfType<MenuItem>().Where(item =>
            item.Visibility == Visibility.Visible && item.IsEnabled && item.Focusable);
        return key == Key.Home ? items.FirstOrDefault() : items.LastOrDefault();
    }

    internal static void Navigate(KeyEventArgs e)
    {
        if (e.Handled || Keyboard.Modifiers != ModifierKeys.None ||
            e.OriginalSource is not UIElement element || e.Key is not (Key.Up or Key.Down))
            return;
        e.Handled = element.MoveFocus(new TraversalRequest(e.Key == Key.Up ?
            FocusNavigationDirection.Previous : FocusNavigationDirection.Next));
    }
}

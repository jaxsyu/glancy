using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Glancy.View;

// A preview is always scoped to a live press. No timer or saved preference
// can keep it active after capture, focus, deactivation or teardown.
internal sealed class HoldButton : Button
{
    private Window? _window;
    private Key _key;
    internal bool Held { get; private set; }
    internal event Action<bool>? Holding;

    internal HoldButton()
    {
        Style = Ui.Style("QuietButton");
        Height = 27;
        Padding = new Thickness(5, 0, 5, 0);
        FontSize = 12;
        SetResourceReference(ForegroundProperty, "AccentBrush");
        Loaded += (_, _) =>
        {
            _window = Window.GetWindow(this);
            if (_window != null)
                _window.Deactivated += Deactivate;
        };
        Unloaded += (_, _) =>
        {
            Cancel();
            if (_window != null)
                _window.Deactivated -= Deactivate;
            _window = null;
        };
        LostMouseCapture += (_, _) => { if (_key == Key.None) Cancel(); };
        // Tab can leave a pointer-held preview before the mouse comes up.
        LostKeyboardFocus += (_, _) => Cancel();
        PreviewMouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (!Held && Focus() && CaptureMouse())
                Start(Key.None);
        };
        PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (Held && _key == Key.None)
            {
                e.Handled = true;
                Cancel();
            }
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Space or Key.Enter))
                return;
            e.Handled = true;
            if (!Held && !e.IsRepeat)
                Start(e.Key);
        };
        PreviewKeyUp += (_, e) =>
        {
            if (Held && e.Key == _key)
            {
                e.Handled = true;
                Cancel();
            }
        };
    }

    private void Deactivate(object? sender, EventArgs e) => Cancel();

    private void Start(Key key)
    {
        Held = true;
        _key = key;
        SetResourceReference(BackgroundProperty, "SelectedBrush");
        Holding?.Invoke(true);
    }

    internal void Cancel()
    {
        if (!Held)
            return;
        Held = false;
        _key = Key.None;
        if (IsMouseCaptured)
            ReleaseMouseCapture();
        ClearValue(BackgroundProperty);
        Holding?.Invoke(false);
    }
}

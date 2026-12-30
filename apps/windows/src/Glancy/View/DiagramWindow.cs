using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using static Glancy.View.Ui;

namespace Glancy.View;

// Owned by the source window, never registered as a reader session.
internal sealed class DiagramWindow : Window
{
    private readonly DiagramView _view;
    private string? _source;
    private string _heading = "";
    private bool _full;
    private WindowState _before;

    internal DiagramDrawing? Drawing => _view.Canvas.Drawing;
    internal bool Valid => _source != null;

    internal DiagramWindow(ReaderWindow owner, ReaderAppearance appearance)
    {
        Owner = owner;
        ShowInTaskbar = false;
        MinWidth = 320;
        MinHeight = 200;
        Width = Math.Clamp(owner.ActualWidth - 48, 360, 980);
        Height = Math.Clamp(owner.ActualHeight - 48, 280, 800);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _view = new(new DiagramZoom(), CopyText, FullScreen);
        Content = _view;
        SetResourceReference(BackgroundProperty, "PaperBrush");
        appearance.Watch(this);
        HwndSource? source = null;
        var pinch = new ReaderPinch();
        SourceInitialized += (_, _) =>
        {
            source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            source?.AddHook(Input);
        };
        Closed += (_, _) =>
        {
            if (source is { IsDisposed: false }) source.RemoveHook(Input);
            source = null;
        };
        nint Input(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
        {
            if (message == 0x0119) handled = pinch.Handle(lParam, _view);
            if (message == 0x020E && _view.IsMouseOver)
                handled = _view.Canvas.Across((short)((long)wParam >> 16));
            return 0;
        }
        PreviewKeyDown += KeyPress;
        PreviewMouseWheel += (_, e) => e.Handled = _view.Canvas.Wheel(e);
        Loaded += (_, _) => _view.Canvas.Focus();
    }

    internal void Display(string? source, string heading, DiagramDrawing? drawing)
    {
        _source = source;
        _heading = heading;
        Title = T("图表", "Diagram") + (heading.Length == 0 ? "" : " · " + heading);
        var message = source == null ? T("无法确认原图。请回到文档重新打开。", "Diagram no longer identifiable. Reopen it from the document.") :
            drawing == null ? T("正在更新图表…", "Updating diagram…") : "";
        _view.Show(drawing, false, message, Title);
        _view.AllowCopy(source != null && drawing != null);
    }

    internal void RefreshLanguage() => Display(_source, _heading, Drawing);

    private void CopyText()
    {
        if (_source != null && Drawing != null && !Copy(_source))
            _view.Warn(T("暂时无法复制，请重试。", "Could not copy. Try again."));
    }

    private void FullScreen()
    {
        if (!_full)
        {
            _before = WindowState;
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
        }
        else
        {
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            WindowState = _before;
        }
        _full = !_full;
    }

    private void KeyPress(object sender, KeyEventArgs e)
    {
        var ctrl = Keyboard.Modifiers == ModifierKeys.Control;
        if (e.Key == Key.F11 || e.Key == Key.Escape && _full) FullScreen();
        else if (e.Key == Key.Escape || ctrl && e.Key == Key.W) Close();
        else if (ctrl && e.Key == Key.C) CopyText();
        else if (Drawing != null && ReaderWindow.ZoomShortcut(e.Key, Keyboard.Modifiers) is { } step)
            _view.Canvas.Step(step);
        else if (Keyboard.Modifiers != ModifierKeys.None || !_view.Canvas.Arrow(e.Key)) return;
        e.Handled = true;
    }
}

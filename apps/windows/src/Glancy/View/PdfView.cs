using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Glancy.Pdf;
using Glancy.Reading;

namespace Glancy.View;

public sealed partial class PdfView : FrameworkElement, IScrollInfo
{
    private PdfDisplay? _display;
    private readonly DispatcherTimer _drag = new() { Interval = TimeSpan.FromMilliseconds(32) };
    private ReadingPoint? _anchor;
    private Point _mouse;
    private long _action;
    private PdfLayout? Layout => _display?.Pages;
    internal PdfDisplay? Display => _display;
    internal ReadingRange Selection { get; private set; }
    internal string? ShortSelection { get; private set; }
    internal Action<bool>? Moved { get; set; }
    internal Action? SelectionChanged { get; set; }
    internal Action<PdfException>? LoadError { get; set; }
    internal Action<int>? ZoomWheel { get; set; }

    private static readonly DependencyProperty BackdropProperty = DependencyProperty.Register(
        "Backdrop", typeof(Brush), typeof(PdfView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public PdfView()
    {
        SetResourceReference(BackdropProperty, "AsideBrush");
        ClipToBounds = true;
        Focusable = true;
        FocusVisualStyle = null;
        _drag.Tick += (_, _) => ScrollSelection();
        Unloaded += (_, _) => EndSelection();
    }

    internal void SetDisplay(PdfDisplay? display)
    {
        EndSelection();
        ++_action;
        if (_display is { } old)
        {
            old.Changed = null;
            old.Failed = null;
            _ = old.DisposeAsync();
        }
        _display = display;
        Selection = default;
        ShortSelection = null;
        SetFind([], -1);
        if (display != null)
        {
            display.Changed = () =>
            {
                InvalidateVisual();
                UpdatePointer();
                if (IsMouseCaptured) ExtendSelection();
            };
            display.Failed = error => LoadError?.Invoke(error);
            Changed(false);
        }
        InvalidateMeasure();
    }

    private void Changed(bool user)
    {
        if (_display == null) return;
        if (user) _action++;
        _display.Refresh(VisualTreeHelper.GetDpi(this).DpiScaleX);
        ScrollOwner?.InvalidateScrollInfo();
        InvalidateVisual();
        UpdatePointer();
        Moved?.Invoke(user);
    }

    private void Resize(Size size)
    {
        if (Layout is not { } pages || !double.IsFinite(size.Width) || !double.IsFinite(size.Height) ||
            size.Width < 1 || size.Height < 1 || pages.Width == size.Width && pages.Height == size.Height) return;
        pages.Place(pages.Capture(), size.Width, size.Height);
        Changed(false);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        Resize(availableSize);
        return new Size(double.IsFinite(availableSize.Width) ? availableSize.Width : 0,
            double.IsFinite(availableSize.Height) ? availableSize.Height : 0);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Resize(finalSize);
        return finalSize;
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Changed(false);
    }

    internal void Zoom(PdfZoom zoom)
    {
        if (Layout is not { } pages) return;
        pages.Place(pages.Capture() with { Zoom = zoom }, pages.Width, pages.Height);
        Changed(true);
    }

    internal void Navigate(int page, PdfPoint? point = null)
    {
        if (Layout is not { } pages || (uint)page >= (uint)pages.Count) return;
        pages.GoTo(page, point);
        Changed(true);
    }

    internal async Task<PdfRect?> Reveal(ReadingRange match, CancellationToken token)
    {
        if (_display is not { } display) return null;
        var page = match.Start.Block;
        long action = ++_action;
        var text = display.Text(page) ?? await display.Book.Text(page, true, token, PdfPriority.Visible);
        if (action != _action || display != _display || token.IsCancellationRequested) return null;
        var hit = PdfSelection.Lines(text, match.Start.Offset, match.End.Offset).FirstOrDefault();
        if (!hit.Valid) return null;
        display.Pages.Reveal(page, hit);
        Changed(false);
        return hit;
    }

    internal void Pan(double x, double y)
    {
        if (Layout is not { } pages || double.IsNaN(x) || double.IsNaN(y)) return;
        var at = (pages.X, pages.Y);
        pages.Scroll(x, y);
        if (at != (pages.X, pages.Y)) Changed(true);
    }

    internal void Wheel(MouseWheelEventArgs e)
    {
        if (e.Handled || e.Delta == 0 || Layout == null) return;
        e.Handled = true;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            ZoomWheel?.Invoke(e.Delta);
        else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            Pan(HorizontalOffset - e.Delta, VerticalOffset);
        else
        {
            var lines = SystemParameters.WheelScrollLines;
            var distance = lines < 0 ? ViewportHeight : lines * 30;
            Pan(HorizontalOffset, VerticalOffset - e.Delta * distance / 120);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Layout is not { } pages || e.Handled) return;
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.A)
        {
            SelectAll();
            e.Handled = true;
            return;
        }
        if (Keyboard.Modifiers is not (ModifierKeys.None or ModifierKeys.Control)) return;
        switch (e.Key)
        {
            case Key.Up: LineUp(); break;
            case Key.Down: LineDown(); break;
            case Key.Right: LineRight(); break;
            case Key.Left: LineLeft(); break;
            case Key.PageUp: PageUp(); break;
            case Key.PageDown: case Key.Space: PageDown(); break;
            case Key.Home: Navigate(0); break;
            case Key.End: Navigate(pages.Count - 1); SetVerticalOffset(pages.MaxY); break;
            case Key.Escape when !Selection.IsEmpty: SetSelection(default); break;
            default: return;
        }
        e.Handled = true;
    }

    public bool CanHorizontallyScroll { get; set; }
    public bool CanVerticallyScroll { get; set; }
    public double ExtentHeight => Layout?.ExtentHeight ?? 0;
    public double ExtentWidth => Layout?.ExtentWidth ?? 0;
    public double ViewportWidth => Layout?.Width ?? 0;
    public double ViewportHeight => Layout?.Height ?? 0;
    public double HorizontalOffset => Layout?.X ?? 0;
    public double VerticalOffset => Layout?.Y ?? 0;
    public ScrollViewer? ScrollOwner { get; set; }
    public Rect MakeVisible(Visual visual, Rect rectangle) => rectangle;
    public void SetVerticalOffset(double offset) => Pan(HorizontalOffset, offset);
    public void SetHorizontalOffset(double offset) => Pan(offset, VerticalOffset);
    public void PageUp() => SetVerticalOffset(VerticalOffset - ViewportHeight * .95);
    public void PageDown() => SetVerticalOffset(VerticalOffset + ViewportHeight * .95);
    public void PageLeft() => SetHorizontalOffset(HorizontalOffset - ViewportWidth * .95);
    public void PageRight() => SetHorizontalOffset(HorizontalOffset + ViewportWidth * .95);
    public void LineUp() => SetVerticalOffset(VerticalOffset - 32);
    public void LineDown() => SetVerticalOffset(VerticalOffset + 32);
    public void LineLeft() => SetHorizontalOffset(HorizontalOffset - 32);
    public void LineRight() => SetHorizontalOffset(HorizontalOffset + 32);
    public void MouseWheelUp() => SetVerticalOffset(VerticalOffset - 90);
    public void MouseWheelDown() => SetVerticalOffset(VerticalOffset + 90);
    public void MouseWheelLeft() => SetHorizontalOffset(HorizontalOffset - 90);
    public void MouseWheelRight() => SetHorizontalOffset(HorizontalOffset + 90);

    protected override AutomationPeer OnCreateAutomationPeer() => new PagePeer(this);

    private sealed class PagePeer(PdfView owner) : FrameworkElementAutomationPeer(owner), IValueProvider
    {
        protected override string GetClassNameCore() => nameof(PdfView);
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Document;
        public override object? GetPattern(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.Value && owner.Display?.Book.CanCopy == true
                ? this : base.GetPattern(patternInterface);
        public bool IsReadOnly => true;
        public string Value => owner.Display is { Book.CanCopy: true } doc ?
            doc.Text(doc.Pages.Current)?.Value ?? "" : "";
        public void SetValue(string value) => throw new InvalidOperationException();
    }
}

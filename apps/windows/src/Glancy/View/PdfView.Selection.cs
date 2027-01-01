using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Glancy.Pdf;
using Glancy.Reading;

namespace Glancy.View;

public sealed partial class PdfView
{
    private IReadOnlyList<ReadingRange> _matches = [];
    private int _current = -1;

    internal void SetFind(IReadOnlyList<ReadingRange> matches, int current)
    {
        _matches = matches;
        _current = current;
        InvalidateVisual();
    }

    internal void SelectAll()
    {
        if (_display is { Book.CanCopy: true } display) SetSelection(display.Book.AllText);
    }

    private void SetSelection(ReadingRange range)
    {
        if (Selection == range) return;
        Selection = range;
        ShortSelection = _display?.Text(range.Start.Block) is { } page ? PdfSelection.ShortTerm(page, range) : null;
        _action++;
        SelectionChanged?.Invoke();
        InvalidateVisual();
        CommandManager.InvalidateRequerySuggested();
    }

    private ReadingPoint? Hit(Point p, bool closest, bool insertion = true)
    {
        if (_display is not { Book.CanCopy: true } display) return null;
        var pages = display.Pages;
        int index = pages.At(p.Y + pages.Y);
        if (display.Text(index) is not { Access: TextAccess.Available } text) return null;
        var local = pages.Local(index, p.X, p.Y, display.Sheet(index));
        if (PdfSelection.Offset(text, local, closest, insertion) is not { } offset) return null;
        return new(index, offset);
    }

    private void UpdatePointer()
    {
        if (!IsMouseOver && !IsMouseCaptured) return;
        Cursor = IsMouseCaptured || Hit(Mouse.GetPosition(this), false) != null ? Cursors.IBeam : Cursors.Arrow;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        _mouse = e.GetPosition(this);
        e.Handled = true;
        ++_action;
        if (Hit(_mouse, false, insertion: e.ClickCount == 1) is not { } at)
        {
            SetSelection(default);
            return;
        }
        if (e.ClickCount >= 2 && _display?.Text(at.Block) is { } text)
        {
            int a = Math.Min(at.Offset, text.Value.Length - 1), b = a + 1;
            bool word = char.IsLetterOrDigit(text.Value[a]);
            if (word)
            {
                while (a > 0 && char.IsLetterOrDigit(text.Value[a - 1])) a--;
                while (b < text.Value.Length && char.IsLetterOrDigit(text.Value[b])) b++;
            }
            else
            {
                if (a > 0 && char.IsLowSurrogate(text.Value[a])) a--;
                if (b < text.Value.Length && char.IsHighSurrogate(text.Value[b - 1])) b++;
            }
            SetSelection(new(new(at.Block, a), new(at.Block, b)));
            return;
        }
        var anchor = Keyboard.Modifiers == ModifierKeys.Shift && !Selection.IsEmpty ? Selection.Start : at;
        SetSelection(new(anchor, at));
        if (CaptureMouse())
        {
            _anchor = anchor;
            _drag.Start();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        _mouse = e.GetPosition(this);
        if (_anchor != null)
        {
            if (e.LeftButton != MouseButtonState.Pressed) EndSelection();
            else ExtendSelection();
        }
        UpdatePointer();
    }

    private void ExtendSelection()
    {
        if (_anchor is { } start && Hit(_mouse, true) is { } end) SetSelection(new(start, end));
    }

    private void ScrollSelection()
    {
        if (_anchor == null || !IsMouseCaptured || Mouse.LeftButton != MouseButtonState.Pressed)
        {
            EndSelection();
            return;
        }
        static double Delta(double point, double length) =>
            Math.Clamp(point - Math.Clamp(point, 8, Math.Max(8, length - 8)), -52, 52);
        var x = Delta(_mouse.X, ActualWidth);
        var y = Delta(_mouse.Y, ActualHeight);
        if (x == 0 && y == 0) return;
        Pan(HorizontalOffset + x, VerticalOffset + y);
        ExtendSelection();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_anchor == null) return;
        _mouse = e.GetPosition(this);
        ExtendSelection();
        EndSelection();
        e.Handled = true;
    }

    private void EndSelection()
    {
        _anchor = null;
        _drag.Stop();
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        EndSelection();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_display is not { } display) return;
        var pages = display.Pages;
        dc.DrawRectangle((Brush)GetValue(BackdropProperty), null, new Rect(RenderSize));
        var edge = new Pen((Brush)FindResource("RuleBrush"), 1);
        for (int i = pages.At(pages.Y); i <= pages.At(pages.Y + ActualHeight); i++)
        {
            var sheet = display.Sheet(i);
            var paper = new Rect(sheet.Left - pages.X, sheet.Top - pages.Y, sheet.Width, sheet.Height);
            dc.DrawRectangle(Brushes.White, edge, paper);
            dc.PushClip(new RectangleGeometry(paper));
            display.Draw(dc, i, sheet);
            if (display.Text(i) is { Access: TextAccess.Available } text)
                DrawMarks(dc, i, text, paper.TopLeft, pages.ScaleFor(i, sheet));
            dc.Pop();
        }
    }

    private void DrawMarks(DrawingContext dc, int index, PdfText text, Point origin, PdfPoint scale)
    {
        if (_matches.Count == 0 && Selection.IsEmpty) return;
        var found = SystemParameters.HighContrast ? SystemColors.HighlightBrush : FindBrush;
        var active = SystemParameters.HighContrast ? SystemColors.HighlightBrush : CurrentBrush;
        var accent = new Pen((Brush)FindResource("AccentBrush"), 2);
        void Paint(int start, int end, Brush fill, bool underline)
        {
            if (end <= start) return;
            foreach (var box in PdfSelection.Lines(text, start, end))
            {
                var rect = new Rect(origin.X + scale.X * box.Left, origin.Y + scale.Y * box.Top,
                    scale.X * box.Width, scale.Y * box.Height);
                if (!rect.IntersectsWith(new Rect(RenderSize))) continue;
                dc.PushOpacity(underline ? .48 : .35);
                dc.DrawRectangle(fill, null, rect);
                dc.Pop();
                if (underline)
                {
                    var glyph = text.Glyphs[text.First(start)];
                    var line = glyph.Direction switch
                    {
                        1 => (rect.TopLeft, rect.BottomLeft),
                        2 => (rect.TopLeft, rect.TopRight),
                        3 => (rect.TopRight, rect.BottomRight),
                        _ => (rect.BottomLeft, rect.BottomRight)
                    };
                    dc.DrawLine(accent, line.Item1, line.Item2);
                }
            }
        }

        var selected = Selection.Clip(new(index, 0), new(index, text.Value.Length));
        if (!selected.IsEmpty)
            Paint(selected.Start.Offset, selected.End.Offset, (Brush)FindResource("SelectionBrush"), false);
        for (int i = TextMarks.FirstMatch(_matches, new(index, 0)); i < _matches.Count; ++i)
        {
            var hit = _matches[i];
            if (hit.Start.Block != index) break;
            bool current = i == _current;
            var brush = current ? active : found;
            int a = hit.Start.Offset, b = hit.End.Offset;
            if (selected.IsEmpty || b <= selected.Start.Offset || a >= selected.End.Offset)
                Paint(a, b, brush, current);
            else
            {
                Paint(a, selected.Start.Offset, brush, current);
                Paint(selected.End.Offset, b, brush, current);
            }
        }
    }

    // PDF pages keep their original colours in every app theme.
    private static readonly Brush FindBrush = ReadingTheme.Solid(0xFFDB56);
    private static readonly Brush CurrentBrush = ReadingTheme.Solid(0xFF8A1E);
}

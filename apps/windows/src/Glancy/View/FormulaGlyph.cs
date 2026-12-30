using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Glancy.Reading;

namespace Glancy.View;

internal sealed class FormulaGlyph : FrameworkElement
{
    private readonly bool _inline;
    internal string Source { get; }
    internal FormulaDrawing? Drawing { get; private set; }
    private static readonly DependencyProperty InkProperty = DependencyProperty.Register(
        "Ink", typeof(Brush), typeof(FormulaGlyph),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    internal FormulaGlyph(string source, ReadingMark mark, bool inline)
    {
        Source = source;
        Tag = mark;
        _inline = inline;
        SetResourceReference(InkProperty, ReadingTheme.Body.Key);
        Focusable = inline;
        KeyboardNavigation.SetIsTabStop(this, inline);
        AutomationProperties.SetName(this, source);
        if (inline)
        {
            Cursor = Cursors.IBeam;
            IsKeyboardFocusedChanged += (_, _) => InvalidateVisual();
        }
    }

    internal void Show(FormulaDrawing? value, double em)
    {
        if (!ReferenceEquals(value, Drawing))
        {
            Drawing = value;
            InvalidateVisual();
        }
        // Retain the dimensions, not the offscreen glyph tree.
        if (value == null) return;
        double scale = value.Scale(em);
        Width = value.Width * scale;
        Height = value.Height * scale;
        if (_inline) TextBlock.SetBaselineOffset(this, value.Baseline * scale);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var area = new Rect(RenderSize);
        dc.DrawRectangle(Brushes.Transparent, null, area);
        if (Drawing == null || ActualWidth <= 0 || ActualHeight <= 0) return;
        double scale = Math.Min(ActualWidth / Drawing.Width, ActualHeight / Drawing.Height);
        dc.PushTransform(new ScaleTransform(scale, scale));
        dc.DrawGeometry(GetValue(InkProperty) as Brush ?? Brushes.Black, null, Drawing.Ink);
        dc.Pop();
        if (IsKeyboardFocused)
            dc.DrawRoundedRectangle(null, new Pen((Brush)FindResource("FocusBrush"), 1), area, 3, 3);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FormulaPeer(this);
    private sealed class FormulaPeer(FormulaGlyph owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override string GetClassNameCore() => "Formula";
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;
    }
}

// Source and typeset form never coexist in the text container. Both
// represent the original UTF-16 interval (including the delimiters).
internal sealed class InlineEquation(Run literal, string source)
{
    internal ReadingMark Mark { get; } = (ReadingMark)literal.Tag;
    internal string Source => source;
    internal InlineUIContainer? Attachment { get; private set; }
    internal FormulaGlyph? Glyph => Attachment?.Child as FormulaGlyph;
    internal bool Invalid { get; set; }
    internal bool Showing => Attachment?.Parent != null;
    internal double Size { get; private set; }

    internal void Present(Paragraph paragraph, FormulaDrawing? drawing, double em)
    {
        if (drawing == null)
        {
            if (!Showing) return;
            paragraph.Inlines.InsertBefore(Attachment!, literal);
            paragraph.Inlines.Remove(Attachment!);
            Glyph!.Show(null, em);
        }
        else
        {
            if (Attachment == null)
            {
                var tag = Mark with { IsImage = true };
                Attachment = new(new FormulaGlyph(Source, tag, true)) { Tag = tag, BaselineAlignment = BaselineAlignment.Baseline };
            }
            Size = em;
            Glyph!.Show(drawing, em);
            if (Showing) return;
            paragraph.Inlines.InsertBefore(literal, Attachment);
            paragraph.Inlines.Remove(literal);
        }
        InlineMap.Invalidate(paragraph);
    }
}

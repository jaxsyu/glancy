using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Windows.Media;

namespace Glancy.View;

// Read-only source state. A single inline box replaces one Unicode marker
// in layout, leaving its original character and separator in the model.
internal sealed class TaskMarker : FrameworkElement
{
    private static readonly DependencyProperty OutlineProperty = DependencyProperty.Register(
        "Outline", typeof(Brush), typeof(TaskMarker),
        new FrameworkPropertyMetadata(ReadingTheme.TaskOutline.Light, FrameworkPropertyMetadataOptions.AffectsRender));
    private static readonly DependencyProperty InkProperty = DependencyProperty.Register(
        "Ink", typeof(Brush), typeof(TaskMarker),
        new FrameworkPropertyMetadata(ReadingTheme.Secondary.Light, FrameworkPropertyMetadataOptions.AffectsRender));

    private readonly bool _done;

    internal TaskMarker(bool done, ReadingMark mark)
    {
        _done = done;
        Tag = mark;
        IsEnabled = false;
        Focusable = false;
        KeyboardNavigation.SetIsTabStop(this, false);
        SetResourceReference(OutlineProperty, ReadingTheme.TaskOutline.Key);
        SetResourceReference(InkProperty, ReadingTheme.Secondary.Key);
    }

    internal void Resize(double em, double advance)
    {
        Height = 15 * em / 17;
        Width = Math.Max(18 * em / 17, advance);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double side = ActualHeight;
        const double stroke = 1.35;
        if (side <= stroke) return;
        var left = side / 5;
        var frame = new Rect(left + stroke / 2, stroke / 2, side - stroke, side - stroke);
        dc.DrawRoundedRectangle(null, new Pen((Brush)GetValue(OutlineProperty), stroke), frame, 4, 4);
        if (!_done) return;
        var tick = new StreamGeometry();
        using (var path = tick.Open())
        {
            path.BeginFigure(new Point(left + side * .24, side * .5), false, false);
            path.LineTo(new Point(left + side * .43, side * .7), true, false);
            path.LineTo(new Point(left + side * .76, side * .3), true, false);
        }
        tick.Freeze();
        dc.DrawGeometry(null, new Pen((Brush)GetValue(InkProperty), 1.5)
        {
            StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round,
        }, tick);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);
    private sealed class Peer(TaskMarker box) : FrameworkElementAutomationPeer(box), IToggleProvider
    {
        protected override string GetClassNameCore() => "CheckBox";
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.CheckBox;
        protected override string GetNameCore() => box._done
            ? Ui.T("任务已完成", "Completed task") : Ui.T("任务未完成", "Incomplete task");
        public override object? GetPattern(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.Toggle ? this : base.GetPattern(patternInterface);
        public ToggleState ToggleState => box._done ? ToggleState.On : ToggleState.Off;
        public void Toggle() => throw new ElementNotEnabledException();
    }
}

using System.Windows;
using Glancy.Reading;
using static Glancy.View.Ui;

namespace Glancy.View;

internal sealed class DiagramState
{
    internal DiagramZoom Zoom { get; } = new();
    internal bool Source, Temporary;
    internal double Height = 212;
    internal DiagramFailure Error;
    internal bool ShowCode => Source || Temporary || Error != DiagramFailure.None;
}

internal sealed class DiagramPanel : SourcePanel
{
    internal DiagramState State { get; }
    internal DiagramView? Tools { get; private set; }
    internal Action<DiagramPanel>? Toggle, Open, Copy;
    private DiagramFailure _shownError;
    internal DiagramDrawing? Drawing => Tools?.Canvas.Drawing;

    internal DiagramPanel(ReadingBlock block, int index, DiagramState state) : base(block, index)
    {
        State = state;
        Height = state.Height;
        if (state.ShowCode) Present(null);
    }

    internal bool NeedsDisplay(DiagramDrawing? value) =>
        Tools == null || State.ShowCode != (Source != null) || _shownError != State.Error ||
        !State.ShowCode && !ReferenceEquals(value, Drawing);

    internal void Present(DiagramDrawing? drawing)
    {
        if (Tools == null)
        {
            Tools = new DiagramView(State.Zoom, () => Copy?.Invoke(this),
                () => Open?.Invoke(this), () => Toggle?.Invoke(this));
            SetDock(Tools, System.Windows.Controls.Dock.Top);
            Children.Insert(0, Tools);
        }
        var code = State.ShowCode;
        if (drawing != null)
            State.Height = Math.Clamp(Math.Ceiling(drawing.Size.Height) + 66, 152, 620);
        Height = code ? double.NaN : State.Height;
        Tools.Height = code ? double.NaN : Height;
        UseSource(code);
        _shownError = State.Error;
        var label = code ? Message(State.Error) : drawing == null ? T("正在绘制…", "Drawing…") : "";
        Tools.Show(drawing, code, label, T("Mermaid 图表", "Mermaid diagram"));
    }

    // The source editor persists with its selection and horizontal offset.
    // A focused chart remains scheduled until the focus or capture leaves.
    internal bool TryRelease()
    {
        if (Tools == null || Source != null) return true;
        if (Tools.IsKeyboardFocusWithin || Tools.IsMouseCaptureWithin) return false;
        Children.Remove(Tools);
        Tools = null;
        return true;
    }

    private static string Message(DiagramFailure error) => error switch
    {
        DiagramFailure.Unsafe => T("图表包含无法安全显示的内容，已显示源码。", "Some content is unsafe. Showing source."),
        DiagramFailure.Limit => T("图表过大或绘制超时，已显示源码。", "Diagram too large or slow to draw. Showing source."),
        DiagramFailure.Syntax => T("未能识别图表语法，已显示源码。", "Invalid diagram syntax. Showing source."),
        DiagramFailure.Unsupported => T("暂不支持这类图表，已显示源码。", "Unsupported diagram. Showing source."),
        DiagramFailure.Failed => T("暂时无法绘制，已显示源码。", "Unable to draw the diagram. Showing source."),
        _ => ""
    };
}

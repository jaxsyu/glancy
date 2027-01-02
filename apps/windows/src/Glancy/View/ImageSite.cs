using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Glancy.Files;
using Glancy.Reading;
using static Glancy.View.Ui;

namespace Glancy.View;

internal enum PictureState { Waiting, Ready, Missing, Off, Blocked, Permission, Changed, Invalid, Failed, NoFolder, Limit, NoPreference }

// InlineUIContainer stays in place while its visual changes. The tag carries
// the one logical alt range for drag, find and copy, including linked pictures.
internal sealed class ImageSite : Grid
{
    private readonly InlineSpan _span;
    private readonly Action<ImageSite> _retry;
    private readonly ReadingBlockKind _kind;
    private double _column, _em;
    private bool? _english;
    private RasterInfo? _info;
    internal ImageAddress Address { get; private set; }
    internal void Resolve(string path) => Address = ImageAddress.Parse(path, _span.ImageUrl);
    internal string? SourceUrl => _span.ImageUrl;
    internal int Block { get; }
    internal PictureState State { get; private set; }
    internal BitmapSource? Pixels { get; private set; }

    internal ImageSite(InlineSpan span, ReadingMark mark, string path, Action<ImageSite> retry)
    {
        _span = span;
        _retry = retry;
        _kind = mark.Kind;
        Block = mark.BlockIndex;
        Address = ImageAddress.Parse(path, span.ImageUrl);
        Tag = mark;
        ClipToBounds = true;
        Background = Brushes.Transparent;
        if (span.Link != null) Cursor = Cursors.Hand;
        AutomationProperties.SetName(this, span.Text);
        SizeFor(ReadingTheme.MaxColumnWidth, 17);
        Show(null, PictureState.Waiting);
    }

    internal bool SizeFor(double column, double em, RasterInfo? source = null, PictureState? status = null)
    {
        bool failed = (status ?? State) is not (PictureState.Ready or PictureState.Waiting);
        if (failed) _info = null;
        else if (source != null) _info = source;
        _column = column;
        _em = em;
        var (w, h) = PictureSize.Fit(_span, _kind, column, em, _info);
        if (failed)
        {
            w = Math.Max(w, Math.Min(_kind == ReadingBlockKind.Table ? 166 : 212, column));
            h = 84;
        }
        if (Math.Abs(w - Width) < .1 && Math.Abs(h - Height) < .1) return false;
        Width = w;
        Height = h;
        return true;
    }

    internal void ResizeSlot(RasterInfo? source, PictureState status) => SizeFor(_column, _em, source, status);

    internal PictureRange RangeIn(FrameworkElement reader)
    {
        if (!IsVisible || !IsArrangeValid || !reader.IsAncestorOf(this)) return PictureRange.Distant;
        return PictureSize.Range(TranslatePoint(default, reader).Y, ActualHeight, reader.ActualHeight);
    }

    internal int Needed(RasterInfo source) =>
        PictureSize.Fit(_span, _kind, _column, _em, source).Needed(source, VisualTreeHelper.GetDpi(this).DpiScaleX);

    internal void Retry() => _retry(this);

    internal void Show(BitmapSource? bitmap, PictureState status)
    {
        if (State == status && Pixels == bitmap && _english == English) return;
        _english = English;
        State = status;
        Pixels = bitmap;
        Children.Clear();
        if (bitmap != null)
        {
            var image = new Image { Source = bitmap, Stretch = Stretch.Uniform, IsHitTestVisible = false };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            if (_kind == ReadingBlockKind.Image)
                image.SizeChanged += static (sender, args) =>
                    ((Image)sender).Clip = new RectangleGeometry(new Rect(args.NewSize), 8, 8);
            Children.Add(image);
            ToolTip = _span.Title ?? _span.Text;
            AutomationProperties.SetHelpText(this, _span.Title ?? "");
            return;
        }
        var reason = status switch
        {
            PictureState.NoPreference => T("偏好不可读，请在设置中重试", "Preferences unavailable. Retry in Settings."),
            PictureState.NoFolder => T("预览未获文件夹权限", "No folder access in this preview"),
            PictureState.Limit => T("超出预览限制", "Preview limit reached"),
            PictureState.Blocked => T("图片地址不可用", "Address blocked"),
            PictureState.Off => T("已关闭远程图片加载", "Remote images are off"),
            PictureState.Missing => T("找不到图片", "Image missing"),
            PictureState.Permission => T("没有读取权限", "Permission required"),
            PictureState.Changed => T("图片已变更", "Image changed"),
            PictureState.Invalid => T("格式或尺寸不支持", "Unsupported image or size"),
            PictureState.Failed => T("图片未能载入", "Image unavailable"),
            _ => T("正在载入图片", "Loading image")
        };
        var label = _span.Text.Length != 0 ? _span.Text : reason;
        ToolTip = label == reason ? reason : label + "\n" + reason;
        AutomationProperties.SetHelpText(this, reason);
        bool waiting = status == PictureState.Waiting;
        bool canRetry = status is not (PictureState.Waiting or PictureState.Blocked or PictureState.Off or PictureState.NoFolder or PictureState.Limit or PictureState.NoPreference);
        var body = new DockPanel
        {
            IsHitTestVisible = false, LastChildFill = true,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Margin = waiting ? new Thickness(4, 0, 4, 0) : new Thickness(16, 0, canRetry ? 32 : 16, 0)
        };
        if (waiting)
        {
            var icon = new Glyph("picture", 16) { Margin = new Thickness(0, 0, 6, 0) };
            DockPanel.SetDock(icon, Dock.Left);
            body.Children.Add(icon);
        }
        else if (label != reason)
        {
            var title = Label(label, 13, _span.Link == null ? "InkBrush" : "AccentBrush", bold: true);
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            title.Margin = new Thickness(0, 0, 0, 3);
            title.TextAlignment = TextAlignment.Center;
            DockPanel.SetDock(title, Dock.Top);
            body.Children.Add(title);
        }
        var note = Label(waiting ? label : reason, 13, "MutedBrush");
        note.FontWeight = FontWeights.Normal;
        note.TextWrapping = waiting ? TextWrapping.NoWrap : TextWrapping.Wrap;
        note.TextTrimming = waiting ? TextTrimming.CharacterEllipsis : TextTrimming.None;
        note.TextAlignment = TextAlignment.Center;
        body.Children.Add(note);
        if (canRetry)
        {
            var action = status == PictureState.Permission ? T("选择原图…", "Choose original…") : T("重试", "Retry");
            // The trailing action never activates the link surrounding a picture.
            var retry = new Button
            {
                Content = new Glyph(status == PictureState.Permission ? "folder" : "reset", 14),
                Cursor = Cursors.Hand, ToolTip = action + "\n" + ToolTip, Tag = this,
                Width = 23, Height = 22, HorizontalAlignment = HorizontalAlignment.Right,
                Padding = new Thickness(1), HorizontalContentAlignment = HorizontalAlignment.Center
            };
            retry.SetResourceReference(StyleProperty, "QuietButton");
            AutomationProperties.SetName(retry, action + " " + label);
            retry.Click += (_, _) => Retry();
            Children.Add(retry);
        }
        var frame = new Border
        {
            IsHitTestVisible = false, Child = body, CornerRadius = new CornerRadius(waiting ? 8 : 12),
        };
        if (!waiting || Height > 42) frame.SetResourceReference(Border.BackgroundProperty, ReadingTheme.Soft.Key);
        SetZIndex(frame, -1);
        Children.Add(frame);
    }
}

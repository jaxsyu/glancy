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

internal enum PictureState { Waiting, Ready, Missing, Off, Blocked, Permission, Changed, Invalid, Failed }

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
    internal ImageAddress Address { get; }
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
            w = Math.Max(w, Math.Min(96, column));
            h = Math.Max(h, 23);
        }
        if (Math.Abs(w - Width) < .1 && Math.Abs(h - Height) < .1) return false;
        Width = w;
        Height = h;
        return true;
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
            Children.Add(image);
            ToolTip = _span.Title ?? _span.Text;
            AutomationProperties.SetHelpText(this, _span.Title ?? "");
            return;
        }
        var reason = status switch
        {
            PictureState.Blocked => T("图片地址不可用", "Address blocked"),
            PictureState.Off => T("远程图片已关闭", "Remote images off"),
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
        var note = new TextBlock
        {
            Text = status == PictureState.Waiting || label == reason ? label : label + " · " + reason,
            FontSize = 13, FontWeight = FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
            IsHitTestVisible = false
        };
        note.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        if (status is PictureState.Waiting or PictureState.Blocked or PictureState.Off)
            Children.Add(note);
        else
        {
            var action = status == PictureState.Permission ? T("选择原图…", "Choose original…") : T("重试", "Retry");
            // Keep the alt text and its link reachable when the file is
            // missing. Only the trailing icon activates the retry action.
            note.Margin = new Thickness(2, 0, 27, 0);
            if (_span.Link != null) note.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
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
            Children.Add(note);
        }
    }
}

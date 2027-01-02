using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Glancy.Reading;
using Glancy.View;
using static Glancy.View.Ui;

namespace Glancy.Preview;

// One child visual, with explicit read-only file picks and no document session,
// history, shell commands or navigation actions.
internal sealed class PreviewPage : DockPanel
{
    private readonly TextBlock _status = Label(T("正在预览…", "Loading preview…"), 13, "MutedBrush");
    private readonly Grid _host = new();
    private readonly FlowDocumentScrollViewer _reader = new()
    {
        Background = Brushes.Transparent, IsToolBarVisible = false,
        IsSelectionEnabled = true, ContextMenu = null, FocusVisualStyle = null,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        Padding = new Thickness(0), SelectionOpacity = .36, MinZoom = 100, MaxZoom = 100
    };

    private BoundReadingView? _view;
    private ReadingDocument? _model;
    private ScrollViewer? _scroll;
    private FlowDocumentScrollViewer? _active;
    private HtmlPanels? _panels;
    private Equations? _math;
    private PreviewFences? _fences;
    private PreviewImages? _images;
    private bool _deferredMath;
    private InlineResources? _resources;

    internal PreviewPage()
    {
        SetResourceReference(BackgroundProperty, "PaperBrush");
        _status.FontFamily = ReadingTheme.BodyFont;
        _status.Margin = new Thickness(20, 12, 20, 0);
        _status.TextWrapping = TextWrapping.Wrap;
        SetDock(_status, Dock.Top);
        Children.Add(_status);
        _reader.SetResourceReference(FlowDocumentScrollViewer.SelectionBrushProperty, "SelectionBrush");
        AutomationProperties.SetName(_reader, T("Markdown 预览", "Markdown preview"));
        Children.Add(_host);
        _host.Children.Add(_reader);
        _reader.SizeChanged += (_, _) => Fit();
        _reader.GotKeyboardFocus += (_, e) =>
        {
            if (e.NewFocus is FlowDocumentScrollViewer focused) _active = focused;
        };
        _reader.AddHandler(Mouse.MouseUpEvent, new MouseButtonEventHandler((_, _) => FinishFit()), true);
        _reader.AddHandler(Keyboard.KeyUpEvent, new KeyEventHandler((_, _) => FinishFit()), true);
        CommandManager.AddPreviewExecutedHandler(this, (_, e) =>
        {
            if (e.Command == ApplicationCommands.Print || e.Command == ApplicationCommands.Find) e.Handled = true;
        });
        PreviewMouseWheel += (_, e) =>
        {
            if (_scroll == null || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) return;
            _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset - e.Delta / 120.0 *
                (SystemParameters.WheelScrollLines < 0 ? _scroll.ViewportHeight :
                 SystemParameters.WheelScrollLines * ReadingTheme.BodyLineHeight));
            e.Handled = true;
        };
    }

    internal async Task LoadAsync(Snapshot snapshot, CancellationToken token)
    {
        try
        {
            var (result, equations) = await Task.Run(() =>
            {
                var input = PreviewDocument.Read(snapshot.Read(token), token);
                return (input, Equations.Prepare(input.Model, token));
            }, token);
            if (token.IsCancellationRequested) return;
            _math = equations;
            _model = result.Model;
            if (result.Raw is { } text)
            {
                _status.Text = T("仅显示开头的部分原文", "Preview of the opening text only");
                var document = ReadingDocumentView.CreateEmpty().Document;
                document.Blocks.Add(new Paragraph(new Run(text)) { FontFamily = ReadingTheme.MonoFont, FontSize = 14 });
                _reader.Document = document;
            }
            else
            {
                if (_model.Blocks.Count == 0) { _status.Text = T("文档为空。", "Empty document."); return; }
                if (result.Partial)
                    _status.Text = T("仅显示开头的完整内容", "Showing complete blocks from the beginning only");
                else
                    _status.Visibility = Visibility.Collapsed;
                _fences = new PreviewFences(this, token);
                _images = new PreviewImages(_reader, snapshot, token, Fit);
                _resources = new InlineResources(null, PreviewPicture: _images.Create, Folds: new(), Summary: Summary,
                    Panel: (block, index) => equations.Panel(block, index) ?? _fences.Panel(block, index), Equation: equations.Register, Preview: true);
                _view = ReadingDocumentView.Build(_model, _resources);
                _reader.Document = _view.Document;
                if (snapshot.Selection == null && snapshot.Bytes.Length <= PreviewDocument.ByteLimit &&
                    _model.Blocks.Any(b => b.Inlines.Any(span => span.ImageUrl is { } url &&
                        Glancy.Files.ImageAddress.Parse("", url).Origin != Glancy.Files.ImageOrigin.Remote)))
                    OfferFolder(snapshot, token);
            }
            _reader.ApplyTemplate();
            _scroll = _reader.Template?.FindName("PART_ContentHost", _reader) as ScrollViewer;
            if (_scroll != null)
            {
                _scroll.Template = (ControlTemplate)FindResource("ReaderScroller");
                _scroll.ApplyTemplate();
                _scroll.ScrollChanged += (_, _) =>
                {
                    _panels?.InvalidateVisual();
                    _images?.Schedule();
                };
            }
            Fit();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _view = null;
            _reader.Document = null;
            _status.Text = T("无法预览该文档。", "Preview unavailable.");
            _status.Visibility = Visibility.Visible;
        }
    }

    private void OfferFolder(Snapshot stream, CancellationToken token)
    {
        var caption = T("选择同一 Markdown 文件以显示本地图", "Select the same Markdown file for local images");
        var choose = Button(caption, caption);
        choose.SetResourceReference(Control.ForegroundProperty, "AccentBrush");
        choose.Margin = new Thickness(6, 4, 6, 4);
        choose.Height = double.NaN;
        choose.MinHeight = 32;
        choose.Padding = new Thickness(6, 4, 6, 4);
        choose.Cursor = Cursors.Hand;
        choose.Content = new TextBlock { Text = caption, TextWrapping = TextWrapping.Wrap };
        SetDock(choose, Dock.Top);
        Children.Insert(Children.IndexOf(_host), choose);
        choose.Click += async (_, _) =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { AddToRecent = false, DereferenceLinks = false,
                Title = caption, Filter = "Markdown|*.md;*.markdown", CheckFileExists = false };
            try
            {
                if (dialog.ShowDialog() != true || token.IsCancellationRequested) return;
                choose.IsEnabled = false;
                var file = stream with { Selection = dialog.FileName };
                if (!Glancy.Files.LocalFile.ValidPath(dialog.FileName) ||
                    !Glancy.Files.MarkdownPath.IsMarkdownFile(dialog.FileName) ||
                    !await Task.Run(() => file.Read(token).AsSpan().SequenceEqual(stream.Bytes), token))
                    throw new System.IO.InvalidDataException();
                if (token.IsCancellationRequested) return;
                Children.Remove(choose);
                _images!.Authorize(file);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                if (token.IsCancellationRequested) return;
                choose.IsEnabled = true;
                var retry = T("文件不匹配或不可读，重试", "Unavailable or different file. Retry");
                ((TextBlock)choose.Content).Text = retry;
                AutomationProperties.SetName(choose, retry);
            }
        };
    }

    private FrameworkElement Summary(Disclosure group, string label)
    {
        var folds = _resources!.Folds!;
        var button = new DisclosureButton(group, label, folds.Expanded(group));
        button.Click += (_, _) =>
        {
            if (_view == null || _model == null) return;
            folds.Set(group, !folds.Expanded(group));
            button.Update(folds.Expanded(group));
            _view.UpdateVisibility(_model, _resources);
            _fences?.Update();
            Fit();
        };
        return button;
    }

    private void FinishFit()
    {
        if (_view?.DeferredFit == true || _deferredMath) Fit();
    }

    private void Fit()
    {
        double width = ViewportLayout.CappedReaderWidth(_reader.ActualWidth);
        if (width < 42 || _reader.Document == null) return;
        ViewportLayout.TryApply(_reader.Document, width);
        if (_view == null || _model == null) return;
        _view.ApplyType(_model, ReadingType.Default, width);
        var owner = _active is { Document: not null, Selection.IsEmpty: false } ? _active : _reader;
        _images?.Fit(_view);
        _view.FitBlocks(_view.Document.ColumnWidth, owner);
        _deferredMath = owner.Selection is { IsEmpty: false };
        if (!_deferredMath) _math?.Fit(_view);
        if (!_view.HasPanels) return;
        if (_panels == null)
        {
            _panels = new HtmlPanels(_reader, () => _view, () => _model);
            Panel.SetZIndex(_panels, -1);
            _host.Children.Add(_panels);
        }
        Dispatcher.InvokeAsync(_panels.InvalidateVisual, DispatcherPriority.Loaded);
    }

    internal void Repaint() => _fences?.Repaint();

    internal void FocusReader() => _reader.Focus();

    internal bool Scroll(int key)
    {
        if (_scroll == null || Keyboard.Modifiers != ModifierKeys.None) return false;
        switch (key)
        {
            case 0x21: _scroll.PageUp(); break;
            case 0x22: _scroll.PageDown(); break;
            case 0x23: _scroll.ScrollToEnd(); break;
            case 0x24: _scroll.ScrollToHome(); break;
            case 0x26: _scroll.LineUp(); break;
            case 0x28: _scroll.LineDown(); break;
            default: return false;
        }
        return true;
    }
}

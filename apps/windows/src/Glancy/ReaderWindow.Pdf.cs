using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Glancy.Files;
using Glancy.Pdf;
using Glancy.Reading;
using Glancy.View;
using static Glancy.View.Ui;

namespace Glancy;

public partial class ReaderWindow
{
    private PdfView? _pdfView;
    private ScrollViewer? _pdfScroll;
    private PdfDisplay? PdfShown => _pdfView?.Display;
    private (int Load, int Page, LinkOrigin Origin)? _requestedPage;
    private int? LinkedPage(int load) => _requestedPage is { } r && r.Load == load && r.Origin.Current
        ? r.Page : null;
    private CancellationTokenSource? _pdfCopy;

    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    private void FocusBody()
    {
        if (PdfShown != null) _pdfView!.Focus();
        else ReaderView.Focus();
    }

    private static string PdfIssueText(PdfIssue issue) => issue switch
    {
        PdfIssue.Invalid => "文件内容不是 PDF。",
        PdfIssue.Damaged => "PDF 文件不完整或已损坏。",
        PdfIssue.Locked => "这份 PDF 需要密码，请用其他应用打开。",
        PdfIssue.Restricted => "这份 PDF 的保护方式不受支持。",
        PdfIssue.Actions => "为保护安全，无法在此打开包含主动操作的 PDF。",
        PdfIssue.Forms => "无法完整保留这份 PDF 的表单外观，请用其他应用打开。",
        PdfIssue.Attachments => "这份 PDF 包含嵌入文件，请用其他应用打开。",
        PdfIssue.Runtime => "PDF 阅读组件不可用，请重新安装 Glancy。",
        PdfIssue.Render => "无法显示此页，请按 F5 重试。",
        _ => "无法确认这份 PDF 可以安全显示，请用其他应用打开。"
    };

    private async Task LoadPdf(string path, int loadId, CancellationToken token, bool keep, bool automatic,
        FileRevision? expected)
    {
        bool same = DocumentPaths.Comparer.Equals(path, _documentPath);
        var original = same ? PdfShown : null;
        var records = Host.Positions;
        long generation = records.Generation;
        var initial = PdfLocation.Start(0, new(Host.Settings.FitPage ? PageMode.Page : PageMode.Width));
        string error = "文件正在更新，请稍后重试。";
        try
        {
            if (!same)
            {
                await records.Pending.WaitAsync(token);
                if (records.Fault == DataFault.None && generation == records.Generation)
                    initial = PdfLocation.From(records.Value.Find(path)) ?? initial;
            }
            for (int attempt = 0; attempt <= 3; attempt++)
            {
                if (attempt > 0) await Task.Delay(70 << (attempt - 1), token);
                var epoch = Volatile.Read(ref _watchEpoch);
                var data = await Task.Run(() => Utf8DocumentReader.ReadSnapshot(path, token, expected), token);
                token.ThrowIfCancellationRequested();
                DiagOnOpeningStep(loadId, "bytes");
                if (data.Status != DocumentReadStatus.Read)
                {
                    error = data.Status == DocumentReadStatus.Empty ? "这份文件是空的。" :
                        ReadingSession.ReadError(data.Status, loadId).Feedback;
                    if (expected.HasValue) break;
                    if (data.Status == DocumentReadStatus.Changed ||
                        same && data.Status is DocumentReadStatus.Missing or DocumentReadStatus.Empty) continue;
                    break;
                }
                PdfDisplay? incoming = null;
                try
                {
                    if (automatic && original != null && await Task.Run(() => original.SameContent(data.Bytes), token))
                    {
                        if (!_session.IsCurrent(loadId)) return;
                        if (epoch != Volatile.Read(ref _watchEpoch)) continue;
                        if (IdentityChanged(loadId, data.Revision)) break;
                        if (LinkedPage(loadId) is { } page)
                        {
                            _requestedPage = null;
                            if (page > original.Pages.Count)
                                LinkRangeError(original.Pages.Count);
                            else
                                _pdfView!.Navigate(page - 1);
                        }
                        FinishOpening();
                        StartMonitoring(path, data.Revision);
                        return;
                    }
                    incoming = await PdfDisplay.Open(data.Bytes, token);
                    DiagOnOpeningStep(loadId, "model");
                    while (_session.IsCurrent(loadId))
                    {
                        var request = LinkedPage(loadId);
                        var historyCurrent = generation == records.Generation;
                        var at = original?.Pages.Capture() ?? (historyCurrent ? initial :
                            PdfLocation.Start(0, new(Host.Settings.FitPage ? PageMode.Page : PageMode.Width)));
                        var count = incoming.Pages.Count;
                        bool validPage = request is >= 1 && request <= count;
                        var target = validPage ? PdfLocation.Start(request!.Value - 1, at.Zoom) : at;
                        var viewport = PdfViewport();
                        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
                        await incoming.Prepare(target, viewport, dpi, token);
                        DiagOnOpeningStep(loadId, "raster");
                        if (_hasDocument) await Dispatcher.Yield(DispatcherPriority.Background);
                        if (!await Task.Run(() => DocumentMonitor.Matches(path, data.Revision), token) ||
                            same && epoch != Volatile.Read(ref _watchEpoch))
                        {
                            error = "文件正在更新，请稍后重试。";
                            break;
                        }
                        if (!_session.IsCurrent(loadId)) return;
                        if (IdentityChanged(loadId, data.Revision)) break;
                        if (request != LinkedPage(loadId) ||
                            original != null && original.Pages.Capture() != at || viewport != PdfViewport() ||
                            VisualTreeHelper.GetDpi(this).DpiScaleX != dpi) continue;
                        if (!same && historyCurrent && generation != records.Generation)
                            continue;
                        FinishOpening();
                        _requestedPage = null;
                        if (!same) CommitPosition();
                        DiagOnOpeningStep(loadId, "build");
                        PresentPdf(path, incoming, same);
                        DiagOnOpeningStep(loadId, "commit");
                        incoming = null;
                        StartMonitoring(path, data.Revision);
                        if (!same) RegisterShown(path);
                        if (validPage)
                        {
                            ReadingAction();
                            PositionMoved();
                            HideFeedback();
                        }
                        else if (request.HasValue)
                            LinkRangeError(count);
                        else if (!validPage && at.Page >= count)
                            ShowFeedback("页数已减少，已到最后一页。", "Fewer pages now. Moved to the last page.");
                        else HideFeedback();
                        return;
                    }
                }
                catch (PdfException e)
                {
                    error = PdfIssueText(e.Issue);
                    if (!same || e.Issue is not (PdfIssue.Invalid or PdfIssue.Damaged or PdfIssue.Unsupported))
                        break;
                }
                finally
                {
                    if (incoming != null) await incoming.DisposeAsync();
                }
            }
        }
        catch (OperationCanceledException) { return; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException
            or ArgumentException or NotSupportedException or OverflowException)
        {
            error = PdfIssueText(PdfIssue.Unsupported);
        }
        if (!_session.IsCurrent(loadId)) return;
        FinishOpening();
        _requestedPage = null;
        _registration = null;
        if (!keep) ShowOpenSurface();
        ShowLoadIssue(path, error, false);
    }

    private Size PdfViewport()
    {
        var width = ReaderHost.ActualWidth > 0 ? ReaderHost.ActualWidth : ActualWidth;
        var height = ReaderHost.ActualHeight > 0 ? ReaderHost.ActualHeight : ActualHeight - 52;
        if (!_hasDocument && Host.Settings.RememberOutline && Host.Settings.OutlineOpen && width >= 705)
            width -= Math.Min(_sideWidth, width - 485) + 10;
        if (!_hasDocument) height -= (width <= 555 ? 48 : 52) - DocumentBar.Height;
        return new(Math.Max(1, width), Math.Max(1, height));
    }

    private void PresentPdf(string path, PdfDisplay incoming, bool same)
    {
        bool focus = !_hasDocument || ReaderView.IsKeyboardFocusWithin;
        StopRestore();
        EndImages();
        _position.Commit(false, null);
        _captureTimer.Stop();
        StopDrag();
        CancelProjection();
        _joined = null;
        UnhookDocumentScroll();
#if GLANCY_LONG_READING
        ResetSegments();
#endif
        _selectionOwner = null;
        ReaderView.Document = null;
        ReaderView.Visibility = Visibility.Collapsed;
        EndFences();
        BeginDiagrams();
        _reading = null;
        _bound = null;
        if (!same) CloseFind(true);
        else CancelFind();
        _pdfCopy?.Cancel();
        if (_pdfView == null)
        {
            Deactivated += (_, _) =>
            {
                _pdfCopy?.Cancel();
                ++_bookmarkRequest;
            };
            _pdfView = new PdfView { ZoomWheel = ZoomWheel };
            _pdfView.Moved = PdfMoved;
            _pdfView.SelectionChanged = () =>
            {
                _pdfCopy?.Cancel();
                UserIntervened();
            };
            _pdfView.LoadError = err => ShowFeedback(PdfIssueText(err.Issue));
            _pdfView.MouseRightButtonUp += (_, e) =>
            {
                if (PdfShown?.Book.CanCopy != true) return;
                e.Handled = true;
                _pdfView.Focus();
                OpenCopyMenu();
            };
            _pdfScroll = new ScrollViewer
            {
                Content = _pdfView, CanContentScroll = true, Focusable = false,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Template = (ControlTemplate)FindResource("PdfScroller"),
                PanningMode = PanningMode.Both
            };
            ReaderHost.Children.Insert(1, _pdfScroll);
        }
        _hasDocument = true;
        _documentPath = path;
        _pdfScroll!.Visibility = Visibility.Visible;
        _pdfView.SetDisplay(incoming);
        PdfLanguage();
        ShowDocumentHeader(MarkdownPath.DisplayName(path));
        Host.UpdateCaptions();
        ResetOutline(same);
        if (Finding) FindPdf(refresh: true);
        if (focus && IsActive) _pdfView.Focus();
    }

    private void LeavePdf()
    {
        if (_pdfView == null) return;
        _pdfCopy?.Cancel();
        _pdfView.SetDisplay(null);
        _pdfScroll!.Visibility = Visibility.Collapsed;
        PdfLanguage();
    }

    private void PdfMoved(bool user)
    {
        if (PdfShown is not { } shown) return;
        if (user)
        {
            _requestedPage = null;
            UserIntervened();
            ReadingAction();
            PositionMoved();
        }
        DocumentBar.BorderThickness = new Thickness(0, 0, 0, shown.Pages.Y > .5 ? 1 : 0);
        PageStatus();
        _chapterPages?.MoveTo(shown.Pages.Current);
        AvoidPdfMatch();
        TrackChapter();
    }

    private async void CopyPdf(ReadingRange range, bool hit)
    {
        if (PdfShown is not { Book.CanCopy: true } shown || range.IsEmpty) return;
        if (!IsActive) return;
        _pdfCopy?.Cancel();
        var sequence = GetClipboardSequenceNumber();
        using var job = _pdfCopy = CancellationTokenSource.CreateLinkedTokenSource(shown.Lifetime);
        try
        {
            var text = await shown.Book.SelectedText(range, job.Token);
            if (!Alive || !IsActive || job.IsCancellationRequested || shown != PdfShown ||
                sequence != GetClipboardSequenceNumber() ||
                (hit ? CurrentHit != range : _pdfView!.Selection != range)) return;
            if (text == null || !Copy(text)) ShowFeedback("未能复制，请重试。");
        }
        catch (OperationCanceledException) { }
        catch (PdfException)
        {
            if (!job.IsCancellationRequested && shown == PdfShown) ShowFeedback("未能复制，请重试。");
        }
        finally
        {
            if (job == _pdfCopy) _pdfCopy = null;
        }
    }
}

using System.Windows.Input;
using Glancy.Pdf;
using Glancy.Reading;
using static Glancy.View.Ui;

namespace Glancy;

public partial class ReaderWindow
{
    private (int Page, PdfRect Hit)? _revealedBox;
    private TextAccess? _pdfAccess;

    private void AvoidPdfMatch()
    {
        if (!Finding || _revealedBox is not { } box || PdfShown is not { } display) return;
        DockFinder(display.Pages.UnderFinder(box.Page, box.Hit, Finder.ActualWidth + 14, display.Sheet(box.Page)));
    }

    private CancellationTokenSource? _pdfReveal;
    private bool CanCopyPdf => PdfShown?.Book.CanCopy == true &&
        (!_pdfView!.Selection.IsEmpty || CurrentHit != null);

    private string? PdfFindStatus()
    {
        if (PdfShown == null) return null;
        if (!PdfShown.Book.CanCopy) return T("不允许查找", "Search restricted");
        return _pdfAccess switch
        {
            TextAccess.Empty => T("无可搜索文本", "No searchable text"),
            TextAccess.Unreadable when _marks.Matches.Count == 0 => T("提取失败", "Text unavailable"),
            _ => null
        };
    }

    private async void FindPdf(bool refresh = false)
    {
        CancelFind();
        var term = Query.Text.Trim();
        if (PdfShown is not { } display || !Finding || _composing || term.Length == 0 || !display.Book.CanCopy)
        {
            UpdateFindStatus();
            return;
        }
        var movement = _findMovement;
        var job = _findJob = new CancellationTokenSource();
        var token = job.Token;
        UpdateFindStatus();
        bool Current() => !token.IsCancellationRequested && job == _findJob && Alive && Finding && display == PdfShown;
        bool revealed = false;
        var dispatcher = Dispatcher;
        void First(ReadingRange hit) => dispatcher.InvokeAsync(() =>
        {
            if (!Current() || movement != _findMovement) return;
            revealed = true;
            _pdfView!.SetFind([hit], 0);
            RevealPdfHit(hit);
        });
        PdfResult result;
        try
        {
            if (!refresh) await Task.Delay(65, token);
            result = await display.Book.Find(term, display.Pages.Current, token, refresh ? null : First);
        }
        catch (OperationCanceledException) { return; }
        catch (PdfException) { result = new(TextAccess.Unreadable, [], -1); }
        if (!Current()) return;
        _findJob = null;
        job.Dispose();
        _pdfAccess = result.Access;
        _marks.Matches = result.Matches;
        // A replacement never silently promotes a new match to a copy target.
        _marks.Current = !refresh && (revealed || movement == _findMovement) ? result.Current : -1;
        _pdfView!.SetFind(_marks.Matches, _marks.Current);
        UpdateFindStatus();
        if (result.Access == TextAccess.Unreadable && result.Matches.Count != 0)
            ShowFeedback("部分页面无法提取文字。", "Text is unavailable on some pages.");
        if (!revealed && CurrentHit is { } hit)
            RevealPdfHit(hit);
        CommandManager.InvalidateRequerySuggested();
    }

    private async void RevealPdfHit(ReadingRange hit)
    {
        if (PdfShown is not { } display) return;
        _pdfReveal?.Cancel();
        using var reveal = _pdfReveal = new();
        try
        {
            var bounds = await _pdfView!.Reveal(hit, reveal.Token);
            if (reveal.IsCancellationRequested || PdfShown != display || bounds == null) return;
            _revealedBox = (hit.Start.Block, bounds.Value);
            AvoidPdfMatch();
            ReadingAction();
            PositionMoved();
        }
        catch (OperationCanceledException) { }
        catch (PdfException)
        {
            if (!reveal.IsCancellationRequested && PdfShown == display)
                ShowFeedback("未能定位这段文字。", "Could not locate this text.");
        }
        finally
        {
            if (_pdfReveal == reveal) _pdfReveal = null;
        }
    }
}
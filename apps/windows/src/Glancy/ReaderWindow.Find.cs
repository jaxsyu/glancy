using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using Glancy.Reading;
using Glancy.View;
using static Glancy.View.Ui;
using SearchResults = Glancy.Reading.TextSearch;

namespace Glancy;

public partial class ReaderWindow
{
    private CancellationTokenSource? _findJob;
    private bool _composing;
    private bool _settingQuery;
    private bool _followingHit;
    private bool _waitingFirst;
    private bool _firstIntent;
    private long _findMovement;
    private RestoreRequest? _findPlacement;
    private (ReadingDocument Model, ReadingRange Hit)? _originalHit;
    // A flyout or a compact outline obscures the toolbar, not the search
    // session. Hidden keeps the measured width used for hit positioning.
    private bool Finding => Finder.Visibility != Visibility.Collapsed;

    private void SyncFindLayer()
    {
        if (Finding)
            Finder.Visibility = _fly != Fly.None || _overlay ? Visibility.Hidden : Visibility.Visible;
    }

    private ReadingRange? CurrentHit => _findJob == null && !_composing &&
        (uint)_marks.Current < (uint)_marks.Matches.Count ? _marks.Matches[_marks.Current] : null;

    private void HookFind()
    {
        Finder.IsVisibleChanged += (_, _) =>
        {
            if (Finder.IsVisible) CloseReaderHint();
        };
        Finder.IsKeyboardFocusWithinChanged += (_, _) => FindLine.Visibility =
            Finder.IsKeyboardFocusWithin ? Visibility.Visible : Visibility.Collapsed;
        Query.TextChanged += (_, _) =>
        {
            if (!_settingQuery && !_composing && Finding)
                FindText();
        };
        TextCompositionManager.AddPreviewTextInputStartHandler(Query, (_, e) =>
        {
            if (e.TextComposition.AutoComplete == TextCompositionAutoComplete.On)
                return;
            _composing = true;
            CancelFind();
            UpdateFindStatus();
        });
        Query.AddHandler(TextCompositionManager.PreviewTextInputEvent, new TextCompositionEventHandler((_, _) =>
        {
            if (!_composing)
                return;
            _composing = false;
            // TextBox commits the composed text after the preview event.
            Dispatcher.InvokeAsync(() =>
            {
                if (Finding && !_composing && _findJob == null)
                    FindText();
            }, DispatcherPriority.Input);
        }), true);
        Query.LostKeyboardFocus += (_, _) =>
        {
            if (!_composing)
                return;
            _composing = false;
            if (Finding)
                FindText();
        };
        ReaderHost.SizeChanged += (_, _) => QueueFindReveal();
        Closed += (_, _) => CancelFind();
        FindLanguage();
    }

    private void FindLanguage()
    {
        if (_marks == null)
            return;
        FindHint.Text = T("查找", "Find");
        AutomationProperties.SetName(Query, T("在文档中查找", "Find in document"));
        void LabelAction(Button button, string title)
        {
            AutomationProperties.SetName(button, title);
            button.ToolTip = title;
        }
        LabelAction(ClearFind, T("清空查找", "Clear search"));
        LabelAction(PreviousHit, T("上一处", "Previous match") + " (Shift+F3)");
        LabelAction(NextHit, T("下一处", "Next match") + " (F3)");
        LabelAction(EndFind, T("结束查找", "Close find") + " (Esc)");
        UpdateFindStatus();
    }

    private void UpdateFindStatus()
    {
        bool pending = _findJob != null || _composing;
        var count = _marks.Matches.Count;
        var current = _marks.Current;
        var empty = string.IsNullOrWhiteSpace(Query.Text);
        ClearFind.Visibility = Query.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        FindHint.Visibility = Query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        PreviousHit.IsEnabled = NextHit.IsEnabled = !pending && count != 0;
        string message = PdfFindStatus() ?? (empty ? "" : pending ? T("正在查找…", "Searching…") :
            count == 0 ? T("无匹配", "No matches") :
            current >= 0 ? $"{current + 1} / {count}" :
            T($"共 {count} 处", count == 1 ? "1 match" : $"{count} matches"));
        if (FindCount.Text != message)
        {
            FindCount.Text = message;
            FindCount.ToolTip = message.Length == 0 ? null : message;
            if (Finding && AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
                UIElementAutomationPeer.CreatePeerForElement(FindCount)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }

    private bool FindKey(KeyEventArgs e)
    {
        if (!_hasDocument || e.Handled || e.Key == Key.ImeProcessed || _composing)
            return false;
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F)
        {
            OpenFind(useSelection: true);
            return true;
        }
        if (_fly != Fly.None)
            return false;
        if (e.Key == Key.F3 && Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift)
        {
            if (_overlay) ToggleOutline();
            if (!Finding)
                OpenFind(false);
            else
                StepFind(Keyboard.Modifiers == ModifierKeys.Shift);
            return true;
        }
        if (!Finding)
            return false;
        if (e.Key == Key.Escape && !_overlay)
        {
            CloseFind();
            return true;
        }
        if (!Query.IsKeyboardFocused)
            return false;
        if (e.Key == Key.Enter && Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift)
        {
            StepFind(Keyboard.Modifiers == ModifierKeys.Shift);
            return true;
        }
        if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control && Query.SelectionLength == 0)
        {
            if (PdfShown != null && CurrentHit is { } match)
                CopyPdf(match, true);
            else if (_reading != null && CurrentHit is { } hit && !Copy(hit.Text(_reading)))
                ShowFeedback("未能复制，请重试。");
            // Never pass a stale copy command through to the document.
            return true;
        }
        return false;
    }

    private void OnFindAction(object sender, RoutedEventArgs e)
    {
        switch (((Button)sender).Tag as string)
        {
            case "clear": Query.Clear(); break;
            case "end": CloseFind(); return;
            case "next": StepFind(false); break;
            case "previous": StepFind(true); break;
        }
        Query.Focus();
    }

    private void OpenFind(bool useSelection)
    {
        if (_reading == null && PdfShown == null)
            return;
        HideFly();
        if (_overlay)
        {
            _overlay = false;
            ArrangeOutline();
        }
        bool wasOpen = Finding;
        Finder.Visibility = Visibility.Visible;
        SyncExitFocus();
        FindButton.SetResourceReference(BackgroundProperty, "SelectedBrush");
        var term = !useSelection ? null : PdfShown != null ? _pdfView!.ShortSelection :
            SelectionRange() is { } range ? SearchResults.ShortTerm(_reading!, range, _resources?.Folds) : null;
        if (term != null && Query.Text != term)
            Query.Text = term;
        else if (!wasOpen)
            FindText();
        Query.Focus();
        Query.SelectAll();
    }

    private void CloseFind(bool reset = false)
    {
        Finder.Visibility = Visibility.Collapsed;
        _composing = false;
        CancelFind();
        RevealSource(-1);
        EndTemporaryExpansion();
        FindButton.ClearValue(BackgroundProperty);
        if (reset)
        {
            _settingQuery = true;
            try { Query.Clear(); }
            finally { _settingQuery = false; }
        }
        else
            FocusBody();
    }

    private void CancelFind()
    {
        _findJob?.Cancel();
        _findJob?.Dispose();
        _findJob = null;
        _originalHit = null;
        _waitingFirst = false;
        _pdfAccess = null;
        if (PdfShown != null)
        {
            _pdfCopy?.Cancel();
            _pdfView!.SetFind([], -1);
        }
        StopFollowingHit();
        _marks.Current = -1;
        _marks.Matches = [];
        DockFinder(false);
        _marks.InvalidateVisual();
    }

    private void StopFollowingHit()
    {
        _findMovement++;
        _pdfReveal?.Cancel();
        _revealedBox = null;
        _firstIntent = false;
        _followingHit = false;
        if (_findPlacement != null && _pending == _findPlacement)
            StopRestore();
        _findPlacement = null;
    }

    private async void FindText(ReadingDocument? previous = null)
    {
        if (PdfShown != null)
        {
            FindPdf();
            return;
        }
        var restore = previous == null ? null : _originalHit;
        if (previous != null && CurrentHit is { } prior)
            restore = (previous, prior);
        var follow = previous != null && _followingHit;
        var first = previous == null || _waitingFirst;
        var reveal = previous == null || _firstIntent;
        CancelFind();
        var term = Query.Text.Trim();
        if (!Finding || _composing || _reading is not { } model || term.Length == 0)
        {
            if (!_composing && term.Length == 0)
            {
                RevealSource(-1);
                EndTemporaryExpansion();
            }
            UpdateFindStatus();
            return;
        }
        _originalHit = restore;
        _waitingFirst = first;
        _firstIntent = reveal;
        _followingHit = follow;
        var sequence = _position.UserSequence;
        var movement = _findMovement;
        var job = _findJob = new CancellationTokenSource();
        var token = job.Token;
        UpdateFindStatus();
        try
        {
            if (previous == null)
            {
                if (model.SourceText.Length > 64 * 1024)
                    await Task.Delay(65, token);
                else
                {
                    // Drain queued keystrokes before a short query can start
                    // navigating, mounting tables and expanding disclosures.
                    // A single key needs no fixed delay. Reloads never wait.
                    await Dispatcher.Yield(DispatcherPriority.Background);
                    if (token.IsCancellationRequested) return;
                }
            }
            var (matches, index) = await Task.Run(() =>
            {
                var result = SearchResults.Find(model, term, token);
                int active = restore is { } old ? result.Restore(old.Model, old.Hit, model, token) :
                    first && result.Count > 0 ? 0 : -1;
                return (result, active);
            }, token);
            if (token.IsCancellationRequested || _findJob != job || !ReferenceEquals(_reading, model) || !Finding || !Alive)
                return;
            _findJob = null;
            job.Dispose();
            _originalHit = null;
            _waitingFirst = false;
            _marks.Matches = matches;
            _marks.Current = index;
            if (_math != null) QueueFences();
            if (matches.Count == 0 || index < 0) RevealSource(-1);
            _marks.InvalidateVisual();
            UpdateFindStatus();
            if (first && reveal && sequence == _position.UserSequence && movement == _findMovement)
                RevealHit();
            else if (_followingHit && index >= 0)
            {
                // A changed summary prevents inheriting its old open state.
                // Only a still-followed, reliably mapped match may reopen it.
                if (_resources?.Folds?.Hidden(model.Blocks[matches[index].Start.Block].Html?.Owner) == true)
                    RevealHit();
                else
                {
                    RevealSource(matches[index].Start.Block);
                    QueueFindReveal();
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private void StepFind(bool backwards)
    {
        if (_findJob != null || _marks.Matches.Count == 0)
            return;
        if (_marks.Current < 0 && PdfShown != null)
            _marks.Current = SearchResults.FromView(_marks.Matches, new(PdfShown.Pages.Current, 0), backwards);
        else if (_marks.Current < 0 && _bound != null && _bound.BlockRoots.Count > 0)
        {
            var point = new Point(_bound.Document.PagePadding.Left + 1, 1);
            var top = SelectionHit.Nearest(_bound, point) ??
                new ReadingPoint(_bound.First + SelectionHit.BlockAt(_bound, point.Y), 0);
            _marks.Current = SearchResults.FromView(_marks.Matches, top, backwards);
        }
        else
            _marks.Current = SearchResults.Step(_marks.Current, _marks.Matches.Count, backwards);
        UpdateFindStatus();
        _marks.InvalidateVisual();
        RevealHit();
    }

    private void RevealHit()
    {
        if (CurrentHit is not { } hit)
            return;
        if (PdfShown != null)
        {
            _pdfCopy?.Cancel();
            _pdfView!.SetFind(_marks.Matches, _marks.Current);
            RevealPdfHit(hit);
            return;
        }
        // WPF can leave the inactive selection adorner at its old screen
        // coordinates after a programmatic scroll. Keep the original logical
        // range and paint it through the same viewport overlay as Find.
        if (_joined == null && SelectionRange() is { IsEmpty: false } manual)
            SetJoined(manual);
        RevealSummary(hit.Start);
        RevealSource(hit.Start.Block);
        GoToText(hit.Start, (Viewport()?.Height ?? ReaderHost.ActualHeight) * .34);
        _findPlacement = _pending;
        _followingHit = true;
        QueueFindReveal();
    }

    private DispatcherOperation? _revealCheck;
    private void QueueFindReveal()
    {
        if (_revealCheck != null || !_followingHit || CurrentHit == null)
            return;
        _revealCheck = Dispatcher.InvokeAsync(() =>
        {
            _revealCheck = null;
            if (_followingHit && Alive && CurrentHit is { } hit && _bound != null && _bound.Contains(hit.Start.Block))
            {
                RevealColumn(hit);
                // The first paint can race a FlowDocument reformat, e.g.
                // after a disclosure opens. Paint at the final placement
                // even if the horizontal offset did not have to change.
                _marks.InvalidateVisual();
            }
        }, DispatcherPriority.Loaded);
    }

    private void DockFinder(bool below)
    {
        Finder.VerticalAlignment = below ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        SyncExitFocus();
        Finder.Margin = new Thickness(10, below ? 0 : _focusMode ? 8 : 53 - DocumentBar.Height, 14, below ? 10 : 0);
        Notices.Margin = new Thickness(0, 0, 0, below ? Finder.Height + Finder.Margin.Bottom : 0);
    }

    private void RevealColumn(ReadingRange hit)
    {
        if (_bound == null || !TextMarks.TrySurface(_bound.RootAt(hit.Start.Block), ReaderView,
            out var paragraph, out var owner, out var host))
            return;
        Rect left;
        double end;
        if (InlineMap.Of(paragraph).At(hit.Start.Offset) is InlineUIContainer { Child: FrameworkElement image })
        {
            if (!image.IsArrangeValid || !image.IsVisible || !owner.IsAncestorOf(image))
                return;
            left = new Rect(image.TranslatePoint(default, owner), image.RenderSize);
            end = left.Right;
        }
        else
        {
            var a = SelectionCopy.PointerAt(paragraph, hit.Start.Offset);
            var b = SelectionHit.Boundary(paragraph, hit.End.Offset, true);
            if (a == null || !a.HasValidLayout || !b.HasValidLayout)
                return;
            left = a.GetCharacterRect(LogicalDirection.Forward);
            var right = b.GetCharacterRect(LogicalDirection.Backward);
            if (left.IsEmpty || right.IsEmpty)
                return;
            end = right.Top > left.Bottom - .5 ? left.Right : right.Right;
        }
        var position = owner.TranslatePoint(left.Location, Surface);
        DockFinder(position.Y >= -1 && position.Y < 52 && (host != null ||
            position.X + Math.Abs(end - left.X) > Surface.ActualWidth - Finder.ActualWidth - 18));
        if (host == null || ClientOf(host) is not { } client || client.ViewportWidth < 1 ||
            !host.IsArrangeValid || client.ExtentWidth <= client.ViewportWidth)
            return;
        var start = Math.Min(left.X, end);
        var width = Math.Abs(end - left.X);
        var inset = TableLayout.For(paragraph) != null ? TableColumns.FadeWidth : 13;
        var x = TableColumns.Reveal(start, width, client.HorizontalOffset, client.ViewportWidth,
            client.ExtentWidth - client.ViewportWidth, TableLayout.Pinned(owner), inset);
        if (x != client.HorizontalOffset) client.SetHorizontalOffset(x);
    }
}

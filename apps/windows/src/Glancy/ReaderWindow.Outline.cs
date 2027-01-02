using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Glancy.Pdf;
using Glancy.Reading;
using Glancy.View;
using static Glancy.View.Ui;

namespace Glancy;

public partial class ReaderWindow
{
    internal sealed class ChapterRow(OutlineEntry entry, bool folded) : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        internal OutlineEntry Entry => entry;
        public string Name => entry.Title;
        public bool Root => entry.Depth == 0;
        public Thickness Space => new(0, 0, 0, Root ? 6 : 3);
        public Thickness Indent => new(3 + 13 * Math.Min(entry.Depth, 6), 0, 0, 0);
        public Visibility HasFold => entry.HasChildren ? Visibility.Visible : Visibility.Hidden;
        public string Action => (folded ? T("展开", "Expand") : T("折叠", "Collapse")) + " " + Name;
        public double Angle => folded ? -90 : 0;
        public string Status => !Marked ? "" : IsAncestor
            ? T("包含当前章节", "Contains the current section") : T("当前章节", "Current section");
        public bool Marked { get; private set; }
        public bool IsAncestor { get; private set; }
        // Both binding notifications and ScrollIntoView can run layout and
        // report a newer chapter before the previous update returns.
        internal static bool SetCurrent(ref ChapterRow? current, ChapterRow? next, bool ancestor)
        {
            var previous = current;
            current = next;
            if (previous != next) previous?.Mark(false, false);
            if (current != next) return false;
            next?.Mark(true, ancestor);
            return previous != next && current == next;
        }

        private void Mark(bool selected, bool ancestor)
        {
            if (Marked == selected && IsAncestor == ancestor)
                return;
            Marked = selected;
            IsAncestor = ancestor;
            PropertyChanged?.Invoke(this, new(null));
        }
    }

    private bool _pinned;
    private bool _overlay, _overlayFromFind;
    private bool _browsing;
    private bool _focusChapters;
    private string? _resumeChapter;
    private double _sideWidth = 210;
    private readonly HashSet<string> _folds = new(StringComparer.Ordinal);
    private readonly Dictionary<int, ChapterRow> _rows = [];
    private ChapterRow? _marked;
    private OutlineIndex? _outline;
    private Task<OutlineIndex>? _indexTask;
    private CancellationTokenSource? _outlineLife;
    private IReadOnlyList<PdfBookmark> _bookmarks = [];
    private BookmarkPages? _chapterPages;
    private long _bookmarkRequest;
    private bool Narrow => Surface.ActualWidth < 705;

    private void HookOutline()
    {
        Surface.SizeChanged += (_, _) => ArrangeOutline();
        OutlineShade.MouseDown += (_, e) => { e.Handled = true; ToggleOutline(); };
        Chapters.PreviewMouseWheel += (_, _) => _browsing = true;
        Chapters.PreviewMouseDown += (_, _) => _browsing = true;
        Splitter.DragDelta += (_, e) => ResizeOutline(SidePanel.ActualWidth + e.HorizontalChange);
        Splitter.MouseDoubleClick += (_, e) => { ResizeOutline(210); e.Handled = true; };
        Splitter.PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers is not (ModifierKeys.None or ModifierKeys.Shift) ||
                e.Key is not (Key.Left or Key.Right or Key.Home or Key.End or Key.Enter)) return;
            int step = Keyboard.Modifiers == ModifierKeys.Shift ? 10 : 1;
            ResizeOutline(e.Key switch
            {
                Key.Home => 176,
                Key.End => 320,
                Key.Enter => 210,
                Key.Left => SidePanel.ActualWidth - step,
                _ => SidePanel.ActualWidth + step
            });
            e.Handled = true;
        };
    }

    private void ResizeOutline(double width)
    {
        _sideWidth = Math.Clamp(width, 176, Math.Max(176, Math.Min(320, Surface.ActualWidth - 485)));
        ArrangeOutline();
    }

    private void OutlineLanguage()
    {
        SideTitle.Text = PdfShown == null ? T("目录", "Outline") : T("书签", "Bookmarks");
        AutomationProperties.SetName(Chapters, SideTitle.Text);
        AutomationProperties.SetName(Splitter, T("调整目录宽度", "Resize outline"));
        var help = T("方向键微调，Shift 加速，Home / End 到边界，Enter 或双击还原",
            "Arrows adjust, Shift for larger steps, Home / End for limits, Enter or double-click to reset");
        Splitter.ToolTip = help;
        AutomationProperties.SetHelpText(Splitter, help);
        var locate = T("定位到当前章节", "Locate current section");
        LocateHeading.ToolTip = locate;
        AutomationProperties.SetName(LocateHeading, locate);
        if (_outline != null)
            PopulateChapters((Chapters.SelectedItem as ChapterRow)?.Entry.Index, Chapters.IsKeyboardFocusWithin);
        else
            OutlineHint.Text = PdfShown == null ? T("正在读取目录…", "Loading outline…") :
                T("正在读取书签…", "Loading bookmarks…");
    }

    private void ClearOutline()
    {
        _outlineLife?.Cancel();
        _outlineLife?.Dispose();
        _outlineLife = null;
        _indexTask = null;
        _bookmarks = [];
        _chapterPages = null;
        _bookmarkRequest++;
        _outline = null;
        _marked = null;
        _rows.Clear();
        Chapters.ItemsSource = null;
    }

    private void ResetOutline(bool samePath)
    {
        var focus = samePath && Chapters.IsKeyboardFocusWithin;
        _resumeChapter = samePath && (focus || _browsing)
            ? (Chapters.SelectedItem as ChapterRow)?.Entry.Anchor ?? _resumeChapter : null;
        ClearOutline();
        if (focus)
            Chapters.Focus();
        if (!samePath)
        {
            _folds.Clear();
            _pinned = Host.Settings.RememberOutline && Host.Settings.OutlineOpen;
            _overlay = _browsing = _focusChapters = false;
        }
        LocateHeading.IsEnabled = false;
        OutlineLanguage();
        ArrangeOutline();
    }

    private void ToggleOutline()
    {
        if (!_hasDocument)
            return;
        var show = Sidebar.Visibility != Visibility.Visible;
        bool restoreQuery = _overlay && _overlayFromFind;
        bool fromQuery = Query.IsKeyboardFocused || (OutlineButton.IsKeyboardFocused &&
                InputManager.Current.MostRecentInputDevice is MouseDevice &&
                _beforeMenu?.TryGetTarget(out var prior) == true && prior == Query);
        _beforeMenu = null;
        if (_focusMode)
            ToggleFocus();
        if (Narrow)
        {
            _overlay = show;
            _overlayFromFind = show && fromQuery;
        }
        else
        {
            _pinned = show;
            if (Host.Settings.RememberOutline && Host.Settings.OutlineOpen != _pinned)
                Host.ApplyOptions(Host.Settings with { OutlineOpen = _pinned });
        }
        _browsing = false;
        _focusChapters = show;
        _resumeChapter = null;
        ArrangeOutline();
        if (Sidebar.Visibility != Visibility.Visible)
        {
            if (!restoreQuery || !Query.IsVisible || !Query.Focus()) FocusBody();
        }
        else if (_outline != null)
        {
            LocateChapter();
            _focusChapters = false;
        }
        else
            Chapters.Focus();
    }

    private void ArrangeOutline()
    {
        bool compact = Narrow;
        if (!compact || _focusMode)
            _overlay = false;
        if (!_overlay) _overlayFromFind = false;
        SyncFindLayer();
        bool shown = _hasDocument && !_focusMode && (compact ? _overlay : _pinned);
        var width = Math.Max(176, Math.Min(_sideWidth, compact ? 310 : Surface.ActualWidth - 485));
        ReaderHost.Margin = new Thickness(shown && !compact ? width + 10 : 0, 0, 0, 0);
        OutlineShade.Visibility = shown && compact ? Visibility.Visible : Visibility.Collapsed;
        Splitter.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        if (!shown && Sidebar.IsKeyboardFocusWithin && IsActive && (ReaderView.IsVisible || PdfShown != null))
            FocusBody();
        Sidebar.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        if (shown)
        {
            SidePanel.Width = width;
            SidePanel.SetResourceReference(BackgroundProperty, compact ? "PanelBrush" : "AsideBrush");
            OutlineButton.SetResourceReference(BackgroundProperty, "SelectedBrush");
            if (_indexTask == null)
                LoadOutline();
            else
                TrackChapter();
        }
        else
        {
            OutlineButton.ClearValue(BackgroundProperty);
            _focusChapters = false;
        }
    }

    private async void LoadOutline()
    {
        var model = _reading;
        var pdf = PdfShown;
        if (model == null && pdf == null) return;
        _outlineLife = new();
        var token = _outlineLife.Token;
        IReadOnlyList<PdfBookmark> bookmarks = [];
        BookmarkPages? pages = null;
        _indexTask = Task.Run(async () =>
        {
            if (pdf == null) return OutlineIndex.Create(model!, token);
            bookmarks = await pdf.Book.Bookmarks(token);
            pages = new(bookmarks);
            return new OutlineIndex(bookmarks.Select((b, i) => new SectionTitle(b.Title, b.Depth + 1, i)), bookmarks.Count);
        }, token);
        try
        {
            var tree = await _indexTask;
            if (token.IsCancellationRequested)
                return;
            _outline = tree;
            _bookmarks = bookmarks;
            _chapterPages = pages;
            if (_folds.Count > 0)
                _folds.IntersectWith(tree.Entries.Select(x => x.Anchor));
            var resume = _resumeChapter is { } key ? tree.ByAnchor(key) : null;
            _resumeChapter = null;
            PopulateChapters(resume == null ? null : tree.VisibleAncestor(resume.Index, _folds, false),
                Chapters.IsKeyboardFocusWithin);
            if (_focusChapters && Chapters.IsKeyboardFocusWithin)
                LocateChapter();
            _focusChapters = false;
        }
        catch (OperationCanceledException) { }
        catch (PdfException)
        {
            if (!token.IsCancellationRequested)
                OutlineHint.Text = T("无法读取书签", "Could not load bookmarks");
        }
    }

    private int CurrentChapter()
    {
        if (PdfShown is { } pdf)
            return _chapterPages?.MoveTo(pdf.Pages.Current) ?? -1;
        if (_outline == null || _bound == null || _bound.BlockRoots.Count == 0 || !ReaderView.IsArrangeValid)
            return -1;
        var block = _bound.First + SelectionHit.BlockAt(_bound, 36);
        return _outline.Current(block);
    }

    private void PopulateChapters(int? focus = null, bool moveFocus = false)
    {
        if (_outline == null)
            return;
        _rows.Clear();
        _marked = null;
        var rows = _outline.Visible(_folds).Select(e => new ChapterRow(e, _folds.Contains(e.Anchor))).ToList();
        foreach (var row in rows)
            _rows.Add(row.Entry.Index, row);
        Chapters.ItemsSource = rows;
        LocateHeading.IsEnabled = rows.Count != 0;
        OutlineHint.Text = rows.Count != 0 ? "" : PdfShown == null ? T("此文档没有标题", "No headings in this document")
            : T("此 PDF 没有书签", "No bookmarks in this PDF");
        TrackChapter();
        if (focus.HasValue && _rows.TryGetValue(focus.Value, out var target))
            BrowseTo(target, moveFocus);
    }

    private void TrackChapter()
    {
        if (_outline == null || Sidebar.Visibility != Visibility.Visible || PdfShown == null && !ReaderView.IsArrangeValid)
            return;
        var index = CurrentChapter();
        var visible = _outline.VisibleAncestor(index, _folds, false);
        var row = _rows.GetValueOrDefault(visible);
        if (ChapterRow.SetCurrent(ref _marked, row, visible != index) &&
            row != null && !_browsing && !Chapters.IsKeyboardFocusWithin)
            Chapters.ScrollIntoView(row);
    }

    private void OnLocateHeading(object sender, RoutedEventArgs e) => LocateChapter();

    private void LocateChapter()
    {
        _browsing = false;
        if (_outline == null || _rows.Count == 0)
        {
            Chapters.Focus();
            return;
        }
        var index = Math.Max(0, CurrentChapter());
        if (!_rows.ContainsKey(index))
        {
            _outline.VisibleAncestor(index, _folds, true);
            PopulateChapters();
        }
        if (_rows.TryGetValue(index, out var row))
            BrowseTo(row, true);
    }

    private void BrowseTo(ChapterRow row, bool focus)
    {
        Chapters.SelectedItem = row;
        Chapters.ScrollIntoView(row);
        if (!focus)
            return;
        Chapters.Focus();
        Dispatcher.InvokeAsync(() =>
        {
            if (Chapters.IsKeyboardFocusWithin && Chapters.SelectedItem == row &&
                Chapters.ItemContainerGenerator.ContainerFromItem(row) is ListBoxItem item)
                item.Focus();
        }, DispatcherPriority.Loaded);
    }

    private void Fold(ChapterRow row)
    {
        if (!row.Entry.HasChildren)
            return;
        _browsing = true;
        if (!_folds.Add(row.Entry.Anchor))
            _folds.Remove(row.Entry.Anchor);
        PopulateChapters(row.Entry.Index, true);
    }

    private void OnFold(object sender, RoutedEventArgs e)
    {
        if (((Button)sender).DataContext is ChapterRow row)
            Fold(row);
    }

    private void OnChapter(object sender, RoutedEventArgs e)
    {
        if (((Button)sender).DataContext is ChapterRow row)
            JumpChapter(row.Entry);
    }

    private void OnChapterKey(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Up or Key.Down or Key.Left or Key.Right or Key.Home or Key.End or Key.Enter or Key.Space)
            || Chapters.Items.Count == 0)
            return;
        _browsing = e.Handled = true;
        if (Chapters.SelectedIndex < 0)
        {
            BrowseTo((ChapterRow)Chapters.Items[e.Key is Key.End or Key.Up ? Chapters.Items.Count - 1 : 0], true);
            return;
        }
        int i = Chapters.SelectedIndex;
        var row = (ChapterRow)Chapters.Items[i];
        switch (e.Key)
        {
            case Key.Home: i = 0; break;
            case Key.End: i = Chapters.Items.Count - 1; break;
            case Key.Up: i--; break;
            case Key.Down: i++; break;
            case Key.Left:
                if (row.Entry.HasChildren && !_folds.Contains(row.Entry.Anchor))
                    Fold(row);
                else if (_rows.TryGetValue(row.Entry.Parent, out var parent))
                    BrowseTo(parent, true);
                return;
            case Key.Right:
                if (!row.Entry.HasChildren)
                    return;
                if (_folds.Contains(row.Entry.Anchor))
                {
                    Fold(row);
                    return;
                }
                i++;
                break;
            case Key.Space: Fold(row); return;
            case Key.Enter: JumpChapter(row.Entry); return;
        }
        BrowseTo((ChapterRow)Chapters.Items[Math.Clamp(i, 0, Chapters.Items.Count - 1)], true);
    }

    private async void JumpChapter(OutlineEntry entry)
    {
        if (_outline == null || (uint)entry.Index >= (uint)_outline.Entries.Count ||
            !ReferenceEquals(entry, _outline.Entries[entry.Index])) return;
        if (PdfShown is { } pdf)
        {
            long request = ++_bookmarkRequest;
            var movement = _findMovement;
            var target = _bookmarks[entry.Block].Target;
            PdfPoint? point = null;
            try
            {
                if (target != null) point = await pdf.Book.Resolve(target, pdf.Lifetime);
            }
            catch (OperationCanceledException) { return; }
            catch (PdfException) { }
            if (!Alive || PdfShown != pdf || request != _bookmarkRequest || movement != _findMovement) return;
            if (point == null || target == null)
            {
                ShowFeedback("这条书签没有有效的文内位置。", "This bookmark has no valid location in the PDF.");
                return;
            }
            _browsing = _overlay = false;
            ArrangeOutline();
            FocusBody();
            _chapterPages?.Choose(entry.Index);
            _pdfView!.Navigate(target.Page, point);
            return;
        }
        _browsing = false;
        _overlay = false;
        ArrangeOutline();
        FocusBody();
        GoToHeading(entry.Block);
    }

    private void GoToHeading(int block) => GoToText(new(block, 0), 24, followHeading: true);

    private void GoToText(ReadingPoint at, double y, bool followHeading = false)
    {
        if (_reading == null || _bound == null || (uint)at.Block >= (uint)_reading.Blocks.Count)
            return;
        UserIntervened();
        ReadingAction();
        if (Segmented)
        {
            var range = _segments.Range.ForNavigation(_segments.Heights, _reading.Blocks.Count,
                at.Block, ReaderHost.ActualHeight);
            if (range != _segments.Range) Mount(range);
        }
        var anchor = LocationMatcher.Capture(_reading, _position.Version, at.Block, at.Offset, y, _type.LineHeight);
        if (followHeading) _position.FollowHeading(anchor);
        Schedule(new RestoreRequest(_position, Destination.Character, anchor));
    }
}

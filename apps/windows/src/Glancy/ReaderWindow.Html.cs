using System.Windows.Documents;
using System.Windows.Threading;
using Glancy.Reading;
using Glancy.View;

namespace Glancy;

public partial class ReaderWindow
{
    private InlineResources? _resources;
    private HtmlPanels? _panels;

    private void RefreshPanels()
    {
        if (_panels == null && _bound?.HasPanels == true)
        {
            _panels = new HtmlPanels(ReaderView, () => _bound, () => _reading);
            ReaderHost.Children.Insert(0, _panels);
        }
        _panels?.InvalidateVisual();
    }

    private Disclosure? SummaryAt(int index) =>
        _reading != null && (uint)index < (uint)_reading.Blocks.Count
            ? _reading.Blocks[index].Html?.Summary : null;

    private void ToggleSummary(Disclosure group)
    {
        if (!Alive || _resources?.Folds is not { } folds || SummaryAt(group.Summary) != group) return;
        UserIntervened();
        ReadingAction();
        folds.Set(group, !folds.Expanded(group));
        RefreshFolds(keepPosition: true);
    }

    private void RevealSummary(ReadingPoint point)
    {
        if (_reading == null || _resources?.Folds is not { } folds ||
            (uint)point.Block >= (uint)_reading.Blocks.Count) return;
        if (folds.Reveal(_reading.Blocks[point.Block].Html?.Owner)) RefreshFolds(keepPosition: false);
    }

    private void EndTemporaryExpansion()
    {
        if (_resources?.Folds?.Finish() == true) RefreshFolds(keepPosition: true);
    }

    private void RefreshSummaryButtons()
    {
        if (_bound == null || _resources?.Folds is not { } folds) return;
        foreach (var root in _bound.BlockRoots)
            if (root is Paragraph { Inlines.FirstInline: InlineUIContainer { Child: DisclosureButton button } })
                button.Update(folds.Expanded(button.Group));
    }

    private void RefreshFolds(bool keepPosition)
    {
        if (_reading == null || _bound == null || _resources?.Folds is not { } folds) return;
        var anchor = keepPosition && _pending == null ? CaptureVisible() : null;
        var selected = SelectionRange();
        RetireHiddenPictures(folds);
#if GLANCY_LONG_READING
        if (Segmented)
        {
            _segments.Heights.ApplyFolds(folds);
            if (_bound.BlockRoots.Count > 2 * SegmentRange.SideLimit + 1)
                Mount(WindowAround(anchor?.BlockIndex ?? CurrentHit?.Start.Block ?? _bound.First));
        }
#endif
        RefreshSummaryButtons();
        if (_bound.UpdateVisibility(_reading, _resources))
        {
            CancelProjection();
            SetSelectionOwner(ReaderView);
            ApplyReaderLayout();
            if (selected is { } range) SetJoined(range);
            _marks.InvalidateVisual();
            QueueImages();
            if (anchor != null)
            {
                var group = _reading.Blocks[anchor.BlockIndex].Html?.Owner;
                while (group != null && folds.Hidden(group))
                {
                    anchor = LocationMatcher.Capture(_reading, _position.Version, group.Summary, 0, 12, _type.LineHeight);
                    group = group.Parent;
                }
                RestoreCharacter(anchor);
            }
        }
#if GLANCY_LONG_READING
        if (Segmented)
        {
            _segments.Measure = true;
            WatchSegmentFrame();
        }
#endif
    }

    private void ClickSummary(Disclosure group)
    {
        Dispatcher.InvokeAsync(() =>
        {
            if (IsActive && !HasSelection && _bound?.Contains(group.Summary) == true) ToggleSummary(group);
        }, DispatcherPriority.Input);
    }
}

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using Glancy.Files;
using Glancy.Reading;
using Glancy.View;
using Microsoft.Win32;
using static Glancy.View.Ui;

namespace Glancy;

public partial class ReaderWindow
{
    private sealed record LinkOrigin(WeakReference<ReaderWindow> Owner, string Path, int Version, long Request)
    {
        internal ReaderWindow? Source => Owner.TryGetTarget(out var source) && source.Alive &&
            DocumentPaths.Comparer.Equals(source.PathInView, Path) ? source : null;
        internal bool Current => Source is { } window && window._position.Version == Version &&
            window._linkRequest == Request;
    }

    private LinkOrigin? _origin;
    private string? _originTarget;
    private ReaderWindow? SourceWindow => DocumentPaths.Comparer.Equals(_documentPath, _originTarget)
        ? _origin?.Source : null;
    private long _linkRequest, _linkVisit;
    private (ReadingMark Mark, Point Location)? _linkPress;
    private (int Load, FileRevision Revision)? _linkIdentity;

    private void RefreshBack()
    {
        if (SourceWindow == null)
        {
            _origin = null;
            _originTarget = null;
        }
        FitHeader();
    }

    private void ReturnToSource()
    {
        if (SourceWindow is { } source)
            App.BringForward(source);
        else
            RefreshBack();
    }

    private ReadingMark? LinkHit(Point point)
    {
        var viewer = ViewerAt(point, out var bar);
        if (bar != null || !viewer.IsArrangeValid) return null;
        return viewer.InputHitTest(ReaderView.TranslatePoint(point, viewer)) switch
        {
            Inline { Tag: ReadingMark mark } => mark,
            FrameworkElement { Tag: ReadingMark mark } => mark,
            _ => null
        };
    }

    private bool StillClick(Point point) => _linkPress is { } press &&
        Math.Abs(point.X - press.Location.X) < SystemParameters.MinimumHorizontalDragDistance &&
        Math.Abs(point.Y - press.Location.Y) < SystemParameters.MinimumVerticalDragDistance;

    private void QueueLink(string value, bool mouse)
    {
        if (_documentPath == null) return;
        var origin = new LinkOrigin(new(this), _documentPath, _position.Version, ++_linkRequest);
        // Finish native selection and release capture before changing focus.
        Dispatcher.InvokeAsync(() =>
        {
            if (origin.Current && IsActive && !(mouse && HasSelection))
                Follow(DocumentLink.Parse(origin.Path, value), origin);
        }, DispatcherPriority.Input);
    }

    private static (FileRevision? Revision, DocumentReadStatus Status) InspectLink(string path)
    {
        try
        {
            using var handle = LocalFile.Open(path, out var status);
            return (handle == null ? null : LocalFile.Revision(handle), status);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return (null, DocumentReadStatus.Failed);
        }
    }

    private async void Follow(DocumentLink link, LinkOrigin origin)
    {
        switch (link.Kind)
        {
            case LinkKind.InvalidPage:
                ShowFeedback("链接中的页码无效。", "The linked page number is invalid.");
                return;
            case LinkKind.Web:
                BrowserLink.Confirm(this, link.Target, () => origin.Current);
                return;
            case LinkKind.Heading:
                JumpToHeading(link.Heading!, origin, ++_linkVisit, OpenVersion);
                return;
            case LinkKind.Document:
                break;
            default:
                ShowFeedback("无法打开此链接。", "This link cannot be opened.");
                return;
        }
        if (DocumentPaths.Comparer.Equals(link.Target, origin.Path))
        {
            if (link.Heading != null)
                JumpToHeading(link.Heading, origin, ++_linkVisit, OpenVersion);
            return;
        }
        var generation = Host.Recents.Generation;
        var (revision, status) = await Task.Run(() => InspectLink(link.Target));
        if (!origin.Current || !IsActive) return;
        if (revision == null && status == DocumentReadStatus.AccessDenied)
        {
            var dialog = new OpenFileDialog
            {
                Title = T("请选择链接所指的原文件", "Choose the original linked file"),
                AddToRecent = false, CheckFileExists = false, DereferenceLinks = false,
                FileName = MarkdownPath.DisplayName(link.Target)
            };
            if (dialog.ShowDialog(this) != true || !origin.Current) return;
            if (!DocumentPaths.Comparer.Equals(link.Target, dialog.FileName))
            {
                ShowFeedback("只能选择链接所指的原文件。", "Choose only the original linked file.");
                return;
            }
            (revision, status) = await Task.Run(() => InspectLink(link.Target));
            if (!origin.Current || !IsActive) return;
        }
        if (revision is not { } stamp)
        {
            ShowFeedback(ReadingSession.ReadError(status, OpenVersion).Feedback);
            return;
        }
        var target = Host.OpenDocuments([link.Target], this, recentGeneration: generation, expected: stamp);
        if (target == null || !target.Alive || !target.Owns(link.Target)) return;
        target.AcceptLink(link, origin, stamp);
    }

    private bool IdentityChanged(int load, FileRevision? current) =>
        _linkIdentity is { } expected && expected.Load == load && expected.Revision != current;

    private void AcceptLink(DocumentLink link, LinkOrigin origin, FileRevision stamp)
    {
        var visit = ++_linkVisit;
        bool visible = DocumentPaths.Comparer.Equals(link.Target, _documentPath);
        if (visible && _revision != stamp && _loadingPath == null)
            _ = RequestOpen(link.Target, true, automatic: true, expected: stamp);
        bool ready = visible && _revision == stamp;
        if (!ready && !DocumentPaths.Comparer.Equals(_loadingPath, link.Target)) return;
        _origin = origin;
        _originTarget = link.Target;
        if (visible) RefreshBack();
        _requestedPage = null;
        if (!ready)
            _linkIdentity = (OpenVersion, stamp);
        if (link.Page is { } page)
        {
            if (!ready)
                _requestedPage = (OpenVersion, page, origin);
            else if (PdfShown is { } pdf)
            {
                if (page > pdf.Pages.Count)
                    LinkRangeError(pdf.Pages.Count);
                else
                {
                    HideFeedback();
                    _pdfView!.Navigate(page - 1);
                    FocusBody();
                }
            }
        }
        else if (link.Heading != null)
            JumpToHeading(link.Heading, origin, visit, OpenVersion);
    }

    private void LinkRangeError(int count) =>
        ShowFeedback($"链接页码超出范围，共 {count} 页。", $"Linked page out of range. This PDF has {count} pages.");

    private async void JumpToHeading(string heading, LinkOrigin origin, long visit, int version)
    {
        var intent = _position.UserSequence;
        bool Current() => _session.IsCurrent(version) && visit == _linkVisit && origin.Current &&
            intent == _position.UserSequence;
        if (origin.Source != this && !Opening.IsCompleted) await Opening;
        if (!Current() || _reading is not { } model || _retryPath != null && origin.Source != this) return;
        var token = _session.Token;
        try
        {
            var loaded = _outline;
            var match = await Task.Run(() => (loaded ?? OutlineIndex.Create(model, token)).Find(heading), token);
            if (!Current() || model != _reading) return;
            if (match == null)
                ShowFeedback("未找到链接中的标题。", "The linked heading was not found.");
            else
            {
                HideFeedback();
                GoToText(new(match.Block, 0), 24);
            }
        }
        catch (OperationCanceledException) { }
    }
}
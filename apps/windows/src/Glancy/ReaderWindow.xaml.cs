using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using Glancy.Files;
using Glancy.Reading;
using Glancy.View;
using Microsoft.Win32;

namespace Glancy;

public partial class ReaderWindow : Window
{
    private readonly ReadingSession _session = new();
    private readonly DispatcherTimer _feedbackTimer;
    private FlowDocument? _document;
    private bool _hasDocument;

    public ReaderWindow()
    {
        InitializeComponent();
        _feedbackTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _feedbackTimer.Tick += (_, _) => HideFeedback();
        Closed += (_, _) => _session.Dispose();
    }

    public void OpenFromPath(string path)
    {
        RequestOpen(path, keepExistingOnFailure: _hasDocument);
    }

    private void OnOpen(object sender, ExecutedRoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Markdown (*.md;*.markdown)|*.md;*.markdown|所有文件 (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
            Title = "打开 Markdown",
            AddToRecent = false,
        };

        var confirmed = dialog.ShowDialog(this) == true;
        if (!confirmed)
        {
            if (_hasDocument)
            {
                ShowFeedback("已取消，仍显示当前正文。");
            }

            return;
        }

        RequestOpen(dialog.FileName, keepExistingOnFailure: _hasDocument);
    }

    private void RequestOpen(string path, bool keepExistingOnFailure)
    {
        int loadId;
        CancellationToken token;
        try
        {
            loadId = _session.BeginLoad();
            token = _session.Token;
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        if (!_hasDocument)
        {
            TitleLabel.Text = "正在打开…";
            OpenSurface.Visibility = Visibility.Collapsed;
        }

        _ = LoadAsync(path, loadId, token, keepExistingOnFailure);
    }

    private async Task LoadAsync(string path, int loadId, CancellationToken token, bool keepExistingOnFailure)
    {
        LoadResult result;
        try
        {
            result = await Task.Run(() => ReadingSession.LoadMarkdown(path, loadId, token), token)
                .ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (!_session.IsCurrent(loadId))
        {
            return;
        }

        if (!result.Succeeded || result.Document is null)
        {
            if (!keepExistingOnFailure)
            {
                ShowOpenSurface();
            }

            ShowFeedback(result.Feedback);
            return;
        }

        Present(result.Document);
        if (!string.IsNullOrEmpty(result.Feedback))
        {
            ShowFeedback(result.Feedback);
        }
        else
        {
            HideFeedback();
        }
    }

    private void Present(SessionDocument session)
    {
        _hasDocument = true;
        Title = session.DisplayName;
        TitleLabel.Text = session.DisplayName;
        TitleLabel.ToolTip = session.DisplayName;
        OpenSurface.Visibility = Visibility.Collapsed;
        ReaderView.Visibility = Visibility.Visible;
        _document = ReadingDocumentView.Create(session.Document);
        ReaderView.Document = _document;
        ApplyViewport();
        ReaderView.Focus();
    }

    private void ShowOpenSurface()
    {
        _hasDocument = false;
        _document = null;
        Title = "Glancy";
        TitleLabel.Text = "打开一份 Markdown 文件";
        TitleLabel.ToolTip = null;
        ReaderView.Document = null;
        ReaderView.Visibility = Visibility.Collapsed;
        OpenSurface.Visibility = Visibility.Visible;
    }

    private void OnReaderSizeChanged(object sender, SizeChangedEventArgs e)
    {
        ApplyViewport();
    }

    private void ApplyViewport()
    {
        if (_document is null || ReaderView.ActualWidth <= 0)
        {
            return;
        }

        ReadingDocumentView.ApplyViewport(_document, ReaderView.ActualWidth);
    }

    private void ShowFeedback(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            HideFeedback();
            return;
        }

        FeedbackText.Text = message;
        FeedbackBar.Visibility = Visibility.Visible;
        _feedbackTimer.Stop();
        _feedbackTimer.Start();
    }

    private void HideFeedback()
    {
        _feedbackTimer.Stop();
        FeedbackBar.Visibility = Visibility.Collapsed;
    }
}

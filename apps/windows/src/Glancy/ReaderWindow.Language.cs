using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Glancy.View;
using static Glancy.View.Ui;

namespace Glancy;

public partial class ReaderWindow
{
    private bool? _english;
    private string _loadIssue = "";
    private string _feedback = "";
    private string? _englishFeedback;
    private IReadOnlyList<OpenProblem> _failures = [];
    private int _failureCount;

    private void LanguageChanged()
    {
        if (_english == English)
            return;
        Prompt.Cancel();
        _english = English;
        OutlineLanguage();
        FindLanguage();
        RefreshSummaryButtons();
        DiagramLanguage();
        foreach (var header in _codeHeaders.Values) header.RefreshLanguage();
        if (_math != null)
            foreach (int index in _math.Modes.Keys) CurrentFormula(index)?.RefreshLanguage();
        static void Describe(Button button, string name, string? shortcut = null)
        {
            AutomationProperties.SetName(button, name);
            button.ToolTip = shortcut == null ? name : $"{name} ({shortcut})";
        }
        Describe(BackButton, T("返回来源", "Back to source"));
        Describe(OutlineButton, T("目录", "Outline"), "Ctrl+B");
        Describe(GearButton, T("设置", "Settings"), "Ctrl+,");
        Describe(ExternalButton, T("用其他应用打开", "Open in another app"));
        Describe(ChooseAppButton, T("选择其他应用", "Choose another app"));
        Describe(AppearanceButton, T("阅读偏好", "Reading preferences"));
        Describe(FindButton, T("查找", "Find"), "Ctrl+F");
        Describe(MoreButton, T("更多", "More"));
        Describe(MinButton, T("最小化", "Minimize"));
        Describe(MaxButton, WindowState == WindowState.Maximized ? T("向下还原", "Restore") : T("最大化", "Maximize"));
        Describe(CloseButton, T("关闭", "Close"));
        Describe(StartButton, OpenText.Text = T("打开文件", "Open file"), "Ctrl+O");
        Describe(ExitFocus, T("退出专注阅读", "Leave focus mode"), "Esc");
        Describe(AlertToggle, T("查看文件状态", "Show file status"));
        DescribePath();
        ExternalRetry.Content = T("用其他应用打开…", "Open with…");
        UpdateHandler();
        AutomationProperties.SetName(ReaderView, T("Markdown 正文", "Markdown document"));
        PdfLanguage();
        DropHint.Text = T("将 Markdown 或 PDF 文件拖到这里", "Drop a Markdown or PDF file here");
        LoadingLabel.Text = T("正在打开…", "Opening…");
        CancelLoad.Content = T("取消", "Cancel");
        RetryButton.Content = T("重试", "Retry");
        EmptyAction.Content = T("查看空版", "Show empty version");
        DismissIssue.Content = BatchDismiss.Content = T("关闭", "Close");
        AutomationProperties.SetName(BatchDismiss, T("关闭批量打开提示", "Dismiss file opening errors"));
        UpdateIssueLabels();
        if (_failureCount > 0)
            ReportFailures(_failures, _failureCount);
        if (FeedbackBar.Visibility == Visibility.Visible)
            UpdateFeedbackLanguage();
        FitHeader();
    }

    private void UpdateFeedbackLanguage() =>
        FeedbackText.Text = English && _englishFeedback != null ? _englishFeedback : InterfaceText.Message(_feedback, English);

    private void DescribePath() => AutomationProperties.SetName(FileButton,
        _headerLabel + T("，查看文件路径", ", show file location"));

    private void UpdateIssueLabels()
    {
        AlertLabel.Text = CancelLoad.Visibility == Visibility.Visible
            ? (_hasDocument ? T("正在更新…", "Updating…") : T("正在打开…", "Opening…"))
            : (_hasDocument ? T("旧版", "Previous version") : T("未能打开", "Could not open"));
        ReopenButton.Content = _hasDocument ? T("重新定位…", "Locate…") : T("另选文件…", "Choose file…");
        IssueText.Text = InterfaceText.Message(_loadIssue, English);
    }
}

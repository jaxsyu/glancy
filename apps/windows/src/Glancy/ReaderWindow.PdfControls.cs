using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Glancy.Pdf;
using Glancy.Reading;
using Glancy.View;
using static Glancy.View.Ui;

namespace Glancy;

public partial class ReaderWindow
{
    private bool _returnToQuery;
    private (int Current, int Count, int Scale) _pageStatus;

    private void PdfLanguage()
    {
        bool pdf = PdfShown != null;
        static void Describe(Button button, string name)
        {
            button.ToolTip = name;
            AutomationProperties.SetName(button, name);
        }
        var sidebar = pdf ? T("书签", "Bookmarks") : T("目录", "Outline");
        AutomationProperties.SetName(OutlineButton, sidebar);
        OutlineButton.ToolTip = sidebar + " (Ctrl+B)";
        if (!pdf) return;
        Describe(PreviousPage, T("上一页", "Previous page"));
        Describe(NextPage, T("下一页", "Next page"));
        PageInput.ToolTip = T("跳转到页 (Ctrl+G)", "Go to page (Ctrl+G)");
        _pageStatus = default;
        PageStatus();
    }

    private void PageStatus()
    {
        if (PdfShown?.Pages is not { } pages) return;
        var current = pages.Current + 1;
        if (!PageInput.IsKeyboardFocused && PageInput.Text != current.ToString()) PageInput.Text = current.ToString();
        if (_pageStatus == (current, pages.Count, pages.Percent)) return;
        _pageStatus = (current, pages.Count, pages.Percent);
        PageCount.Text = "/  " + pages.Count;
        PreviousPage.IsEnabled = current > 1;
        NextPage.IsEnabled = current < pages.Count;
        ScaleButton.Content = pages.Percent + "%";
        var scaleName = T("缩放", "Zoom") + " " + ScaleButton.Content;
        AutomationProperties.SetName(ScaleButton, scaleName);
        ScaleButton.ToolTip = scaleName;
        AutomationProperties.SetName(PageInput, T($"页码，共 {pages.Count} 页", $"Page number of {pages.Count}"));
        AutomationProperties.SetName(_pdfView!, T($"PDF 正文，第 {current} 页，共 {pages.Count} 页",
            $"PDF document, page {current} of {pages.Count}"));
    }

    private void PageButton(object sender, RoutedEventArgs e)
    {
        if (PdfShown?.Pages is not { } pages) return;
        _pdfView!.Navigate(pages.Current + (sender == NextPage ? 1 : -1));
        FocusBody();
    }

    private void GoToPageInput()
    {
        if (PdfShown == null) return;
        if (_focusMode) ToggleFocus();
        if (_overlay) ToggleOutline();
        PageInput.Focus();
        PageInput.SelectAll();
    }

    private void ClickPage(object sender, MouseButtonEventArgs e)
    {
        if (PageInput.IsKeyboardFocused) return;
        e.Handled = true;
        GoToPageInput();
    }

    private void PageFocused(object sender, KeyboardFocusChangedEventArgs e)
    {
        ++_bookmarkRequest;
        _requestedPage = null;
        StopFollowingHit();
        _returnToQuery = e.OldFocus == Query;
        PageInput.SelectAll();
    }

    private void PageBlurred(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (PdfShown is { } display)
            PageInput.Text = (display.Pages.Current + 1).ToString();
    }

    private void PageRangeError(int count) =>
        ShowFeedback($"请输入 1 到 {count} 之间的页码。", $"Enter a page number from 1 to {count}.");

    private bool PageKey(KeyEventArgs e)
    {
        if (PdfShown is not { } display) return false;
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.G)
        {
            HideFly();
            GoToPageInput();
            return true;
        }
        if (!PageInput.IsKeyboardFocused || e.Key is not (Key.Enter or Key.Escape)) return false;
        if (e.Key == Key.Enter)
        {
            if (!Options.TryNumber(PageInput.Text, 1, display.Pages.Count, out var number))
            {
                PageRangeError(display.Pages.Count);
                PageInput.SelectAll();
                return true;
            }
            _pdfView!.Navigate(number - 1);
        }
        PageInput.Text = (display.Pages.Current + 1).ToString();
        // Cancel the page edit one level at a time, including after the
        // user clicked a match or selected PDF text with the finder open.
        if (Finding && (_returnToQuery || e.Key == Key.Escape)) Query.Focus();
        else FocusBody();
        HideFeedback();
        return true;
    }

    private void ShowPdfScale(object sender, RoutedEventArgs e) => PdfScale(ScaleButton);

    private void PdfScale(Button trigger)
    {
        if (PdfShown?.Pages is not { } pages) return;
        var group = new StackPanel();
        void Add(string icon, string label, PdfZoom zoom)
        {
            bool selected = pages.Zoom.Mode == zoom.Mode &&
                (zoom.Mode != PageMode.Custom || Math.Abs(pages.Scale - zoom.Manual) < .0001);
            var command = MenuAction(icon, label, selected ? "✓" : "", () => _pdfView?.Zoom(zoom));
            AutomationProperties.SetAcceleratorKey(command, "");
            AutomationProperties.SetItemStatus(command, selected ? T("已选择", "Selected") : "");
            group.Children.Add(command);
        }
        Add("width", T("适合宽度", "Fit width"), new(PageMode.Width));
        Add("fit", T("适合页面", "Fit page"), new(PageMode.Page));
        int[] presets = [75, 100, 125, 150, 200];
        if (pages.Zoom.Mode != PageMode.Custom || !presets.Any(
                percent => Math.Abs(pages.Scale - percent / 100d) < .0001))
            Add("search", T($"固定当前 {pages.Percent}%", $"Lock at {pages.Percent}%"), pages.FixedZoom);
        group.Children.Add(Divider());
        foreach (int percent in presets)
            Add("search", percent + "%", PdfZoom.ManualScale(percent / 100.0));
        ShowFly(Fly.Scale, trigger, 186, group, new Thickness(5));
    }

    private void ChangeZoom(int step)
    {
        if (PdfShown is not { } display)
            ZoomTo(Options.Zoom(_textZoom, step));
        else
            _pdfView!.Zoom(step == 0 ? new(PageMode.Width) :
                PdfZoom.ManualScale((display.Pages.Percent + step * 10) / 100.0));
    }
}

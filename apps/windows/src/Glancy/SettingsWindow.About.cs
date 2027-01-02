using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Glancy.View;
using static Glancy.View.Ui;

namespace Glancy;

internal partial class SettingsWindow
{
    private const string Project = "https://github.com/jaxsyu/glancy";

    private void About()
    {
        var assembly = typeof(App).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString() ?? "";
        var build = assembly.ManifestModule.ModuleVersionId.ToString("N")[..8];
        var logo = new Image
        {
            Source = new BitmapImage(new Uri("pack://application:,,,/Assets/Glancy-256.png")),
            Width = 114, Height = 114, Margin = new Thickness(0, 0, 0, 12)
        };
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        AutomationProperties.SetName(logo, "Glancy");
        var brand = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 35, 0, 0) };
        brand.Children.Add(logo);
        void Center(string text, double size, string brush, bool bold, Thickness margin)
        {
            var label = Label(text, size, brush, bold);
            label.Margin = margin;
            label.TextAlignment = TextAlignment.Center;
            label.TextWrapping = TextWrapping.Wrap;
            brand.Children.Add(label);
        }
        Center("Glancy", 27, "InkBrush", true, default);
        var detail = $"Windows {RuntimeInformation.ProcessArchitecture} · {version.Split('+')[0]} · {build}";
        var copy = Button(detail, T("复制版本信息", "Copy version information") + " " + detail);
        copy.ToolTip = T("复制版本信息", "Copy version information");
        copy.FontSize = 12.5;
        copy.SetResourceReference(Control.ForegroundProperty, "MutedBrush");
        copy.Margin = new Thickness(0, 2, 0, 14);
        copy.Padding = new Thickness(8, 4, 8, 4);
        copy.HorizontalAlignment = HorizontalAlignment.Center;
        var serial = 0;
        copy.Click += async (_, _) =>
        {
            var click = ++serial;
            copy.Content = Copy($"Glancy {detail}") ? T("已复制版本信息", "Version copied") :
                T("复制失败，请重试", "Copy failed. Try again");
            await Task.Delay(1600);
            if (serial == click) copy.Content = detail;
        };
        brand.Children.Add(copy);
        Center(T("免费开源的 Markdown 与 PDF 只读阅读器", "A free, open-source reader for Markdown and PDF"),
            13.5, "InkBrush", false, default);
        var check = Command(T("查看发布页", "View releases"), () => Visit("/releases", true));
        check.MinWidth = 122;
        check.Height = 32;
        check.HorizontalAlignment = HorizontalAlignment.Center;
        check.Margin = new Thickness(0, 23, 0, 0);
        brand.Children.Add(check);
        PageBody.Children.Add(brand);
        var rule = Divider(0);
        rule.Margin = new Thickness(0, 80, 0, 14);
        PageBody.Children.Add(rule);
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
        void Add(string label, Action action, bool external = false)
        {
            var button = ActionText(label, action);
            if (external)
                button.Content = Row(new Glyph("diagonal", 14) { Margin = new Thickness(0, 0, 5, 0) },
                    Label(label, 12.5, "AccentBrush"));
            button.Margin = new Thickness(_small ? 3 : English ? 13 : 40, 0, _small ? 3 : English ? 13 : 40, 0);
            actions.Children.Add(button);
        }
        Add(T("GitHub 项目", "GitHub project"), () => Visit(""), true);
        Add(T("反馈问题", "Report an issue"), () => Visit("/issues"), true);
        Add(T("开源许可", "Licenses"), () =>
        {
            _licenses = true;
            Populate();
            Scroll.ScrollToTop();
            FocusFirst(PageBody);
        });
        PageBody.Children.Add(actions);
    }

    private void Visit(string suffix, bool updates = false) =>
        _ = BrowserLink.Confirm(Prompt, Project + suffix, () => IsVisible && !_closing, project: true, updates: updates);

    private void LicensePage()
    {
        var back = ActionText(T("返回关于", "Back to About"), () => SelectPage(Section.About));
        var text = new TextBox
        {
            IsReadOnly = true, IsReadOnlyCaretVisible = true, TextWrapping = TextWrapping.Wrap,
            Padding = new Thickness(14), FontSize = 13, Height = Math.Max(130, ActualHeight - 139),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, BorderThickness = new Thickness(1)
        };
        text.SetResourceReference(ForegroundProperty, "InkBrush");
        text.SetResourceReference(BackgroundProperty, "SettingsTileBrush");
        text.SetResourceReference(BorderBrushProperty, "SettingsEdgeBrush");
        text.SetResourceReference(TextBox.SelectionBrushProperty, "SelectionBrush");
        AutomationProperties.SetName(text, T("开源许可与第三方声明", "Licenses and third-party notices"));
        var assembly = typeof(App).Assembly;
        var parts = new List<string>();
        foreach (var resource in assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith("Notices/", StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(resource)!;
            using var input = new StreamReader(stream);
            parts.Add(resource["Notices/".Length..] + "\n\n" + input.ReadToEnd());
        }
        parts.Add(T("PDFium 162.0.8244.0 及其第三方声明随应用放在 Notices\\PDFium 文件夹中。",
            "PDFium 162.0.8244.0 and its third-party licenses are in Notices\\PDFium next to the application."));
        text.Text = string.Join("\n\n", parts);
        var copy = ActionText(T("全部复制", "Copy all"), () =>
        {
            if (!Ui.Copy(text.Text))
                MessageBox.Show(this, T("复制失败，请重试。", "Could not copy. Try again."), "Glancy");
        });
        PageBody.Children.Add(Pair(back, copy, 35));
        PageBody.Children.Add(text);
    }
}

using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using Glancy.Files;
using static Glancy.View.Ui;

namespace Glancy.View;

internal static class BrowserLink
{
    internal static async Task Confirm(Confirmation prompt, string address, Func<bool> current, bool project = false, bool updates = false)
    {
        if (Window.GetWindow(prompt) is not { IsActive: true } owner || !current()) return;
        var link = DocumentLink.Parse("", address);
        if (link.Kind != LinkKind.Web || link.Target.Length > 2048)
        {
            MessageBox.Show(owner, T("无法安全显示此地址。", "Cannot display this address safely."), "Glancy");
            return;
        }
        var intro = updates ? T("此版本没有自动更新服务。将前往 GitHub 查看发行版本。",
            "This build has no update service. This link opens releases on GitHub.") :
            project ? T("将前往 GitHub。", "This link opens GitHub.") :
            T("请确认目标地址。", "Check the destination before opening.");
        if (!await prompt.Ask(T("在浏览器中打开链接？", "Open this link in a browser?"), intro,
                T("打开链接", "Open link"), link.Target) || !current() || !owner.IsActive)
            return;
        try { Process.Start(new ProcessStartInfo(link.Target) { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            MessageBox.Show(owner, T("无法启动浏览器。", "Could not open the browser."), "Glancy");
        }
    }
}
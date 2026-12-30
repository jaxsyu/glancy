using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using Glancy.Files;
using static Glancy.View.Ui;

namespace Glancy.View;

internal static class BrowserLink
{
    internal static void Confirm(Window owner, string address, Func<bool> current, bool updates = false)
    {
        var link = DocumentLink.Parse("", address);
        if (link.Kind != LinkKind.Web || link.Target.Length > 2048)
        {
            MessageBox.Show(owner, T("无法安全显示此地址。", "Cannot display this address safely."), "Glancy");
            return;
        }
        var intro = updates ? T("此版本没有自动更新服务。要在浏览器查看发行版本吗？",
            "This build has no update service. View releases in your browser?") :
            T("在浏览器中打开以下地址？", "Open this address in your browser?");
        if (MessageBox.Show(owner, intro + "\n\n" + link.Target, "Glancy", MessageBoxButton.OKCancel,
                MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK || !current())
            return;
        try { Process.Start(new ProcessStartInfo(link.Target) { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            MessageBox.Show(owner, T("无法启动浏览器。", "Could not open the browser."), "Glancy");
        }
    }
}
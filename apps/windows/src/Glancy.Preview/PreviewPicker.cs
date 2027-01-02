using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Glancy.Preview;

internal static class PreviewPicker
{
    // A hosted HwndSource has no WPF Window to own a common dialog. Its
    // hidden parking window can stay in the foreground after OK or Cancel.
    internal static bool Show(OpenFileDialog dialog, nint frame, CancellationToken lifetime)
    {
        const int root = 2; // GA_ROOT
        var host = GetAncestor(frame, root);
        if (lifetime.IsCancellationRequested || host == 0 || GetForegroundWindow() != host) return false;
        try { return dialog.ShowDialog() == true && !lifetime.IsCancellationRequested; }
        finally
        {
            // Never activate an old selection or take focus from another app.
            var active = GetForegroundWindow();
            if (!lifetime.IsCancellationRequested && active != 0 && active != host &&
                GetWindowThreadProcessId(active, out int pid) != 0 && pid == Environment.ProcessId &&
                !IsWindowVisible(active) && GetAncestor(frame, root) == host &&
                IsWindowVisible(frame) && IsWindowEnabled(host) && GetForegroundWindow() == active)
                SetForegroundWindow(host);
        }
    }

    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, int kind);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(nint window, out int pid);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(nint window);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
}

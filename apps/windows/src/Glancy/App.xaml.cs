using System.Windows;
using Glancy.Files;

namespace Glancy;

public partial class App : Application
{
    private void OnStartup(object sender, StartupEventArgs e)
    {
        var path = StartupDocumentPath(e.Args);
        var window = new ReaderWindow();
        if (path is not null)
        {
            window.ShowLoading();
        }
        window.Show();
#if GLANCY_DIAG
        window.StartDiagnostics(e.Args.Contains("--segmented", StringComparer.Ordinal));
#endif
        if (path is not null)
        {
            window.OpenFromPath(path);
        }
    }

    internal static string? StartupDocumentPath(IReadOnlyList<string> args)
    {
        foreach (var arg in args)
        {
            if (string.IsNullOrWhiteSpace(arg) || arg.StartsWith('-'))
            {
                continue;
            }

            if (MarkdownPath.IsMarkdownFile(arg))
            {
                return arg;
            }
        }

        return null;
    }
}

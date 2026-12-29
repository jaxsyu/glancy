using System.Windows;
using Glancy.Files;
using Glancy.View;

namespace Glancy;

public partial class App : Application
{
    internal ReaderAppearance Appearance { get; private set; } = null!;

    private void OnStartup(object sender, StartupEventArgs e)
    {
        Appearance = new ReaderAppearance(this);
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

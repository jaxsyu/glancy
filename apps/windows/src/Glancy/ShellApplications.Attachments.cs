using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Glancy.Files;

namespace Glancy;

internal sealed record AttachmentApp(string Id, string Name, FileRevision? Revision);

internal static partial class ShellApplications
{
    // The system's current open association must correspond to an enumerated
    // handler. Never execute the command string in a file or an association.
    private static bool VisitAttachment(string path, CancellationToken token,
        Func<IAssocHandler, string, string, bool> accept)
    {
        if (!LocalAttachment.Supports(path)) return false;
        var extension = LocalAttachment.Extension(path);
        if (extension.Length == 0) extension = ".txt";
        string? Query(uint kind, string? verb)
        {
            token.ThrowIfCancellationRequested();
            uint length = 32768;
            var result = new StringBuilder((int)length);
            return AssocQueryStringW(0, kind, extension, verb, result, ref length) == 0 &&
                length is > 1 and < 32768 ? result.ToString() : null;
        }
        const uint executable = 2, appUserModelId = 21;
        var program = Query(executable, "open");
        var app = Query(appUserModelId, null);
        if (app == null && program == null) return false;
        return Visit([extension], token, (handler, key, name) =>
            (StringComparer.OrdinalIgnoreCase.Equals(program, key) ||
                StringComparer.OrdinalIgnoreCase.Equals(app, key)) &&
            Handoff.AttachmentApplication(key, name) && accept(handler, key, name));
    }

    internal static Task<AttachmentApp?> AttachmentHandler(string path, FileRevision stamp, CancellationToken token) =>
        ShellThread.Run(() =>
        {
            AttachmentApp? application = null;
            VisitAttachment(path, token, (handler, key, name) =>
            {
                // A packaged app has a Shell-managed identity. For ordinary
                // programs also remember the executable that was confirmed.
                bool file = LocalFile.ValidPath(key);
                using var program = file ? LocalFile.Open(key, out _) : null;
                if (file && program == null) return false;
                application = new(key, name, program == null ? null : LocalFile.Revision(program));
                return true;
            });
            if (!DocumentMonitor.Matches(path, stamp)) throw new IOException("The attachment changed.");
            return application;
        }, token);

    internal static Task<bool> SendAttachment(string path, FileRevision stamp, AttachmentApp? confirmed,
        CancellationToken token) => ShellThread.Run(() =>
    {
        if (!LocalAttachment.Supports(path)) return false;
        if (confirmed != null)
            return VisitAttachment(path, token, (handler, key, name) =>
            {
                if (!StringComparer.OrdinalIgnoreCase.Equals(confirmed.Id, key) || confirmed.Name != name)
                    return false;
                using var program = confirmed.Revision == null ? null :
                    LocalFile.Open(key, out _, share: FileShare.Read);
                if (confirmed.Revision != null && (program == null || LocalFile.Revision(program) != confirmed.Revision))
                    return false;
                return Invoke(handler, path, stamp, token, attachment: true);
            });

        using var lease = LocalFile.Open(path, out _, share: FileShare.Read);
        if (lease == null || stamp != LocalFile.Revision(lease)) return false;
        token.ThrowIfCancellationRequested();
        Marshal.ThrowExceptionForHR(SHParseDisplayName(path, 0, out var absolute, 0, out _));
        if (absolute == 0) return false;
        try
        {
            if (!DocumentMonitor.Matches(path, stamp)) return false;
            token.ThrowIfCancellationRequested();
            // cidl == 0 selects the item described by the absolute PIDL.
            return SHOpenFolderAndSelectItems(absolute, 0, 0, 0) == 0;
        }
        finally { Marshal.FreeCoTaskMem(absolute); }
    }, token);

    [DllImport("shlwapi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int AssocQueryStringW(uint flags, uint kind, string extension, string? extra,
        [Out] StringBuilder result, ref uint length);

    [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(string path, nint context, out nint absolute, uint requested, out uint attrs);

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHOpenFolderAndSelectItems(nint absolute, uint count, nint children, uint flags);
}

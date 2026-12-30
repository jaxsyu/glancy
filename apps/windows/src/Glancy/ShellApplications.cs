using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Glancy.Files;
using ComData = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace Glancy;

internal sealed record OpenApplication(string Id, string Name, BitmapSource? Icon);

internal static partial class ShellApplications
{
    internal static Task<IReadOnlyList<OpenApplication>> Choices(bool pdf, CancellationToken token) =>
        ShellThread.Run<IReadOnlyList<OpenApplication>>(() =>
        {
            var choices = new List<OpenApplication>();
            Visit(ReaderTypes(pdf), token, (handler, id, name) =>
            {
                choices.Add(new(id, name, AppIcon(handler, id)));
                return false;
            });
            return choices.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        }, token);

    internal static Task<bool> Open(string path, FileRevision? displayed, string id, CancellationToken token) =>
        ShellThread.Run(() =>
        {
            if (!Handoff.Document(path))
                return false;
            return Visit(ReaderTypes(Handoff.Pdf(path)), token, (handler, key, _) =>
            {
                if (!StringComparer.OrdinalIgnoreCase.Equals(id, key))
                    return false;
                return Invoke(handler, path, displayed, token);
            });
        }, token);

    private static bool Invoke(IAssocHandler handler, string path, FileRevision? displayed,
        CancellationToken token, bool attachment = false)
    {
        using var lease = LocalFile.Open(path, out var status, share: attachment ? FileShare.Read : FileShare.ReadWrite | FileShare.Delete);
        if (lease == null)
            throw new IOException($"Document no longer available ({status}).");
        var initial = LocalFile.Revision(lease);
        if (displayed.HasValue && displayed.Value != initial)
            throw new IOException("The displayed version was replaced.");
        var itemType = typeof(IShellItem).GUID;
        Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(path, 0, in itemType, out var item));
        try
        {
            var dataType = typeof(ComData).GUID;
            var bhid = new Guid("b8c0bd9f-ed24-455c-83e6-d5390c4fe8c4");
            Marshal.ThrowExceptionForHR(item.BindToHandler(0, in bhid, in dataType, out var data));
            try
            {
                token.ThrowIfCancellationRequested();
                if (!DocumentMonitor.Matches(path, initial))
                    throw new IOException("Document identity changed.");
                token.ThrowIfCancellationRequested();
                if (handler.Invoke(data) != 0)
                    throw new IOException("The application could not accept this file.");
                return true;
            }
            finally { Marshal.ReleaseComObject(data); }
        }
        finally { Marshal.ReleaseComObject(item); }
    }

    // A text editor may only register for plain text. The Shell still
    // receives the original document, with no file association changes.
    private static string[] ReaderTypes(bool pdf) => pdf ? [".pdf"] : [".md", ".markdown", ".txt"];

    private static bool Visit(string[] extensions, CancellationToken token, Func<IAssocHandler, string, string, bool> accept)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var extension in extensions)
        {
            token.ThrowIfCancellationRequested();
            if (SHAssocEnumHandlers(extension, 0, out var handlers) != 0 || handlers == null)
                continue;
            try
            {
                while (handlers.Next(1, out var handler, out var count) == 0 && count == 1)
                {
                    try
                    {
                        token.ThrowIfCancellationRequested();
                        if (handler.GetName(out var id) != 0 || handler.GetUIName(out var label) != 0 ||
                            !Handoff.IsApplication(id, label) || !seen.Add(id) || Handoff.SameProgram(id))
                            continue;
                        if (accept(handler, id, label))
                            return true;
                    }
                    finally { Marshal.ReleaseComObject(handler); }
                }
            }
            finally { Marshal.ReleaseComObject(handlers); }
        }
        return false;
    }

    private static BitmapSource? AppIcon(IAssocHandler handler, string program)
    {
        try
        {
            if (handler.GetIconLocation(out var path, out var index) != 0 || string.IsNullOrWhiteSpace(path))
            {
                path = program;
                index = 0;
            }
            path = Environment.ExpandEnvironmentVariables(path.Trim('"'));
            using var input = LocalFile.Open(path, out _, share: FileShare.ReadWrite);
            if (input == null || PrivateExtractIconsW(path, index, 32, 32, out var icon, 0, 1, 0) != 1 || icon == 0)
                return null;
            try
            {
                var image = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                image.Freeze();
                return image;
            }
            finally { DestroyIcon(icon); }
        }
        catch (Exception error) when (error is COMException or IOException or ArgumentException or
            UnauthorizedAccessException or NotSupportedException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int SHAssocEnumHandlers(string extension, uint filter, out IEnumAssocHandlers enumerator);

    [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, nint context, in Guid iid, out IShellItem item);

    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint PrivateExtractIconsW(string file, int index, int width, int height,
        out nint icon, nint resourceId, uint count, uint flags);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool DestroyIcon(nint icon);

    [ComImport, Guid("973810AE-9599-4B88-9E4D-6EE98C9552DA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumAssocHandlers
    {
        [PreserveSig] int Next(uint count, out IAssocHandler handler, out uint fetched);
    }

    [ComImport, Guid("F04061AC-1659-4A3F-A954-775AA57FC083"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAssocHandler
    {
        [PreserveSig] int GetName([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetUIName([MarshalAs(UnmanagedType.LPWStr)] out string label);
        [PreserveSig] int GetIconLocation([MarshalAs(UnmanagedType.LPWStr)] out string path, out int index);
        [PreserveSig] int IsRecommended();
        [PreserveSig] int MakeDefault([MarshalAs(UnmanagedType.LPWStr)] string description);
        [PreserveSig] int Invoke(ComData data);
    }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        [PreserveSig] int BindToHandler(nint context, in Guid bhid, in Guid iid, out ComData data);
    }
}

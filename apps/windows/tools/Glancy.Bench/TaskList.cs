using System.Runtime.InteropServices;
using Accessibility;

namespace Glancy.Bench;

internal static partial class Desktop
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindowEx(nint parent, nint after, string type, string? name);

    [DllImport("oleacc.dll")]
    private static extern int AccessibleObjectFromWindow(nint window, uint id, ref Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out IAccessible accessible);

    [DllImport("oleacc.dll")]
    private static extern int AccessibleChildren(IAccessible parent, int start, int count,
        [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2, ArraySubType = UnmanagedType.Struct)]
        object[] children, out int received);

    // Some classic taskbars expose only panes through UI Automation.
    // Read direct children of Explorer's application list, never the tray icons.
    internal static nint TaskListBeforeOpen()
    {
        var (tray, shell) = ExplorerTaskbar();
        var list = tray;
        foreach (var type in new[] { "ReBarWindow32", "MSTaskSwWClass", "MSTaskListWClass" })
        {
            list = FindWindowEx(list, 0, type, null);
            if (list == 0 || !Owned(list, shell) || GetAncestor(list, 2) != tray)
                return 0;
        }
        if (!ClassicButton(tray, shell, list).IsEmpty)
            throw new InvalidOperationException("A Glancy task already exists.");
        return list;
    }

    private static Rectangle ClassicButton(nint tray, int shell, nint list)
    {
        if (list == 0 || !Owned(list, shell) || GetAncestor(list, 2) != tray)
            throw new InvalidOperationException("Cannot verify the original task list.");

        var iid = typeof(IAccessible).GUID;
        const uint client = 0xfffffffc;
        if (AccessibleObjectFromWindow(list, client, ref iid, out var parent) != 0 ||
            !GetWindowRect(list, out var bounds))
            throw new InvalidOperationException("Task list unavailable.");
        var bar = Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
        int size = parent.accChildCount;
        if (size is < 1 or > 64) throw new InvalidOperationException("Unexpected task count.");
        var items = new object[size];
        if (AccessibleChildren(parent, 0, size, items, out var count) != 0 || count != size ||
            parent.accChildCount != count)
            throw new InvalidOperationException("Task list changed during observation.");

        var match = Rectangle.Empty;
        foreach (var item in items)
        {
            var button = item as IAccessible ?? parent;
            object id = item is int index ? index : 0;
            if (item is not (int or IAccessible) || button.get_accRole(id) is not int role ||
                role != (int)AccessibleRole.PushButton ||
                button.get_accState(id) is not int state ||
                !Timings.VisibleGlancyTask(button.get_accName(id), state)) continue;
            button.accLocation(out int x, out int y, out int w, out int h, id);
            var box = new Rectangle(x, y, w, h);
            if (!match.IsEmpty || w < 12 || h < 12 || w > bar.Width || h > bar.Height || !bar.Contains(box))
                throw new InvalidOperationException("Expected one visible reader task button.");
            match = box;
        }
        if (match.IsEmpty) return match;
        var center = new Point(match.X + match.Width / 2, match.Y + match.Height / 2);
        if (WindowFromPoint(center) != list)
            throw new InvalidOperationException("Task button obscured.");
        return match;
    }
}

using System.Windows.Automation;

namespace Glancy.Bench;

// Read native names, bounds and state from one verified foreground window.
// Only Desktop sends input. No provider invokes, setting values or writing
// the reader's configuration, and no enumeration of the rest of the desktop.
internal sealed class WatchedWindow(nint handle, int pid, string title, Size size)
{
    internal nint Handle => handle;

    internal void Check() => Desktop.Check(handle, pid, title, size);

    private AutomationElement Root()
    {
        Check();
        var root = AutomationElement.FromHandle(handle);
        if (root.Current.ProcessId != pid) throw new InvalidOperationException("Unexpected automation owner.");
        return root;
    }

    internal AutomationElement[] Children(ControlType type) =>
        Root().FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, type))
            .Cast<AutomationElement>().Where(e => e.Current.ProcessId == pid).ToArray();

    internal AutomationElement Named(string label, ControlType type)
    {
        var found = Root().FindAll(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, type),
            new PropertyCondition(AutomationElement.NameProperty, label)));
        if (found.Count != 1 || found[0].Current.ProcessId != pid)
            throw new InvalidDataException($"Expected one {type.ProgrammaticName} for {label}, count={found.Count}.");
        return found[0];
    }

    internal void RequireFocus(string label)
    {
        Check();
        var current = AutomationElement.FocusedElement.Current;
        if (current.ProcessId != pid || !current.HasKeyboardFocus || current.Name != label)
            throw new InvalidDataException("Expected keyboard focus on " + label);
    }

    internal void OpenRelocation() =>
        Desktop.Press(handle, pid, size, Offset("重新定位…", ControlType.Button));

    internal static void CheckFileName(nint dialog, nint owner, int pid, string expected, bool relocate = false)
    {
        Desktop.CheckPicker(dialog, owner, pid, relocate);
        var focused = AutomationElement.FocusedElement;
        if (focused.Current.ProcessId != pid || focused.Current.ControlType != ControlType.Edit ||
            !focused.Current.HasKeyboardFocus || !focused.Current.IsEnabled || focused.Current.IsOffscreen ||
            focused.GetCurrentPattern(ValuePattern.Pattern) is not ValuePattern text ||
            text.Current.IsReadOnly || text.Current.Value != expected)
            throw new InvalidDataException("Expected the focused file name editor.");
        // Do not mistake the Explorer address or search boxes for the file name.
        var node = focused;
        bool host = false;
        for (int depth = 0; depth < 16 && node != null && node.Current.ProcessId == pid; ++depth)
        {
            if (node.Current.AutomationId is "FileNameControlHost" or "1148") host = true;
            if (node.Current.NativeWindowHandle == dialog)
            {
                if (host && focused.Current.HasKeyboardFocus && !text.Current.IsReadOnly &&
                    text.Current.Value == expected && focused.Current.HasKeyboardFocus)
                {
                    Desktop.CheckPicker(dialog, owner, pid, relocate);
                    return;
                }
                break;
            }
            node = TreeWalker.RawViewWalker.GetParent(node);
        }
        throw new InvalidOperationException("File name field not under the expected dialog.");
    }

    internal void ObserveLanguageMenu(string expected, Action<string> log)
    {
        // WPF can expose a non-activating menu through a separate HWND.
        // Report the focused provider and menu peers separately. Never log
        // arbitrary control values, titles or any information from another app.
        Check();
        try
        {
            Report("global", AutomationElement.FocusedElement);
            var menu = Desktop.PopupAt(handle, pid, new Point(468, 260));
            var popup = AutomationElement.FromHandle(menu);
            if (popup.Current.ProcessId != pid) return;
            foreach (AutomationElement item in popup.FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem)))
                Report("menu", item);
        }
        catch (Exception error) { log($"menuObservation={error.GetType().Name}"); }
        Check();

        void Report(string source, AutomationElement element)
        {
            var node = element.Current;
            if (node.ProcessId != pid) { log($"{source} differentPid"); return; }
            var name = node.Name switch
            {
                "English" or "简体中文" or "跟随系统" or "System default" or
                    "语言 简体中文" or "Language English" => node.Name,
                "" => "(empty)",
                _ => "(other)"
            };
            log($"{source} type={node.ControlType.ProgrammaticName} focused={node.HasKeyboardFocus} " +
                $"enabled={node.IsEnabled} expected={name == expected} name={name}");
        }
    }

    internal void RequireMenuFocus(string label, Point inside)
    {
        // A non-activating WPF menu keeps the owner as the global UIA
        // window. Read focus on the actual popup, not the owner HWND.
        Check();
        var menu = Desktop.PopupAt(handle, pid, inside);
        var popup = AutomationElement.FromHandle(menu);
        var global = AutomationElement.FocusedElement.Current;
        if (popup.Current.ProcessId != pid || global.ProcessId != pid ||
            global.HasKeyboardFocus && (global.ControlType != ControlType.MenuItem || global.Name != label))
            throw new InvalidDataException("Unexpected global focus with open menu.");
        var rows = popup.FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem));
        var focused = rows.Cast<AutomationElement>().Single(e => e.Current.HasKeyboardFocus).Current;
        if (focused.ProcessId != pid || !focused.HasKeyboardFocus || focused.Name != label ||
            !focused.IsEnabled || focused.IsOffscreen || focused.BoundingRectangle.IsEmpty ||
            Desktop.PopupAt(handle, pid, inside) != menu)
            throw new InvalidDataException("Expected keyboard focus on menu item " + label);
        Check();
    }

    internal void ChooseMarkdownHandler(string label)
    {
        // The native context menu may open upwards at a work-area edge.
        var point = new Point(460, 416);
        Check();
        try { Desktop.PopupAt(handle, pid, point); }
        catch (InvalidOperationException)
        {
            Check();
            point = new Point(460, 348);
        }
        ChooseFromMenu(label, point);
    }

    internal void ChooseFromMenu(string label, Point inside)
    {
        Check();
        var menu = Desktop.PopupAt(handle, pid, inside);
        var root = AutomationElement.FromHandle(menu);
        if (root.Current.ProcessId != pid) throw new InvalidDataException("Wrong menu process.");
        var rows = root.FindAll(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem),
            new PropertyCondition(AutomationElement.NameProperty, label)));
        if (rows.Count != 1) throw new InvalidDataException("Expected one menu item for " + label);
        var item = rows[0].Current;
        if (item.ProcessId != pid || !item.IsEnabled || item.IsOffscreen || item.BoundingRectangle.IsEmpty)
            throw new InvalidOperationException("Unavailable menu item.");
        var bounds = item.BoundingRectangle;
        var area = Desktop.Area(handle);
        var point = new Point((int)(bounds.Left + bounds.Width / 2) - area.Left,
            (int)(bounds.Top + bounds.Height / 2) - area.Top);
        Check();
        Desktop.Press(handle, pid, size, point, menu: menu);
        Thread.Sleep(520);
        Desktop.Check(handle, pid);
    }

    internal void RequireToggle(string label, bool enabled)
    {
        var item = Named(label, ControlType.CheckBox);
        if (item.GetCurrentPattern(TogglePattern.Pattern) is not TogglePattern toggle ||
            toggle.Current.ToggleState != (enabled ? ToggleState.On : ToggleState.Off))
            throw new InvalidDataException($"Expected {label}={enabled}.");
    }

    internal void WaitForQuery(string expected, int milliseconds)
    {
        const string name = "在文档中查找";
        var watch = System.Diagnostics.Stopwatch.StartNew();
        RequireFocus(name);
        var edit = AutomationElement.FocusedElement;
        if (edit.Current.ProcessId != pid || edit.Current.Name != name || edit.Current.ControlType != ControlType.Edit ||
            edit.GetCurrentPattern(ValuePattern.Pattern) is not ValuePattern field)
            throw new InvalidDataException("Expected focused query editor.");
        while (true)
        {
            Check();
            if (!edit.Current.HasKeyboardFocus) throw new InvalidOperationException("Query lost focus.");
            if (field.Current.Value == expected) return;
            if (watch.ElapsedMilliseconds >= milliseconds) throw new TimeoutException("Incomplete query.");
            Thread.Sleep(30);
        }
    }

    internal void WaitForText(string label, int milliseconds)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!Children(ControlType.Text).Any(item => item.Current.Name == label))
        {
            if (watch.ElapsedMilliseconds > milliseconds)
                throw new TimeoutException("Expected status " + label);
            Thread.Sleep(120);
        }
        Check();
    }

    internal void RequireText(string label)
    {
        if (!Children(ControlType.Text).Any(e => e.Current.Name == label))
            throw new InvalidDataException("Expected status " + label);
    }

    internal void RequireFocusElsewhere(params string[] labels)
    {
        Check();
        var current = AutomationElement.FocusedElement.Current;
        if (current.ProcessId != pid || !current.HasKeyboardFocus || labels.Contains(current.Name))
            throw new InvalidDataException("Preview still has keyboard focus.");
    }

    // The caller must wait for and check the new document geometry.
    internal void OpenRecent(string path) =>
        Desktop.Press(handle, pid, size, Offset(path, ControlType.Button));

    // The caller checks the specific destination window after this press.
    internal void LeaveThrough(string label)
    {
        var at = Offset(label, ControlType.Button);
        Desktop.Press(handle, pid, size, at, beforePress: () =>
        {
            if (Offset(label, ControlType.Button) != at)
                throw new InvalidOperationException("Navigation control moved.");
        });
    }

    internal void Click(string label, ControlType? type = null)
    {
        Desktop.Press(handle, pid, size, Offset(label, type ?? ControlType.Button));
        Thread.Sleep(440);
        Check();
    }

    // A delayed action can disappear while the pointer is moving.
    internal void ClickPending(string label, string id, bool closes = false)
    {
        Point Locate()
        {
            if (Named(label, ControlType.Button).Current.AutomationId != id)
                throw new InvalidDataException("Unexpected pending action.");
            return Offset(label, ControlType.Button);
        }
        var point = Locate();
        Desktop.Press(handle, pid, size, point, beforePress: () =>
        {
            if (Locate() != point) throw new InvalidOperationException("Pending action moved.");
        });
        Thread.Sleep(440);
        if (!closes) Check();
        else if (Desktop.Owned(handle, pid))
            throw new InvalidOperationException("The loading window is still visible.");
    }

    internal void TabDuringPress(string label, Action held, Action afterTab)
    {
        Desktop.Press(handle, pid, size, Offset(label, ControlType.Button), () => { held(); Check(); }, afterTab);
        Thread.Sleep(350);
        Check();
    }

    private Point Offset(string label, ControlType type)
    {
        var item = Named(label, type);
        var shape = item.Current;
        var r = shape.BoundingRectangle;
        if (!shape.IsEnabled || shape.IsOffscreen || r.IsEmpty || r.Width < 4 || r.Height < 4)
            throw new InvalidOperationException("Unavailable control " + label);
        var area = Desktop.Area(handle);
        var offset = new Point((int)(r.Left + r.Width / 2) - area.Left, (int)(r.Top + r.Height / 2) - area.Top);
        Check();
        return offset;
    }

    // Observe a transition without activating either window or dispatching
    // further input. A different foreground window ends the observation.
    internal void ReturnFrom(WatchedWindow settings, Action<string> log)
    {
        settings.Check();
        var timer = System.Diagnostics.Stopwatch.StartNew();
        Desktop.Keys(settings.Handle, pid, Keys.Escape);
        bool gap = false;
        while (timer.ElapsedMilliseconds < 2500)
        {
            var foreground = Desktop.GetForegroundWindow();
            if (foreground == handle && !Desktop.Owned(settings.Handle, pid))
            {
                Check();
                log($"returnedMs={timer.ElapsedMilliseconds} gap={gap}");
                Thread.Sleep(360);
                Check();
                return;
            }
            if (foreground == 0) gap = true;
            else if (foreground != settings.Handle && foreground != handle)
                throw new InvalidOperationException("A different window became active after Escape.");
            Thread.Sleep(12);
        }
        throw new TimeoutException("Settings did not return to the original reader.");
    }

    internal void Key(params Keys[] keys)
    {
        Check();
        Desktop.Keys(handle, pid, keys);
        Thread.Sleep(360);
    }

    internal void Save(string folder, string name)
    {
        Check();
        ReaderPixels.Save(handle, pid, Path.Combine(folder, name + ".png"));
    }
}

using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Automation;

namespace Glancy.Bench;

internal static partial class Desktop
{
    private delegate bool Visit(nint window, nint state);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(nint window, Visit visit, nint state);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetProp(nint window, string name);

    // Explorer, its actual COM surrogate and the hosted Glancy view must
    // form a single visible hierarchy. Never capture the desktop or sidebar.
    internal static void ExplorerPreview(string exe, string root, byte[] plan, Action<string> log)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var install = Program.FixedPath(Path.Combine(local, "Programs", "Glancy"));
        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        var handler = Path.Combine(install, "Glancy.PreviewHandler.dll");
        var preview = Path.Combine(install, "Glancy.Preview.exe");
        if (!Same(exe, Path.Combine(install, "Glancy.exe")) ||
            new[] { install, preview, handler, root }.Any(f => File.GetAttributes(f).HasFlag(FileAttributes.ReparsePoint)))
            throw new InvalidOperationException("Expected verified local installation and output.");
        using var library = File.OpenRead(handler);
        using var program = File.OpenRead(preview);
        log($"handlerSha256={Convert.ToHexString(SHA256.HashData(library))}");
        log($"previewSha256={Convert.ToHexString(SHA256.HashData(program))}");

        var folder = Directory.CreateDirectory(Path.Combine(root, "Glancy-preview-" + Guid.NewGuid().ToString("N")[..8]));
        var first = Path.Combine(folder.FullName, "01.md");
        var second = Path.Combine(folder.FullName, "02.markdown");
        var normal = Path.Combine(folder.FullName, "03-normal.md");
        var spaced = Path.Combine(folder.FullName, "04-spaced.md");
        var picker = Path.Combine(folder.FullName, "05-picker.md");
        var outside = "![PreviewFocus](../preview-focus.png)"u8.ToArray();
        using (var file = new FileStream(picker, FileMode.CreateNew)) file.Write(outside);
        var change = Timings.Chapters(1);
        var plain = Timings.Gaps(1);
        var extra = Timings.Gaps(7);
        using (var file = new FileStream(normal, FileMode.CreateNew)) file.Write(plain);
        using (var file = new FileStream(spaced, FileMode.CreateNew)) file.Write(extra);
        using (var file = new FileStream(first, FileMode.CreateNew)) file.Write(plan);
        using (var file = new FileStream(second, FileMode.CreateNew)) file.Write(change);
        var empty = Directory.CreateDirectory(Path.Combine(folder.FullName, "03"));
        dynamic shell = Activator.CreateInstance(System.Type.GetTypeFromProgID("Shell.Application", true)!)!;
        shell.Explore(folder.FullName);
        dynamic browser = FindExplorer();
        nint window = (nint)(int)browser.HWND;
        GetWindowThreadProcessId(window, out int pid);
        using var owner = Process.GetProcessById(pid);
        var type = new StringBuilder(64);
        GetClassName(window, type, type.Capacity);
        if (type.ToString() != "CabinetWClass" || !Same(owner.MainModule?.FileName, explorer))
            throw new InvalidOperationException("Unexpected folder window.");
        log($"shell={type} pid={pid} trial={folder.Name}");
        bool opened = false, shown = false;
        try
        {
            Select(first);
            var one = FindPage(4500);
            if (one.Window == 0)
            {
                Guard(first);
                Keys(window, pid, System.Windows.Forms.Keys.Menu, System.Windows.Forms.Keys.P);
                opened = true;
                one = FindPage(12500);
            }
            log($"toggledPreview={opened}");
            shown = one.Window != 0;
            using var child = Observe(first, one, "01-markdown");
            var initial = Capture(first, one.Window, "01-markdown");
            var area = Bounds(one.Window);
            var point = new Point(area.Left + area.Width / 2, area.Top + area.Height / 2);
            Guard(first);
            Cursor.Position = point;
            Thread.Sleep(340);
            Guard(first);
            if (WindowFromPoint(point) != one.Window) throw new InvalidOperationException("Preview obscured.");
            Wheel(window, pid, -120, point);
            Thread.Sleep(940);
            var scrolled = Capture(first, one.Window, "02-scroll");
            log($"wheelChanged={initial != scrolled}");

            Select(second);
            Released(child, first, plan);
            var two = FindPage(12500);
            using var replacement = Observe(second, two, "03-markdown");
            var next = Capture(second, two.Window, "03-markdown");
            log($"replacementChanged={next != scrolled && next != initial}");
            Select(normal);
            Released(replacement, second, change);
            var three = FindPage(12500);
            using var ordinary = Observe(normal, three, "04-normal");
            var before = Capture(normal, three.Window, "04-normal");
            Select(spaced);
            Released(ordinary, normal, plain);
            var four = FindPage(12500);
            using var gap = Observe(spaced, four, "05-extra");
            var after = Capture(spaced, four.Window, "05-extra");
            Select(picker);
            Released(gap, spaced, extra);
            var five = FindPage(12500);
            using var images = Observe(picker, five, "06-picker");
            CancelImagePicker(five.Window, images.Id);
            Select(empty.FullName);
            Released(images, picker, outside);
            if (after == before) throw new InvalidOperationException("Extra blank lines made no visual change.");
            if (FindPage(420).Window != 0 || initial == scrolled || next == initial || next == scrolled)
                throw new InvalidOperationException("Check actual preview navigation, switch and release.");
        }
        finally
        {
            // Do not send a shortcut into an unexpected folder or window.
            Guard();
            if (opened && shown)
            {
                Keys(window, pid, System.Windows.Forms.Keys.Menu, System.Windows.Forms.Keys.P);
                Thread.Sleep(700);
                Guard();
            }
            browser.Quit();
            if (!SpinWait.SpinUntil(() => !IsWindow(window), 5000))
                throw new TimeoutException("Trial folder still open.");
        }

        static bool Same(string? a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        object FindExplorer()
        {
            var timer = Stopwatch.StartNew();
            while (timer.ElapsedMilliseconds < 12000)
            {
                Thread.Sleep(150);
                var front = GetForegroundWindow();
                if (front == 0 || !Titled(front, folder.Name)) continue;
                foreach (dynamic item in shell.Windows())
                    if ((nint)(int)item.HWND == front && Same((string)item.Document.Folder.Self.Path, folder.FullName))
                        return item;
            }
            throw new TimeoutException("No foreground Explorer for the test folder.");
        }

        void Guard(string? selected = null)
        {
            Check(window, pid);
            if (owner.HasExited || !Titled(window, folder.Name) || (nint)(int)browser.HWND != window ||
                !Same((string)browser.Document.Folder.Self.Path, folder.FullName))
                throw new InvalidOperationException("Unexpected Explorer location.");
            if (selected != null)
            {
                dynamic items = browser.Document.SelectedItems();
                if (items.Count != 1 || !Same((string)items.Item(0).Path, selected))
                    throw new InvalidOperationException("Unexpected Explorer selection.");
            }
            Check(window, pid);
        }

        void Select(string file)
        {
            Guard();
            dynamic item = browser.Document.Folder.ParseName(Path.GetFileName(file));
            if (!Same((string)item.Path, file)) throw new InvalidOperationException("Invalid fixture.");
            Guard();
            browser.Document.SelectItem(item, 1 | 4 | 8 | 16);
            Thread.Sleep(660);
            Guard(file);
        }

        (nint Window, int Host, int Child) FindPage(int timeout)
        {
            var wait = Stopwatch.StartNew();
            do
            {
                Guard();
                (nint Window, int Host, int Child) result = default;
                EnumChildWindows(window, (frame, unused) =>
                {
                    if (GetProp(frame, "Glancy.Preview.D2C35586") == 0) return true;
                    var page = GetWindow(frame, 5);
                    GetWindowThreadProcessId(frame, out int host);
                    GetWindowThreadProcessId(page, out int childId);
                    if (host <= 0 || GetProp(frame, "Glancy.Preview.D2C35586") != host || childId <= 0 ||
                        !IsWindowVisible(page) || GetAncestor(page, 2) != window) return true;
                    result = (page, host, childId);
                    return false;
                }, 0);
                if (result.Window != 0) return result;
                Thread.Sleep(85);
            } while (wait.ElapsedMilliseconds < timeout);
            return default;
        }

        Process Observe(string file, (nint Window, int Host, int Child) page, string label)
        {
            if (page.Window == 0) throw new TimeoutException("No hosted Glancy view for " + label);
            Guard(file);
            using var host = Process.GetProcessById(page.Host);
            var systemHost = Path.Combine(Environment.SystemDirectory, "prevhost.exe");
            if (!Same(host.MainModule?.FileName, systemHost) ||
                !host.Modules.Cast<ProcessModule>().Any(module => Same(module.FileName, handler)))
                throw new InvalidDataException("Expected installed handler in Preview Host.");
            Thread.Sleep(1650);
            Guard(file);
            var child = Process.GetProcessById(page.Child);
            // The handler releases its own process handle on a selection
            // change. Hold ours now so the exit code remains observable.
            if (child.SafeHandle.IsInvalid || !Same(child.MainModule?.FileName, preview) || !Owned(page.Window, page.Child))
            {
                child.Dispose();
                throw new InvalidDataException("Unexpected hosted preview process.");
            }
            log($"view={label} prevhost={page.Host} child={page.Child} installedModule=True installedChild=True");
            return child;
        }

        // Only cancel the verified preview's picker. A title-bar click here
        // would mask the hidden WPF dialog owner keeping keyboard focus.
        void CancelImagePicker(nint page, int child)
        {
            Guard(picker);
            var button = AutomationElement.FromHandle(page).FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button))
                .Cast<AutomationElement>().Single(e => e.Current.ProcessId == child &&
                    e.Current.Name is "选择原图… PreviewFocus" or "Choose original… PreviewFocus");
            var rect = button.Current.BoundingRectangle;
            if (!button.Current.IsEnabled || button.Current.IsOffscreen || rect.IsEmpty)
                throw new InvalidOperationException("Preview image action unavailable.");
            var point = new Point((int)(rect.Left + rect.Width / 2), (int)(rect.Top + rect.Height / 2));
            if (!Bounds(page).Contains(point)) throw new InvalidOperationException("Image action outside preview.");
            Cursor.Position = point;
            Thread.Sleep(120);
            Guard(picker);
            if (WindowFromPoint(point) != page || !Owned(page, child) || button.Current.BoundingRectangle != rect)
                throw new InvalidOperationException("Preview image action moved.");
            Send(window, pid, [new Input { MouseFlags = 2 }, new Input { MouseFlags = 4 }], point);
            nint dialog = 0;
            if (!SpinWait.SpinUntil(() => Owned(dialog = GetForegroundWindow(), child) &&
                    Title(dialog) is "请选择同一张原图" or "Select the original image", 4500))
                throw new TimeoutException("No verified preview file picker.");
            Keys(dialog, child, System.Windows.Forms.Keys.Escape);
            if (!SpinWait.SpinUntil(() => GetForegroundWindow() == window && !IsWindowVisible(dialog), 3000))
                throw new TimeoutException("Explorer lost focus after canceling the image picker.");
            Guard(picker);
            if (!Owned(page, child) || GetAncestor(page, 2) != window)
                throw new InvalidOperationException("Cancel replaced the preview.");
            log("imagePickerCanceled=True explorerForeground=True previewUnchanged=True");
        }

        Rectangle Bounds(nint page)
        {
            if (GetAncestor(page, 2) != window || !GetWindowRect(page, out var r))
                throw new InvalidOperationException("No preview bounds.");
            var box = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
            if (box.Width < 100 || box.Height < 160 || !Screen.FromHandle(page).WorkingArea.Contains(box))
                throw new InvalidOperationException("Hosted view not entirely visible.");
            foreach (int x in new[] { box.Left + 2, box.Right - 3 })
                foreach (int y in new[] { box.Top + 2, box.Bottom - 3 })
                    if (WindowFromPoint(new Point(x, y)) != page) throw new InvalidOperationException("Preview obscured.");
            return box;
        }

        string Capture(string file, nint page, string name)
        {
            Guard(file);
            var box = Bounds(page);
            using var bitmap = new Bitmap(box.Width, box.Height);
            using (var g = Graphics.FromImage(bitmap)) g.CopyFromScreen(box.Location, Point.Empty, box.Size);
            Guard(file);
            if (Bounds(page) != box) throw new InvalidOperationException("Preview moved.");
            var path = Path.Combine(root, name + ".png");
            using (var writer = new FileStream(path, FileMode.CreateNew)) bitmap.Save(writer, ImageFormat.Png);
            log($"frame={name} size={box.Width}x{box.Height}");
            return Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
        }

        void Released(Process child, string file, byte[] expected)
        {
            var timer = Stopwatch.StartNew();
            if (!child.WaitForExit(6000)) throw new TimeoutException("Old preview is still running.");
            for (;;)
            {
                try
                {
                    using var exclusive = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None);
                    if (exclusive.Length != expected.Length ||
                        !SHA256.HashData(exclusive).AsSpan().SequenceEqual(SHA256.HashData(expected)))
                        throw new InvalidDataException("Original changed.");
                    break;
                }
                catch (IOException) when (timer.ElapsedMilliseconds < 6500) { Thread.Sleep(80); }
            }
            log($"release={Path.GetFileName(file)} priorExited=True exitCode={child.ExitCode} exclusive=True unchanged=True");
        }
    }
}

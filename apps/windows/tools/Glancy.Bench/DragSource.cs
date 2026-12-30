namespace Glancy.Bench;

internal static partial class Desktop
{
    // A drag source is not entitled to foreground focus merely because it
    // became visible. Keep the reader active until the real pointer press.
    private sealed class SourceWindow : Form
    {
        protected override bool ShowWithoutActivation => true;
    }

    // Exercise the external CF_HDROP path without automating Explorer or
    // exposing a directory. Tile the verified windows inside the original
    // reader bounds. Windows can keep a nonactivating source behind the
    // foreground reader even after a successful SetWindowPos.
    internal static DragDropEffects DropFile(nint reader, int pid, string caption, string file,
        DragDropEffects allowed, Action<string> log)
    {
        var size = new Size(555, 710);
        Check(reader, pid, caption, size);
        var box = Area(reader);
        var end = new Point(box.Left + 240, box.Top + 320);
        var bounds = new Rectangle(box.Right, box.Top + 160, 360, 320);
        if (!Screen.FromHandle(reader).WorkingArea.Contains(bounds))
            throw new InvalidOperationException("The source must be on the same visible desktop.");
        using var source = new SourceWindow
        {
            Text = "Glancy.Bench",
            AutoScaleMode = AutoScaleMode.None,
            ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.None,
            StartPosition = FormStartPosition.Manual, Bounds = bounds
        };
        var data = new DataObject();
        data.SetData(DataFormats.FileDrop, false, new[] { file });
        int own = Environment.ProcessId;
        bool ready = false, cancelled = false, finished = false, driving = false, dropped = false;
        Check(reader, pid, caption, size);
        if (!Unchanged(reader, box)) throw new InvalidOperationException("The target moved.");
        source.Show();
        Application.DoEvents();
        nint handle = source.Handle;
        // Set the final physical rectangle after native creation.
        Check(reader, pid, caption, size);
        if (!Owned(handle, own) || !Unchanged(reader, box) ||
            !SetWindowPos(handle, -1, bounds.X, bounds.Y, bounds.Width, bounds.Height, 0x10)) // HWND_TOPMOST, SWP_NOACTIVATE
            throw new InvalidOperationException("Could not position the test source.");
        Application.DoEvents();
        Thread.Sleep(350);
        Application.DoEvents();
        var start = new Point(bounds.Left + 180, bounds.Top + 160);
        var rootAtStart = GetAncestor(WindowFromPoint(start), 2);
        log($"sourceVisible={Owned(handle, own)} readerForeground={GetForegroundWindow() == reader} " +
            $"sourceBounds={Unchanged(handle, bounds)} readerBounds={Unchanged(reader, box)} " +
            $"startHit={rootAtStart == handle} startReader={rootAtStart == reader} startOurs={Owned(rootAtStart, own)} " +
            $"endHit={GetAncestor(WindowFromPoint(end), 2) == reader} sourceDpi={GetDpiForWindow(handle)}");
        Check(reader, pid, caption, size);
        if (Area(handle) != bounds || !SafeTarget(start, handle) || !SafeTarget(end, reader))
            throw new InvalidOperationException("Drop target is not available.");
        Cursor.Position = start;
        Thread.Sleep(110);
        Application.DoEvents();
        source.QueryContinueDrag += (_, e) =>
        {
            var here = Cursor.Position;
            if (Volatile.Read(ref cancelled) || e.EscapePressed || AdditionalInput() ||
                (e.Action == DragAction.Drop && (!Volatile.Read(ref ready) || here != end)) ||
                !SafeTarget(here, bounds.Contains(here) ? handle : reader))
            {
                Volatile.Write(ref cancelled, true);
                e.Action = DragAction.Cancel;
            }
            else if (e.Action == DragAction.Drop)
                dropped = true;
        };

        Check(reader, pid, caption, size);
        if (!SafeTarget(start, handle) || !SafeTarget(end, reader))
            throw new InvalidOperationException("Drag source or reader obscured.");
        Send(reader, pid, [new Input { MouseFlags = 2 }], start, handle);
        DragDropEffects result;
        try
        {
            Application.DoEvents();
            Held(start);
            log($"pressed=True sourceForeground={GetForegroundWindow() == handle}");
            // OLE runs its own modal loop. An independent driver moves
            // the real pointer only while both test windows are verified.
            var drive = Task.Run(Drive);
            driving = true;
            try { result = source.DoDragDrop(data, allowed); }
            finally
            {
                Volatile.Write(ref finished, true);
                drive.GetAwaiter().GetResult();
            }
        }
        finally { if (!driving) Release(); }
        log($"ole={result} requested={allowed} dropped={dropped} cancelled={cancelled}");
        source.Close();
        Application.DoEvents();
        if (Volatile.Read(ref cancelled) || !Volatile.Read(ref ready) || !dropped)
            throw new InvalidOperationException("Interrupted OLE drag.");
        return result;

        bool SafeTarget(Point point, nint target)
        {
            var active = GetForegroundWindow();
            return (active == handle || active == reader) &&
                (target == handle ? bounds.Contains(point) : target == reader && box.Contains(point)) &&
                Owned(handle, own) && Owned(reader, pid) && Titled(reader, caption) &&
                GetDpiForWindow(reader) == 96 && GetDpiForWindow(handle) == 96 &&
                Unchanged(handle, bounds) && Unchanged(reader, box) &&
                GetAncestor(WindowFromPoint(point), 2) == target;
        }

        static bool Unchanged(nint window, Rectangle expected) =>
            GetWindowRect(window, out var r) &&
            Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom) == expected;

        void Held(Point current)
        {
            if (Volatile.Read(ref cancelled) || Volatile.Read(ref finished) ||
                GetAsyncKeyState(1) >= 0 || AdditionalInput() ||
                !SafeTarget(current, bounds.Contains(current) ? handle : reader) ||
                Cursor.Position != current)
                throw new InvalidOperationException("Lost the file drag.");
        }

        void Drive()
        {
            try
            {
                Thread.Sleep(170);
                var at = start;
                for (int i = 1; i <= 10; ++i)
                {
                    var next = new Point(start.X + (end.X - start.X) * i / 10,
                        start.Y + (end.Y - start.Y) * i / 10);
                    if (!SafeTarget(next, bounds.Contains(next) ? handle : reader))
                        throw new InvalidOperationException("Blocked file drag.");
                    Held(at);
                    Cursor.Position = at = next;
                    Thread.Sleep(48);
                }
                Held(end);
                Volatile.Write(ref ready, true);
            }
            finally { Release(); }
        }
    }
}

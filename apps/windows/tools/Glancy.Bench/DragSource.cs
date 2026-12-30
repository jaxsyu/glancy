namespace Glancy.Bench;

internal static partial class Desktop
{
    // Exercise the external CF_HDROP path without automating Explorer or
    // exposing a directory. The entire stroke stays inside the test reader.
    internal static DragDropEffects DropFile(nint reader, int pid, string caption, string file,
        DragDropEffects allowed)
    {
        var size = new Size(920, 710);
        Check(reader, pid, caption, size);
        var box = Area(reader);
        var end = new Point(box.Left + 630, box.Top + 430);
        var bounds = new Rectangle(box.Left + 30, box.Top + 60, 360, 320);
        using var source = new Form
        {
            Text = "Glancy.Bench",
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
        Check(handle, own);
        if (Area(handle) != bounds || !SafeTarget(end, reader))
            throw new InvalidOperationException("Drop target is not available.");
        var (_, start) = Hover(handle, own, bounds.Size, new Point(180, 160));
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

        Check(handle, own);
        Send(handle, own, [new Input { MouseFlags = 2 }], start);
        DragDropEffects result;
        try
        {
            Application.DoEvents();
            Held(start);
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
        source.Close();
        Application.DoEvents();
        if (Volatile.Read(ref cancelled) || !Volatile.Read(ref ready) || !dropped)
            throw new InvalidOperationException("Interrupted OLE drag.");
        return result;

        bool SafeTarget(Point point, nint target)
        {
            var active = GetForegroundWindow();
            return (active == handle || active == reader) && box.Contains(point) &&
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

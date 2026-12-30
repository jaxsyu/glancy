using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using Glancy.Tests;

namespace Glancy.Bench;

internal static partial class Program
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint pid);

    private sealed partial class Series
    {
        // This channel is only available with the explicitly verified Diag
        // host. Do not save text, source paths or the full metrics response.
        private string ObserveReader(int pid, string phase, bool depth)
        {
            if (mode != (depth ? "depth-md" : "retention-md"))
                throw new InvalidOperationException("Expected the relevant diagnostic trial.");
            using var pipe = new NamedPipeClientStream(".", "glancy-w31-" + pid,
                PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            pipe.Connect(2500);
            if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var server) || server != pid)
                throw new InvalidDataException("Unexpected diagnostic process.");
            using var reply = new StreamReader(pipe, Encoding.UTF8, false, 1024, true);
            if (depth)
            {
                var sample = Send("metrics", "version user load loadSource previousLoad commitSource restore line dpi host first " +
                    "limit mounted peak changes retired tracking measured globalOffset globalMax requested requestedMax");
                var hit = Send("hit", "user version block offset y line kind missing");
                if (phase == "01-deep" && (!Timings.ValidDepth(sample) || hit.Contains("missing=1", StringComparison.Ordinal)))
                    throw new InvalidDataException("Expected an interior reading point at 65–75%.");
            }
            return Send("resources", null);

            string Send(string command, string? fields)
            {
                using var limit = new CancellationTokenSource(3500);
                pipe.WriteAsync(Encoding.UTF8.GetBytes(command + "\n"), limit.Token).AsTask().GetAwaiter().GetResult();
                var text = reply.ReadLineAsync(limit.Token).AsTask().GetAwaiter().GetResult();
                if (text == null || !text.StartsWith("ok ", StringComparison.Ordinal))
                    throw new InvalidDataException("No diagnostic result.");
                if (fields != null)
                {
                    var keys = fields.Split(' ');
                    text = string.Join(' ', text.Split(' ').Where(f =>
                        f.IndexOf('=') is > 0 and var i && keys.Contains(f[..i])));
                }
                log($"phase={phase} {command} {text}");
                return text;
            }
        }

        internal void Retention(byte[] trail)
        {
            // Launch one batch. Diag does not listen for cross-process file
            // deliveries. Never activate a background window or send to it.
            NoOtherReaders(name: "Glancy.Diag");
            var picture = Path.Combine(root, "trail.png");
            using (var stream = new FileStream(picture, FileMode.CreateNew)) stream.Write(trail);
            var keeper = new Series(exe, root, "warm-md", "# Harbour\n\nKeep this window open."u8.ToArray(), log);
            var pages = PdfSamples.Journal(500, false);
            log($"bookBytes={pages.Length} sha256={Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(pages))}");
            var book = new Series(exe, root, "cycle-pdf", pages, log);
            var first = keeper.Write(0);
            var markdown = Write(1);
            var pdf = book.Write(2);
            var info = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                ArgumentList = { "--retention", "--segmented", first, markdown, pdf }
            };
            using var reader = Process.Start(info) ?? throw new InvalidOperationException("Cannot launch Diag.");
            int pid = reader.Id;
            log($"diagnostic pid={pid} retention=True");
            var active = WaitForWindow(reader, pdf, 0, out _);
            bool closing = false;
            try
            {
                Thread.Sleep(1800);
                Guard(pdf);
                var opened = ObserveReader(pid, "open", false);
                Exercise(pdf, markdown, true);
                Exercise(markdown, first, false);
                var watch = Stopwatch.StartNew();
                string result = "";
                foreach (int delay in new[] { 0, 850, 3000, 6200 })
                {
                    Thread.Sleep((int)Math.Max(0, delay - watch.ElapsedMilliseconds));
                    Guard(first);
                    reader.Refresh();
                    log($"afterCloseMs={watch.ElapsedMilliseconds} handles={reader.HandleCount} threads={reader.Threads.Count}");
                    result = ObserveReader(pid, "keeper-" + delay, false);
                }
                Guard(first);
                closing = true;
                Desktop.Close(active, reader);
                log("diagnosticExit=0");
                Verify(picture, trail);
                File.Delete(picture);
                keeper.RemoveCopy(first);
                RemoveCopy(markdown);
                book.RemoveCopy(pdf);
                NoOtherReaders(name: "Glancy.Diag");
                if (!Timings.ReleasedPair(opened, result))
                    throw new InvalidDataException("Review diagnostic counts or surviving objects.");
            }
            catch
            {
                if (!reader.HasExited && !closing)
                {
                    try
                    {
                        var name = new[] { pdf, markdown, first }.Single(file =>
                            Desktop.Candidate(pid, 0, Path.GetFileName(file)) == active);
                        Guard(name);
                        ReaderPixels.Save(active, pid, Path.Combine(root, "failure.png"));
                    }
                    catch (Exception error) { log($"captureStopped={error.GetType().Name}"); }
                }
                throw;
            }

            void Exercise(string file, string next, bool isPdf)
            {
                Guard(file);
                var kind = isPdf ? "pdf" : "md";
                FindEnd(active, pid, isPdf);
                Thread.Sleep(420);
                Guard(file);
                ReaderPixels.Save(active, pid, Path.Combine(root, kind + "-hit.png"));
                Desktop.Keys(active, pid, Keys.Escape);
                Thread.Sleep(300);
                Guard(file);
                Jump(active, pid, isPdf);
                Thread.Sleep(900);
                Guard(file);
                ReaderPixels.Save(active, pid, Path.Combine(root, kind + "-jump.png"));
                ObserveReader(pid, kind + "-jump", false);
                Verify(file, isPdf ? pages : input);
                Guard(file);
                closing = true;
                Desktop.Keys(active, pid, Keys.Menu, Keys.F4);
                var old = active;
                active = WaitForWindow(reader, next, old, out _);
                Thread.Sleep(420);
                Guard(next);
                if (Desktop.Owned(old, pid)) throw new InvalidOperationException("The old window is still visible.");
                closing = false;
            }

            void Guard(string file)
            {
                Desktop.Check(active, pid, Path.GetFileName(file), new Size(920, 710));
                if (reader.HasExited || !string.Equals(reader.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase)
                    || Desktop.Title(active) != Path.GetFileName(file) + " — Glancy")
                    throw new InvalidOperationException("Unexpected diagnostic reader.");
            }
        }
    }
}

using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;

namespace Glancy.Bench;

internal static partial class Program
{
    private sealed partial class Series
    {
        internal void ReadOnlyDocument(bool full)
        {
            bool pdf = mode == "readonly-pdf";
            var directory = new DirectoryInfo(Path.Combine(root, Guid.NewGuid().ToString("N")));
            if (Path.Exists(directory.FullName)) throw new IOException("Expected an unused sample folder.");
            directory.Create();
            var name = pdf ? "夜读 报告.pdf" : "夜读 记录.md";
            var file = Path.Combine(directory.FullName, name);
            using (var stream = new FileStream(file, FileMode.CreateNew)) stream.Write(input);

            // Deny writes for our identity on this newly generated tree only.
            // A read-only file attribute alone would leave the folder writable.
            using var user = WindowsIdentity.GetCurrent();
            var deny = new FileSystemAccessRule(user.User ?? throw new InvalidOperationException("No current SID."),
                FileSystemRights.Write | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None, AccessControlType.Deny);
            var acl = Access();
            var initial = acl.GetSecurityDescriptorSddlForm(AccessControlSections.Access);
            acl.AddAccessRule(deny);
            try
            {
                directory.SetAccessControl(acl);
                Denied(Path.Combine(directory.FullName, "create.test"), FileMode.CreateNew);
                Denied(file, FileMode.Open);
                log("folderCreateDenied=True fileWriteDenied=True");
                var before = Snapshot("before");
                ReadAndRefresh(file, pdf, full);
                var after = Snapshot("after");
                if (before != after) throw new InvalidDataException("File or directory modification time changed.");
            }
            finally
            {
                var current = Access();
                current.RemoveAccessRuleSpecific(deny);
                directory.SetAccessControl(current);
                if (initial != Access().GetSecurityDescriptorSddlForm(AccessControlSections.Access))
                    throw new InvalidOperationException("Unexpected permissions after restoring the fixture.");
                log("fixtureAccessRestored=True");
            }

            var next = Path.Combine(root, "replacement.tmp");
            using (var replacement = new FileStream(next, FileMode.CreateNew)) replacement.Write(input);
            Verify(file, input);
            File.Replace(next, file, null);
            Verify(file, input);
            log("replaceable=True");
            File.Delete(file);
            directory.Delete();

            DirectorySecurity Access()
            {
                directory.Refresh();
                if (!directory.Exists || directory.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    throw new InvalidDataException("Unexpected test folder.");
                return directory.GetAccessControl(AccessControlSections.Access);
            }

            static void Denied(string path, FileMode create)
            {
                try
                {
                    using var handle = File.Open(path, create, FileAccess.Write);
                    throw new InvalidOperationException("The generated sample is writable.");
                }
                catch (UnauthorizedAccessException) { }
            }

            (long, long) Snapshot(string phase)
            {
                _ = Access();
                if (!Directory.GetFileSystemEntries(directory.FullName).SequenceEqual([file]))
                    throw new InvalidDataException("Unexpected sample directory contents.");
                Verify(file, input);
                var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
                var modified = File.GetLastWriteTimeUtc(file).Ticks;
                var folder = directory.LastWriteTimeUtc.Ticks;
                log($"phase={phase} sha256={hash} fileTicks={modified} dirTicks={folder} entries=1");
                return (modified, folder);
            }
        }

        private void ReadAndRefresh(string file, bool pdf, bool full)
        {
            string anchor = pdf ? "Section 2" : "Coast-0096";
            using var reader = Start(file, out _);
            int pid = reader.Id;
            log($"readOnly pid={pid} sample={Path.GetFileName(file)}");
            nint window = WaitForWindow(reader, file, 0, out _);
            try
            {
                Thread.Sleep(1000);
                Guard();
                using var pixels = new ReaderPixels(window, finder: true);
                pixels.PointAtDocument(window, pid);
                Key(Keys.ControlKey, Keys.F);
                Desktop.Type(window, pid, anchor.ToLowerInvariant());
                Observe("01-hit");
                if (full)
                {
                    Key(Keys.ControlKey, Keys.Oemplus);
                    Observe("02-zoom");
                    Key(Keys.F5);
                    if (pdf)
                    {
                        // Reloaded PDF text has no active copy target until
                        // the user explicitly advances to a fresh result.
                        Thread.Sleep(900);
                        Guard();
                        ReaderPixels.Save(window, pid, Path.Combine(root, "03-reload.png"));
                        ExpectNoHitCopy(window, pid);
                        log("reloadStaleCopy=False");
                        Key(Keys.Enter);
                        Observe("04-current");
                    }
                    else Observe("03-reload");
                    Key(Keys.ControlKey, Keys.D0);
                }
                Key(Keys.Escape);
                Guard();
            }
            catch
            {
                FailedMeasurement(window, reader, file);
                throw;
            }
            Desktop.Close(window, reader);
            log($"readerExit={reader.ExitCode}");

            void Guard() => Desktop.Check(window, pid, Path.GetFileName(file), new Size(920, 710));

            void Key(params Keys[] keys)
            {
                Guard();
                Desktop.Keys(window, pid, keys);
                Thread.Sleep(240);
                Guard();
            }

            void Observe(string phase)
            {
                Thread.Sleep(900);
                Guard();
                ReaderPixels.Save(window, pid, Path.Combine(root, phase + ".png"));
                CopyMatch(window, pid, anchor, pdf);
                log($"phase={phase} copied={anchor}");
            }
        }
    }
}

using System.IO;
using Glancy.Files;
using Glancy.Pdf;
using Glancy.Reading;
using Xunit;

namespace Glancy.Tests;

public class DocumentMonitorTests
{
    [Theory]
    [InlineData(".MarKDown")]
    [InlineData(".PdF")]
    public async Task LongReadOnlyPathsSurviveDeliverySearchAndReload(string extension)
    {
        var root = Directory.CreateTempSubdirectory("glancy-path-");
        var first = Path.Combine(root.FullName, new string('甲', 140));
        var folder = Path.Combine(first, new string('乙', 128));
        var path = Path.Combine(folder, "北岸 (cafe\u0301 📚)" + extension);
        var pdf = Handoff.Pdf(path);
        byte[] original = pdf ? PdfSamples.Journal(2, false) : "# 北岸\r\n\n夜读 Site-002\n"u8.ToArray();
        void CheckUnlocked()
        {
            using var exclusive = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None);
            Assert.Equal(original.LongLength, exclusive.Length);
        }

        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(path, original);
            File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
            var stamp = File.GetLastWriteTimeUtc(path);
            Assert.True(path.Length > 260);
            var encoded = LaunchBatch.Create(DocumentPaths.Arguments([path])).Encode();
            using var input = new MemoryStream(encoded);
            var received = await LaunchBatch.Read(input, default);
            Assert.Equal(0, received.Rejected);
            Assert.Equal(path, Assert.Single(received.Paths));
            Assert.Equal(extension == ".PdF", pdf);

            var snapshot = Utf8DocumentReader.ReadSnapshot(path);
            Assert.Equal(DocumentReadStatus.Read, snapshot.Status);
            Assert.Equal(original, snapshot.Bytes);
            Assert.NotNull(snapshot.Revision);
            if (pdf)
            {
                await using var book = await PdfBook.Open(snapshot.Bytes, default);
                var matches = await book.Find("site-002", 0, default);
                Assert.Equal("Site-002", await book.SelectedText(Assert.Single(matches.Matches), default));
                Assert.Equal(2, book.Pages.Count);
                var next = Utf8DocumentReader.ReadSnapshot(path, expected: snapshot.Revision);
                Assert.Equal(original, next.Bytes);
                CheckUnlocked();
            }
            else
            {
                var loaded = ReadingSession.LoadMarkdown(path, 1, default, expected: snapshot.Revision);
                Assert.NotNull(loaded.Document);
                var model = loaded.Document.Document;
                Assert.Equal("Site-002", Assert.Single(TextSearch.Find(model, "site-002")).Text(model));
                var next = ReadingSession.LoadMarkdown(path, 2, default, model, snapshot.Revision);
                Assert.Same(model, next.Document?.Document);
                CheckUnlocked();
            }
            Assert.True(DocumentMonitor.Matches(path, snapshot.Revision));
            Assert.True(File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly));
            Assert.Equal(stamp, File.GetLastWriteTimeUtc(path));
            Assert.Equal(original, File.ReadAllBytes(path));
            Assert.Equal(path, Assert.Single(Directory.EnumerateFileSystemEntries(folder)));
        }
        finally
        {
            if (File.Exists(path))
            {
                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
            }
            if (Directory.Exists(folder)) Directory.Delete(folder);
            if (Directory.Exists(first)) Directory.Delete(first);
            root.Delete();
        }
    }

    [Fact]
    public void VerifiedDirectoryHandleCannotBeReplacedByARegularFile()
    {
        var directory = Directory.CreateTempSubdirectory("glancy-dir-");
        var path = Path.Combine(directory.FullName, "稿.md");
        try
        {
            File.WriteAllText(path, "open");
            using var folder = LocalFile.Open(directory.FullName, out var status, directory: true);
            Assert.Equal(DocumentReadStatus.Read, status);
            Assert.NotNull(folder);
            Assert.True(File.GetAttributes(folder).HasFlag(FileAttributes.Directory));
            using var wrong = LocalFile.Open(path, out var invalid, directory: true);
            Assert.Null(wrong);
            Assert.NotEqual(DocumentReadStatus.Read, invalid);
            Assert.Equal("open", Utf8DocumentReader.ReadText(path).Text);
        }
        finally
        {
            File.Delete(path);
            directory.Delete();
        }
    }

    [Fact]
    public async Task SnapshotReplacedDuringPreparationIsNotCurrentAtPresentation()
    {
        var directory = Directory.CreateTempSubdirectory("glancy-snapshot-");
        var path = Path.Combine(directory.FullName, "稿.md");
        var next = Path.Combine(directory.FullName, "稿2.md");
        try
        {
            File.WriteAllText(path, "第一版");
            File.WriteAllText(next, "第二版");
            File.SetLastWriteTimeUtc(next, File.GetLastWriteTimeUtc(path));
            var permit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var read = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var check = Task.Run(async () =>
            {
                var result = ReadingSession.LoadMarkdown(path, 1, default);
                read.SetResult();
                await permit.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.NotNull(result.Document);
                return DocumentMonitor.Matches(path, result.Document.Revision);
            });
            await read.Task.WaitAsync(TimeSpan.FromSeconds(5));
            File.Move(next, path, true);
            permit.SetResult();
            Assert.False(await check);
            var current = ReadingSession.LoadMarkdown(path, 2, default).Document;
            Assert.NotNull(current);
            Assert.True(DocumentMonitor.Matches(path, current.Revision));
            var unchanged = ReadingSession.LoadMarkdown(path, 3, default, current.Document);
            Assert.Same(current.Document, unchanged.Document?.Document);
        }
        finally
        {
            File.Delete(path);
            File.Delete(next);
            directory.Delete();
        }
    }

    [Fact]
    public async Task AtomicReplaceAndRecreationDoNotRequireAPersistentFileHandle()
    {
        var directory = Directory.CreateTempSubdirectory("glancy-watch-");
        var path = Path.Combine(directory.FullName, "方案 (1).md");
        var next = Path.Combine(directory.FullName, "copy.md");
        using var stop = new CancellationTokenSource();
        var replaced = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var removed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var recreated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var saved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Changed()
        {
            try
            {
                using var input = new FileStream(path, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(input);
                switch (reader.ReadToEnd())
                {
                    case "new": replaced.TrySetResult(); break;
                    case "created": recreated.TrySetResult(); break;
                    case "saved": saved.TrySetResult(); break;
                }
            }
            catch (FileNotFoundException) { removed.TrySetResult(); }
            catch (IOException) { /* A writer still owns the file. */ }
        }
        Task? watch = null;
        try
        {
            File.WriteAllText(path, "old");
            var revision = Utf8DocumentReader.ReadText(path).Revision;
            Assert.NotNull(revision);
            watch = DocumentMonitor.Run(path, revision, Changed, stop.Token);
            if (watch.IsFaulted)
                await watch;
            Assert.False(watch.IsCompleted);
            File.WriteAllText(next, "new");
            File.SetLastWriteTimeUtc(next, File.GetLastWriteTimeUtc(path));
            File.Move(next, path, true);
            await replaced.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(DocumentMonitor.Matches(path, revision));
            File.Delete(path);
            await removed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            File.WriteAllText(path, "created");
            await recreated.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("created", Utf8DocumentReader.ReadText(path).Text);
            File.WriteAllText(path, "saved");
            await saved.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("saved", Utf8DocumentReader.ReadText(path).Text);
        }
        finally
        {
            stop.Cancel();
            if (watch != null)
                await watch.WaitAsync(TimeSpan.FromSeconds(5));
            File.Delete(path);
            File.Delete(next);
            directory.Delete();
        }
    }
}

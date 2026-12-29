using System.IO;
using Glancy.Files;
using Glancy.Reading;
using Xunit;

namespace Glancy.Tests;

public class DocumentMonitorTests
{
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

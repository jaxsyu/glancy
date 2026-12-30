using System.IO;
using Glancy.Files;
using Xunit;

namespace Glancy.Tests;

public class FileRevisionTests
{
    [Fact]
    public void AttachmentCheckDoesNotFollowAReplacementWithMatchingTimestamp()
    {
        var folder = Directory.CreateTempSubdirectory("glancy-attachment-");
        var path = Path.Combine(folder.FullName, "会议 (1).txt");
        var other = Path.Combine(folder.FullName, "next.txt");
        try
        {
            File.WriteAllText(path, "old");
            File.WriteAllText(other, "new");
            File.SetLastWriteTimeUtc(other, File.GetLastWriteTimeUtc(path));
            var expected = Utf8DocumentReader.ReadText(path).Revision!.Value;
            Assert.Equal(AttachmentAction.Open, LocalAttachment.Inspect(path, expected, default).Action);
            File.Move(other, path, true);
            Assert.Throws<IOException>(() => LocalAttachment.Inspect(path, expected, default));
            Assert.False(DocumentMonitor.Matches(path, expected));
            Assert.Throws<OperationCanceledException>(() => LocalAttachment.Inspect(path, expected, new(true)));
            Assert.Equal("new", File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
            File.Delete(other);
            folder.Delete();
        }
    }

    [Fact]
    public void ReplacingWithEqualLengthAndTimeStillChangesIdentity()
    {
        var folder = Directory.CreateTempSubdirectory("glancy-doc-");
        var path = Path.Combine(folder.FullName, "a # (1).md");
        var other = Path.Combine(folder.FullName, "next.md");
        try
        {
            File.WriteAllText(path, "old");
            File.WriteAllText(other, "new");
            File.SetLastWriteTimeUtc(other, File.GetLastWriteTimeUtc(path));
            var old = Utf8DocumentReader.ReadText(path);
            File.Move(other, path, true);
            var next = Utf8DocumentReader.ReadText(path);
            Assert.Equal("old", old.Text);
            Assert.Equal("new", next.Text);
            Assert.NotNull(old.Revision);
            Assert.NotNull(next.Revision);
            Assert.Equal(old.Revision.Value.Size, next.Revision.Value.Size);
            Assert.Equal(old.Revision.Value.WriteTime, next.Revision.Value.WriteTime);
            Assert.NotEqual(old.Revision.Value.FileId, next.Revision.Value.FileId);
            var stale = Utf8DocumentReader.ReadSnapshot(path, expected: old.Revision);
            Assert.Equal(DocumentReadStatus.Changed, stale.Status);
            Assert.Empty(stale.Bytes);
            Assert.Null(Reading.ReadingSession.LoadMarkdown(path, 1, default, expected: old.Revision).Document);
            Assert.Equal("new", Utf8DocumentReader.ReadText(path, expected: next.Revision).Text);
            File.Delete(path);
            Assert.Equal(DocumentReadStatus.Missing, Utf8DocumentReader.ReadText(path).Status);
        }
        finally
        {
            File.Delete(path);
            File.Delete(other);
            folder.Delete();
        }
    }
}

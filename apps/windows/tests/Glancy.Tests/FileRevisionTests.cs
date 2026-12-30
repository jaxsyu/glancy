using System.IO;
using Glancy.Files;
using Xunit;

namespace Glancy.Tests;

public class FileRevisionTests
{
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

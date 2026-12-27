using System.IO;
using System.Windows.Controls;
using System.Windows.Documents;
using Glancy.Reading;
using Glancy.View;
using Xunit;

namespace Glancy.Tests;

public sealed class LocalImageLoaderTests
{
    [Fact]
    public async Task SharesOneFrozenBitmapAcrossReferencesAndKeepsAltOnFailure()
    {
        var dir = Directory.CreateTempSubdirectory("glancy-png-");
        try
        {
            var md = Path.Combine(dir.FullName, "note.md");
            var png = Path.Combine(dir.FullName, "pixel.png");
            var damaged = LocalImageTests.Pixel();
            damaged[42] ^= 1;
            File.WriteAllBytes(png, LocalImageTests.Pixel());
            File.WriteAllBytes(Path.Combine(dir.FullName, "broken.png"), damaged);
            File.WriteAllText(md, "![甲](pixel.png)\n\n![乙](pixel.png)\n\n![缺图](broken.png)");
            var loaded = ReadingSession.LoadMarkdown(md, 1, default);
            var session = Assert.IsType<SessionDocument>(loaded.Document);
            var images = await Task.Run(() => LocalImageLoader.Load(session, default));
            var bitmap = Assert.Single(images).Value;
            Assert.True(bitmap.IsFrozen);
            Assert.Equal((1, 1), (bitmap.PixelWidth, bitmap.PixelHeight));
            File.Delete(png);

            StaTest.RunSta(() =>
            {
                var view = ReadingDocumentView.Create(session.Document, images);
                Inline InlineAt(int index) => Assert.IsType<Paragraph>(view.BlockRoots[index]).Inlines.FirstInline!;
                for (var i = 0; i < 2; i++)
                {
                    var container = Assert.IsType<InlineUIContainer>(InlineAt(i));
                    Assert.Same(bitmap, Assert.IsType<Image>(container.Child).Source);
                }
                Assert.Equal("缺图", Assert.IsType<Run>(InlineAt(2)).Text);
            });

            Assert.Empty(LocalImageLoader.Load(session, default));
            Assert.Throws<OperationCanceledException>(() => LocalImageLoader.Load(session, new CancellationToken(true)));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}

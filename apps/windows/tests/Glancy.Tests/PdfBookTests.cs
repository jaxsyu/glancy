using System.IO;
using static Glancy.Tests.PdfSamples;
using Glancy.Pdf;
using Xunit;

namespace Glancy.Tests;

// These fixtures intentionally hold the process-wide PDF queue or wait on
// named kernel objects. Keep unrelated STA joins and CPU stress tests out
// of the timed intervals. The races within each test still run concurrently.
[CollectionDefinition(nameof(ProcessDeadlines), DisableParallelization = true)]
public sealed class ProcessDeadlines { }

[Collection(nameof(ProcessDeadlines))]
public sealed class PdfBookTests
{
    [Theory]
    [InlineData("报告.pdf", 44)]
    [InlineData("报告-40页.pdf", 40)]
    public async Task ReportRendersOnlyRequestedPageFromFileSnapshot(string name, int count)
    {
        var data = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name));
        await using var book = await PdfBook.Open(data, default);
        Assert.Equal(count, book.Pages.Count);
        Assert.True(book.CanCopy);
        var pixels = await book.Render(count - 3, 480, 640, default);
        Assert.Equal(480 * 640 * 4, pixels.Bgr32.Length);
        Assert.True(pixels.Bgr32.Count(v => v < 160) > 100);
    }

    [Theory]
    [InlineData(0, 612, 792)]
    [InlineData(90, 792, 612)]
    [InlineData(180, 612, 792)]
    [InlineData(270, 792, 612)]
    public async Task RotationAndPageColorsRemainNative(int rotation, int width, int height)
    {
        var data = Single("1 0 0 rg 10 10 592 772 re f", rotation);
        var book = await PdfBook.Open(data, default);
        Assert.Equal(new PageSize(width, height), Assert.Single(book.Pages));
        var pixels = await book.Render(0, width, height, default);
        var mid = 4 * (height / 2 * width + width / 2);
        Assert.Equal(0, pixels.Bgr32[mid]);
        Assert.Equal(0, pixels.Bgr32[mid + 1]);
        Assert.Equal(255, pixels.Bgr32[mid + 2]);
        Assert.Equal(255, pixels.Bgr32[0]);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => book.Render(1, 10, 10, default));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => book.Render(0, 10000, 10000, default));
        await book.DisposeAsync();
        await book.DisposeAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => book.Render(0, 100, 100, default));
    }

    [Fact]
    public async Task CancellationAndBadInputDoNotPoisonOtherReaders()
    {
        await using var survivor = await PdfBook.Open(Single(""), default);
        var invalid = await Assert.ThrowsAsync<PdfException>(() => PdfBook.Open("abc"u8.ToArray(), default));
        Assert.Equal(PdfIssue.Invalid, invalid.Issue);
        var broken = await Assert.ThrowsAsync<PdfException>(() => PdfBook.Open("%PDF-1.4"u8.ToArray(), default));
        Assert.Equal(PdfIssue.Damaged, broken.Issue);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            PdfBook.Open(Single(""), new CancellationToken(true)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            survivor.Render(0, 10, 10, new CancellationToken(true)));
        Assert.Equal(400, (await survivor.Render(0, 10, 10, default)).Bgr32.Length);
    }

    [Fact]
    public async Task BrokenTextMapIsDifferentFromAnImageOnlyPage()
    {
        await using var doc = await PdfBook.Open(PdfSamples.Unreadable(), default);
        var match = await doc.Find("A", 0, default);
        Assert.Equal(TextAccess.Unreadable, match.Access);
        Assert.Empty(match.Matches);
        Assert.Null(await doc.SelectedText(doc.AllText, default));
        var drawing = await doc.Render(0, 612, 792, default);
        Assert.Contains(drawing.Bgr32, b => b < 80);
    }

    [Theory]
    [InlineData(50, true)]
    [InlineData(500, false)]
    public async Task SurveyProfilesHaveVisibleContentAndUniquePageTargets(int count, bool withImages)
    {
        var bytes = PdfSamples.Journal(count, withImages);
        if (withImages) Assert.InRange(bytes.Length, 10_400_000, 10_610_000);
        await using var doc = await PdfBook.Open(bytes, default);
        Assert.Equal(count, doc.Pages.Count);
        var match = await doc.Find($"Site-{count:D3}", 0, default);
        Assert.Equal(count - 1, Assert.Single(match.Matches).Start.Block);
        var page = await doc.Render(0, 612, 792, default);
        if (withImages)
            Assert.InRange(page.Bgr32[(560 * 612 + 100) * 4], (byte)100, (byte)150);
    }

    [Fact]
    public async Task CancellingQueuedWorkDoesNotWaitForUnrelatedPageOrLeakOnClose()
    {
        await using var book = await PdfBook.Open(Single(""), default);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var gate = new ManualResetEventSlim();
        using var token = new CancellationTokenSource();
        var busy = PdfWorker.Run(PdfPriority.Visible, default, () =>
        {
            entered.SetResult();
            return gate.Wait(TimeSpan.FromSeconds(8));
        });
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var pending = PdfBook.Open(Single(""), token.Token);
            var render = book.Render(0, 100, 100, token.Token);
            var waiting = book.Render(0, 100, 100, default);
            token.Cancel();
            var cancelled = PdfBook.Open(Single(""), token.Token);
            foreach (Task task in new Task[] { pending, render, cancelled })
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(TimeSpan.FromSeconds(2)));
            var close = book.DisposeAsync().AsTask();
            Assert.Same(close, book.DisposeAsync().AsTask());
            gate.Set();
            await close;
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        }
        finally
        {
            gate.Set();
            Assert.True(await busy);
        }
    }

    [Fact]
    public async Task NativeWorkDoesNotOverlapAndVisiblePagesPassIndexing()
    {
        var order = new List<int>();
        var active = 0;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var gate = new ManualResetEventSlim();
        Task<int> Add(int id, PdfPriority priority) => PdfWorker.Run(priority, default, () =>
        {
            Assert.Equal(1, Interlocked.Increment(ref active));
            try
            {
                if (id == 0)
                {
                    entered.SetResult();
                    Assert.True(gate.Wait(TimeSpan.FromSeconds(5)));
                }
                order.Add(id);
                return id;
            }
            finally { Interlocked.Decrement(ref active); }
        });
        var first = Add(0, PdfPriority.Index);
        Task<int> index, visible, release;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            index = Add(1, PdfPriority.Index);
            visible = Add(2, PdfPriority.Visible);
            release = Add(3, PdfPriority.Release);
        }
        finally
        {
            gate.Set();
            await first;
        }
        await Task.WhenAll(first, index, visible, release);
        Assert.Equal(new[] { 0, 3, 2, 1 }, order);
    }
}

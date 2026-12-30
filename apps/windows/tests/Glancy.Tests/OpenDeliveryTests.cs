using System.IO;
using Xunit;
using Glancy.Files;
using Glancy.Pdf;
using Glancy.Reading;

namespace Glancy.Tests;

[Collection(nameof(ProcessDeadlines))]
public class OpenDeliveryTests
{
    [Fact]
    public async Task PrimaryLaunchUsesTheSinglePreparedReadOnWindows()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.md");
        try
        {
            File.WriteAllText(path, "清晨第一班车");
            using var session = ReadingSession.PrepareFirst(LaunchBatch.Create(DocumentPaths.Arguments([path])));
            Assert.NotNull(session);
            var id = session.BeginLoad(path, null, out var initial);
            Assert.NotNull(initial);
            var result = await initial;
            Assert.True(session.IsCurrent(id));
            Assert.Equal(id, result.LoadId);
            Assert.Equal("清晨第一班车", result.Document!.Document.SourceText);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ProcessIdentityAloneCannotSubstituteForEitherEndpoint()
    {
        int pid = Environment.ProcessId;
        Guid signal = Guid.NewGuid(), id = Guid.NewGuid();
        using var endpoint = new LaunchSection(signal, Guid.Empty);
        var body = LaunchBatch.Create([Path.GetFullPath("test.md")]).Encode();
        using var request = new LaunchSection(id, signal, body);
        using var unrelated = System.IO.MemoryMappedFiles.MemoryMappedFile.CreateNew(null, 256 * 1024);
        Assert.Equal(signal, LaunchSection.Signal(pid, endpoint.Handle));
        Assert.Equal(Guid.Empty, LaunchSection.Signal(pid, request.Handle));
        Assert.Equal(Guid.Empty, LaunchSection.Signal(pid, unrelated.SafeMemoryMappedFileHandle.DangerousGetHandle()));
        Assert.Null(LaunchSection.Packet(pid, endpoint.Handle, signal, out _, out _));
        Assert.Null(LaunchSection.Packet(pid, request.Handle, Guid.NewGuid(), out _, out _));
        Assert.Null(LaunchSection.Packet(0, request.Handle, signal, out _, out _));
        Assert.Equal(body, LaunchSection.Packet(pid, request.Handle, signal, out var ticket, out _));
        Assert.Equal(id, ticket);
    }

    [Fact]
    public async Task StartupDoesNotAcknowledgeOrReplayAnExpiredBatch()
    {
        using var owner = new OpenDelivery();
        Assert.Equal(DeliveryStatus.Listening, await owner.Start([]));
        using var early = new OpenDelivery();
        Assert.Equal(DeliveryStatus.Busy, await early.Start([Path.GetFullPath("expired.md")]));
        var received = new List<LaunchBatch>();
        owner.Ready((batch, token) =>
        {
            token.ThrowIfCancellationRequested();
            lock (received) received.Add(batch);
            return Task.CompletedTask;
        });
        using var next = new OpenDelivery();
        string current = Path.GetFullPath("current.md");
        Assert.Equal(DeliveryStatus.Delivered, await next.Start([current]));
        lock (received)
            Assert.Equal(current, Assert.Single(Assert.Single(received).Paths));
    }

    [Fact]
    public async Task RelaunchWaitsForTheRetiringOwnerToFlush()
    {
        int deliveries = 0;
        Task Receive(LaunchBatch batch, CancellationToken token)
        {
            Interlocked.Increment(ref deliveries);
            return Task.CompletedTask;
        }
        var first = new OpenDelivery();
        using var next = new OpenDelivery();
        Task<DeliveryStatus> result;
        try
        {
            Assert.Equal(DeliveryStatus.Listening, await first.Start([], Receive));
            first.Retire();
            result = next.Start([Path.GetFullPath("稿.md")], Receive);
            await Task.Delay(100);
        }
        finally { first.Dispose(); }
        Assert.Equal(DeliveryStatus.Listening, await result);
        using var last = new OpenDelivery();
        Assert.Equal(DeliveryStatus.Delivered, await last.Start([], Receive));
        Assert.Equal(1, deliveries);
    }

    [Fact]
    public async Task AStalledHandoffExpiresBeforeTheSenderReportsFailure()
    {
        using var owner = new OpenDelivery();
        var expired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task Receive(LaunchBatch batch, CancellationToken token)
        {
            if (batch.Paths.Length == 0)
                return;
            try { await Task.Delay(Timeout.Infinite, token); }
            finally { expired.SetResult(); }
        }
        Assert.Equal(DeliveryStatus.Listening, await owner.Start([], Receive));
        using var sender = new OpenDelivery();
        Assert.Equal(DeliveryStatus.Busy, await sender.Start([Path.GetFullPath("稿.md")], Receive));
        Assert.True(expired.Task.IsCompletedSuccessfully);
        using var next = new OpenDelivery();
        Assert.Equal(DeliveryStatus.Delivered, await next.Start([], Receive));
    }

    [Fact]
    public async Task ConcurrentSendersKeepOneBatchEachAndInvalidInputDoesNotStick()
    {
        var got = new List<LaunchBatch>();
        Task Receive(LaunchBatch batch, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            lock (got) got.Add(batch);
            return Task.CompletedTask;
        }

        using var owner = new OpenDelivery();
        Assert.Equal(DeliveryStatus.Listening, await owner.Start([], Receive));
        using var oversize = new OpenDelivery();
        Assert.Equal(DeliveryStatus.Busy,
            await oversize.Start([@"C:\" + new string('a', OpenPacket.Maximum)], Receive));
        var paths = Enumerable.Range(0, 4).Select(i => Path.GetFullPath("第 " + i + " 份 (📖).MD")).ToArray();
        var results = await Task.WhenAll(paths.Select(async path =>
        {
            using var caller = new OpenDelivery();
            return await caller.Start([path, "relative.md", path], Receive);
        }));
        Assert.All(results, status => Assert.Equal(DeliveryStatus.Delivered, status));
        lock (got)
        {
            Assert.Equal(paths.Order(), got.Select(item => item.Paths[0]).Order());
            Assert.All(got, item =>
            {
                Assert.Equal(1, item.Rejected);
                Assert.Equal(2, item.Paths.Length);
                Assert.Equal(item.Paths[0], item.Paths[1]);
            });
        }
    }

    [Fact]
    public async Task ABlockedPdfPageCannotPreventAnotherWindowFromAcceptingDelivery()
    {
        using var owner = new OpenDelivery();
        var received = new TaskCompletionSource<LaunchBatch>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task Receive(LaunchBatch batch, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            received.SetResult(batch);
            return Task.CompletedTask;
        }

        Assert.Equal(DeliveryStatus.Listening, await owner.Start([], Receive));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var gate = new ManualResetEventSlim();
        var page = PdfWorker.Run(PdfPriority.Visible, default, () =>
        {
            entered.SetResult();
            return gate.Wait(TimeSpan.FromSeconds(8));
        });
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            using var sender = new OpenDelivery();
            var path = Path.GetFullPath("独立.md");
            Assert.Equal(DeliveryStatus.Delivered, await sender.Start([path], Receive));
            Assert.Equal(path, Assert.Single((await received.Task.WaitAsync(TimeSpan.FromSeconds(2))).Paths));
            Assert.False(page.IsCompleted);
        }
        finally
        {
            gate.Set();
            Assert.True(await page);
        }
    }

    [Fact]
    public async Task DeliveriesAreAcknowledgedByTheOwnerAndDoNotOutliveIt()
    {
        var path = Path.GetFullPath("北岸 (1).MD");
        var calls = new List<string[]>();
        Task Receive(LaunchBatch batch, CancellationToken token)
        {
            lock (calls) calls.Add(batch.Paths);
            return Task.CompletedTask;
        }
        using (var first = new OpenDelivery())
        {
            Assert.Equal(DeliveryStatus.Listening, await first.Start([], Receive));
            using var second = new OpenDelivery();
            using var third = new OpenDelivery();
            Assert.Equal(DeliveryStatus.Delivered, await second.Start([path], Receive));
            Assert.Equal(DeliveryStatus.Delivered, await third.Start([], Receive));
            lock (calls)
            {
                Assert.Equal(2, calls.Count);
                Assert.Equal(path, Assert.Single(calls[0]));
                Assert.Empty(calls[1]);
            }
        }
        using var next = new OpenDelivery();
        Assert.Equal(DeliveryStatus.Listening, await next.Start([], Receive));
    }
}

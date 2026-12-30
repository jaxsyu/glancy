using System.IO;
using Xunit;
using Glancy.Files;

namespace Glancy.Tests;

public class OpenDeliveryTests
{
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

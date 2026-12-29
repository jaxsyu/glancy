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

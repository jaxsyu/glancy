using System.IO;
using Xunit;

namespace Glancy.Tests;

public class OpenDeliveryTests
{
    [Fact]
    public async Task DeliveriesAreAcknowledgedByTheOwnerAndDoNotOutliveIt()
    {
        var path = Path.GetFullPath("北岸 (1).MD");
        var calls = new List<string[]>();
        Task Receive(string[] paths)
        {
            lock (calls) calls.Add(paths);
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

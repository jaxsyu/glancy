using Glancy.Rendering;
using Xunit;

namespace Glancy.Tests;

public sealed class RenderQueueTests
{
    [Fact]
    public async Task CancellationFreesFullQueueBeforeTheConsumerCanRun()
    {
        using var queue = new RenderQueue();
        using var stop = new CancellationTokenSource();
        var pending = Enumerable.Range(0, 24)
            .Select(i => queue.Enqueue("c", i.ToString(), i % 2 == 0 ? stop.Token : CancellationToken.None)).ToArray();
        Assert.All(pending, item => Assert.False(item.IsCompleted));
        Assert.Empty(await queue.Enqueue("c", "overflow", CancellationToken.None));
        stop.Cancel();
        for (int i = 0; i < pending.Length; ++i)
            Assert.Equal(i % 2 == 0, pending[i].IsCanceled);
        var arrived = Enumerable.Range(0, 12)
            .Select(i => queue.Enqueue("js", "new", CancellationToken.None)).ToArray();
        Assert.All(arrived, item => Assert.False(item.IsCompleted));
        var first = queue.Take();
        Assert.NotNull(first);
        Assert.Equal("1", first.Text);
        first.Reply.SetResult([1]);
        Assert.Equal(new byte[] { 1 }, await pending[1]);
        queue.Stop();
        Assert.All(arrived, item => Assert.True(item.IsCanceled));
    }
}

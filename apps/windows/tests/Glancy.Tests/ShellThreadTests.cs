using Xunit;

namespace Glancy.Tests;

public class ShellThreadTests
{
    [Fact]
    public async Task CancelDetachesWaiterButSerializesUntilStaActuallyExits()
    {
        using var cancellation = new CancellationTokenSource();
        using var release = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var timeout = TimeSpan.FromSeconds(8);
        var first = ShellThread.Run<bool>(() =>
        {
            started.TrySetResult();
            release.Wait(TimeSpan.FromSeconds(24));
            throw new InvalidOperationException("Late failure");
        }, cancellation.Token);
        Task<ApartmentState> second;
        try
        {
            await started.Task.WaitAsync(timeout);
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(timeout));
            second = ShellThread.Run(() => Thread.CurrentThread.GetApartmentState(), CancellationToken.None);
            Assert.False(second.IsCompleted);
        }
        finally { release.Set(); }
        Assert.Equal(ApartmentState.STA, await second.WaitAsync(timeout));
    }
}

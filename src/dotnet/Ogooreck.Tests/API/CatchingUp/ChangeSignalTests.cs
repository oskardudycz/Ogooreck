using Ogooreck.API;
using Xunit;

namespace Ogooreck.Tests.API.CatchingUp;

public class ChangeSignalTests
{
    [Fact]
    public async Task NotifyingAChangeSignal_WakesCurrentWaitersAndArmsTheNextWait()
    {
        var signal = new ChangeSignal();
        var waiting = signal.Next;

        signal.Notify();

        await waiting;
        Assert.False(signal.Next.IsCompleted);
    }

    [Fact]
    public async Task FailingAChangeSignal_FailsCurrentWaitersAndArmsTheNextWait()
    {
        var signal = new ChangeSignal();
        var waiting = signal.Next;
        var error = new InvalidOperationException("tracker stopped");

        signal.Fail(error);

        Assert.Same(error, await Assert.ThrowsAsync<InvalidOperationException>(() => waiting));
        Assert.False(signal.Next.IsCompleted);
    }
}

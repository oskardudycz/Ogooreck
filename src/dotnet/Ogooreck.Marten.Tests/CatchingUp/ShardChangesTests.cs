using JasperFx.Events.Projections;
using Xunit;

namespace Ogooreck.Marten.Tests.CatchingUp;

public class ShardChangesTests
{
    private readonly ShardChanges changes = new();

    [Fact]
    public async Task AShardThatMoves_WakesTheWaitingCatchUp_AndTheNextWaitStartsAgain()
    {
        var waiting = changes.Next();

        changes.OnNext(new ShardState("Orders:All", 3));

        await waiting;
        Assert.False(changes.Next().IsCompleted);
    }

    [Fact]
    public async Task TheTrackerFailing_FailsTheWaitingCatchUpWithMartensError()
    {
        var waiting = changes.Next();
        var error = new InvalidOperationException("database is gone");

        changes.OnError(error);

        Assert.Same(error, await Assert.ThrowsAsync<InvalidOperationException>(() => waiting));
    }

    [Fact]
    public async Task TheTrackerStopping_FailsTheWaitingCatchUp_SayingMartenStoppedTracking()
    {
        var waiting = changes.Next();

        changes.OnCompleted();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => waiting);
        Assert.Equal("Marten stopped tracking the progress of the async projections.", error.Message);
    }
}

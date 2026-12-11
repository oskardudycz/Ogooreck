using Microsoft.Extensions.Time.Testing;
using Ogooreck.API;
using Ogooreck.Assertions;
using Xunit;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Tests.API.Messages;

public class UnorderedMessagesTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record First(Guid Id);
    private sealed record Second(Guid Id);

    [Fact]
    public async Task ExpectingPublishedInAnyOrderWithCatchUp_MatchesMessagesRegardlessOfOrder()
    {
        var recorded = new Recorded<Observed>();
        var id = Guid.NewGuid();
        await using var spec = For(() => Task.FromResult(new Uri("http://localhost")))
            .Recording(recorded, item => item, _ => Task.CompletedTask);

        await spec.Given()
            .When(Action(ctx =>
            {
                recorded.Add(new Observed(new Second(id), ctx.Traceparent));
                recorded.Add(new Observed(new First(id), ctx.Traceparent));
                return Task.CompletedTask;
            }))
            .Then([ExpectPublishedInAnyOrder(new First(id), new Second(id))], Ct);
    }

    [Fact]
    public async Task ExpectingPublishedInAnyOrderWithCatchUp_FailsWhenOneExpectedMessageIsMissing()
    {
        var recorded = new Recorded<Observed>();
        var id = Guid.NewGuid();
        await using var spec = For(() => Task.FromResult(new Uri("http://localhost")))
            .Recording(recorded, item => item, _ => Task.CompletedTask);

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            spec.Given()
                .When(Action(ctx =>
                {
                    recorded.Add(new Observed(new First(id), ctx.Traceparent));
                    recorded.Add(new Observed(new First(id), ctx.Traceparent));
                    return Task.CompletedTask;
                }))
                .Then([ExpectPublishedInAnyOrderIn(recorded, new First(id), new Second(id))], Ct));

        Assert.Contains("ExpectPublishedInAnyOrderIn(Recorded<Observed>, ...): message 2 (Second) was not published.", error.Message);
    }

    [Fact]
    public async Task ExpectingPublishedInAnyOrderWithoutCatchUp_PassesOnceAllMessagesArriveInAnyOrder()
    {
        var recorded = new Recorded<Observed>();
        var id = Guid.NewGuid();
        await using var spec = For(() => Task.FromResult(new Uri("http://localhost")))
            .Recording(recorded, item => item);

        await spec.Given()
            .When(Action(ctx =>
            {
                recorded.Add(new Observed(new Second(id), ctx.Traceparent));
                recorded.Add(new Observed(new First(id), ctx.Traceparent));
                return Task.CompletedTask;
            }))
            .Then([ExpectPublishedInAnyOrder(new First(id), new Second(id))], Ct);
    }

    [Fact]
    public async Task ExpectingPublishedInAnyOrderWithoutCatchUp_FailsAtDeadlineWhenOneNeverArrives()
    {
        var recorded = new Recorded<Observed>();
        var clock = new FakeTimeProvider();
        var id = Guid.NewGuid();
        await using var spec = For(() => Task.FromResult(new Uri("http://localhost")))
            .Clock(clock)
            .Deadline(TimeSpan.FromSeconds(1))
            .Recording(recorded, item => item);

        var running = Assert.ThrowsAsync<AssertionException>(() =>
            spec.Given()
                .When(Action(ctx =>
                {
                    recorded.Add(new Observed(new First(id), ctx.Traceparent));
                    return Task.CompletedTask;
                }))
                .Then([ExpectPublishedInAnyOrder(new First(id), new Second(id))], Ct));
        while (!running.IsCompleted)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(5, Ct);
        }

        var error = await running;
        Assert.Contains("expected message 2 (Second) did not arrive", error.Message);
    }
}

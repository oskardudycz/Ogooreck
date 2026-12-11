using Ogooreck.API;
using Ogooreck.Assertions;
using Ogooreck.Testing;
using Xunit;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Tests.API.CatchingUp;

public class QuietCatchUpTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task StayingQuietForTheConfiguredWindow_CompletesTheCatchUp()
    {
        var recorded = new Recorded<string>();
        var clock = new TestClock();
        await using var spec = For(() => Task.FromResult(new Uri("http://localhost")))
            .Clock(clock)
            .Recording(recorded, item => new Observed(item, null),
                new QuietCatchUp<string>(recorded, () => clock, TimeSpan.FromMilliseconds(50)));

        var running = spec.Given().When(Action(_ => Task.CompletedTask)).Then([ExpectNothingPublished()], Ct);
        await AdvanceUntil(clock, TimeSpan.FromMilliseconds(50), () => running.IsCompleted, running);
        await running;
    }

    [Fact]
    public async Task ReceivingItemsWhileWaiting_RestartsTheQuietWindowUntilIdle()
    {
        var recorded = new Recorded<string>();
        var clock = new TestClock();
        var brokerChecks = 0;
        var quiet = false;
        await using var spec = For(() => Task.FromResult(new Uri("http://localhost")))
            .Clock(clock)
            .Recording(recorded, item => new Observed(item, null),
                new QuietCatchUp<string>(recorded, () => clock, TimeSpan.FromMilliseconds(10), context =>
                {
                    brokerChecks++;
                    if (!quiet)
                    {
                        context.NotCaughtUp("broker", "lagging");
                        return Task.FromResult(false);
                    }
                    context.CaughtUp("broker");
                    return Task.FromResult(true);
                }));

        var running = spec.Given().When(Action(_ => Task.CompletedTask)).Then([], Ct);
        await AdvanceUntil(clock, TimeSpan.FromMilliseconds(10), () => brokerChecks >= 2, running);
        quiet = true;
        await AdvanceUntil(clock, TimeSpan.FromMilliseconds(10), () => brokerChecks >= 3, running);
        recorded.Add("arrived mid-window");
        await AdvanceUntil(clock, TimeSpan.FromMilliseconds(10), () => running.IsCompleted, running);
        await running;
    }

    [Fact]
    public async Task BrokerBecomingBusyAgainAtEndOfQuietWindow_KeepsWaitingUntilQuiet()
    {
        var recorded = new Recorded<string>();
        var clock = new TestClock();
        var checks = 0;
        await using var spec = For(() => Task.FromResult(new Uri("http://localhost")))
            .Clock(clock)
            .Recording(recorded, item => new Observed(item, null),
                new QuietCatchUp<string>(recorded, () => clock, TimeSpan.FromMilliseconds(50), _ =>
                    Task.FromResult(++checks != 2)));

        var running = spec.Given().When(Action(_ => Task.CompletedTask)).Then([], Ct);
        await AdvanceUntil(clock, TimeSpan.FromMilliseconds(50), () => running.IsCompleted, running);
        await running;
        Assert.Equal(4, checks);
    }

    [Fact]
    public async Task NeverBecomingQuietBeforeTheDeadline_FailsWithTheBrokerProgress()
    {
        var recorded = new Recorded<string>();
        var clock = new TestClock();
        await using var spec = For(() => Task.FromResult(new Uri("http://localhost")))
            .Clock(clock)
            .Deadline(TimeSpan.FromMilliseconds(50))
            .Recording(recorded, item => new Observed(item, null),
                new QuietCatchUp<string>(recorded, () => clock, TimeSpan.FromMilliseconds(50), context =>
                {
                    context.NotCaughtUp("orders-group", "2 messages behind");
                    return Task.FromResult(false);
                }));

        var running = Assert.ThrowsAsync<AssertionException>(() =>
            spec.Given().When(Action(_ => Task.CompletedTask)).Then([], Ct));
        await AdvanceUntil(clock, TimeSpan.FromMilliseconds(50), () => running.IsCompleted, running);
        var error = await running;

        Assert.Contains("orders-group: 2 messages behind.", error.Message);
    }

    private static async Task AdvanceUntil(TestClock clock, TimeSpan step, Func<bool> condition, Task running)
    {
        while (!condition())
        {
            var nextTimer = clock.NextTimer;
            if (clock.CreatedTimers > 0)
                clock.Advance(step);
            if (!condition())
                await Task.WhenAny(running, nextTimer).WaitAsync(TimeSpan.FromSeconds(5), Ct);
        }
    }
}

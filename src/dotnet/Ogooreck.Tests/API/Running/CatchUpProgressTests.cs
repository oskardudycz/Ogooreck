using Microsoft.Extensions.Time.Testing;
using Ogooreck.API;
using Ogooreck.Assertions;
using Xunit;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Tests.API.Running;

public class CatchUpProgressTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public record OrderPlaced(Guid CartId);

    private static readonly TimeSpan OneSecond = TimeSpan.FromSeconds(1);

    private readonly FakeTimeProvider clock = new();

    private ApiSpecification Api() =>
        For(() => Task.FromResult(new Uri("http://localhost"))).Clock(clock).Deadline(OneSecond);

    private static TestStep Acting() => Action(_ => Task.CompletedTask);

    private sealed class CatchUpOf(Func<CatchUpContext, Task> catchUp): ICatchUp
    {
        public Task CatchUp(CatchUpContext context) => catchUp(context);
    }

    private sealed class TrackerOf(Func<Func<CancellationToken, Task>, CatchUpContext, Task> track): IStepTracker
    {
        public Task Track(Func<CancellationToken, Task> step, CatchUpContext context) => track(step, context);
    }

    private sealed class RecordingPlugin(Recorded<Observed> recorded, ICatchUp catchUp): ISpecificationPlugin
    {
        public void Register(SpecificationPluginRegistration registration) =>
            registration.Recording(recorded, observed => observed, catchUp);
    }

    private sealed class AppendingPlugin(Recorded<Observed> recorded, ICatchUp catchUp): ISpecificationPlugin
    {
        public void Register(SpecificationPluginRegistration registration) =>
            registration.Appending(recorded, observed => observed, catchUp);
    }

    private sealed class TrackingPlugin(Recorded<Observed> recorded, IStepTracker tracker): ISpecificationPlugin
    {
        public void Register(SpecificationPluginRegistration registration) =>
            registration.Recording(recorded, observed => observed, tracker);
    }

    private void PassTheDeadline() => clock.Advance(OneSecond);

    private static Task Forever(CatchUpContext context) => Task.Delay(Timeout.Infinite, context.Token);

    private Task<AssertionException> Fails(ApiSpecification api, TestStep? when = null) =>
        Assert.ThrowsAsync<AssertionException>(() => api.Given().When(when ?? Acting()).Then([], Ct));

    [Fact]
    public async Task CatchUpThatNeverCatchesUp_FailsAtTheDeadlineWithItsLastProgress()
    {
        await using var api = Api().CatchUp(new CatchUpOf(async context =>
        {
            context.NotCaughtUp("OrderStatus projection", "processed up to event 117 of 120");
            context.NotCaughtUp("OrderStatus projection", "processed up to event 118 of 120");
            PassTheDeadline();
            await Forever(context);
        }));

        var error = await Fails(api);

        Assert.Equal(
            "When action: the app didn't catch up within 00:00:01. OrderStatus projection: processed up to event 118 of 120.",
            error.Message);
    }

    [Fact]
    public async Task CatchUpPastTheDeadline_FailsOnceItHasStopped()
    {
        var stopped = false;
        await using var api = Api().CatchUp(new CatchUpOf(async context =>
        {
            context.NotCaughtUp("OrderStatus projection", "processed up to event 118 of 120");
            PassTheDeadline();
            try
            {
                await Task.Delay(Timeout.Infinite, context.Token);
            }
            finally
            {
                await Task.Delay(TimeSpan.FromMilliseconds(50), CancellationToken.None);
                stopped = true;
            }
        }));

        var error = await Fails(api);

        Assert.True(stopped);
        Assert.Equal(
            "When action: the app didn't catch up within 00:00:01. OrderStatus projection: processed up to event 118 of 120.",
            error.Message);
    }

    [Fact]
    public async Task TrackerPastTheDeadline_FailsOnceItHasStopped()
    {
        var stopped = false;
        await using var api = Api().CatchUp(new TrackerOf(async (step, context) =>
        {
            await step(context.Token);
            context.NotCaughtUp("Wolverine handler of OrderPlaced", "1 message still running");
            PassTheDeadline();
            try
            {
                await Task.Delay(Timeout.Infinite, context.Token);
            }
            finally
            {
                await Task.Delay(TimeSpan.FromMilliseconds(50), CancellationToken.None);
                stopped = true;
            }
        }));

        var error = await Fails(api);

        Assert.True(stopped);
        Assert.Equal(
            "When action: the app didn't catch up within 00:00:01. Wolverine handler of OrderPlaced: 1 message still running.",
            error.Message);
    }

    [Fact]
    public async Task CatchUpWithOneConsumerStillBehind_FailsNamingOnlyThatConsumer()
    {
        await using var api = Api().CatchUp(new CatchUpOf(async context =>
        {
            context.NotCaughtUp("A", "behind");
            context.NotCaughtUp("B", "processed up to event 3 of 4");
            context.CaughtUp("A");
            PassTheDeadline();
            await Forever(context);
        }));

        var error = await Fails(api);

        Assert.Equal("When action: the app didn't catch up within 00:00:01. B: processed up to event 3 of 4.", error.Message);
    }

    [Fact]
    public async Task CatchUpThatStopsWhenItsTokenIsCancelled_FailsWithItsLastProgress()
    {
        await using var api = Api().CatchUp(new CatchUpOf(async context =>
        {
            context.NotCaughtUp("OrderStatus projection", "processed up to event 118 of 120");
            PassTheDeadline();
            await Task.Delay(Timeout.Infinite, context.Token);
        }));

        var error = await Fails(api);

        Assert.Equal(
            "When action: the app didn't catch up within 00:00:01. OrderStatus projection: processed up to event 118 of 120.",
            error.Message);
        Assert.DoesNotContain("canceled", error.Message);
    }

    [Fact]
    public async Task CatchUpThatReportsNothing_FailsAtTheDeadlineSayingTheAppDidNotCatchUp()
    {
        await using var api = Api().CatchUp(new CatchUpOf(async context =>
        {
            PassTheDeadline();
            await Forever(context);
        }));

        var error = await Fails(api);

        Assert.Equal("When action: the app didn't catch up within 00:00:01.", error.Message);
    }

    [Fact]
    public async Task CatchUpClassThatThrows_FailsNamingIt()
    {
        await using var api = Api().CatchUp(new CatchUpOf(_ => throw new InvalidOperationException("broker is gone")));

        var error = await Fails(api);

        Assert.Equal("When action: catch-up function 1 of 1 failed: broker is gone", error.Message);
    }

    [Fact]
    public async Task CatchUpClassThatThrowsAfterTheDeadline_AddsWhatItReported()
    {
        await using var api = Api().CatchUp(new CatchUpOf(context =>
        {
            context.NotCaughtUp("A", "behind");
            PassTheDeadline();
            throw new InvalidOperationException("broker is gone");
        }));

        var error = await Fails(api);

        Assert.Equal("When action: the app didn't catch up within 00:00:01. A: behind. The catch-up reported: broker is gone", error.Message);
    }

    [Fact]
    public async Task CatchUpClass_RunsAfterTheStepOncePerRound()
    {
        var events = new List<string>();
        await using var api = Api().CatchUp(new CatchUpOf(_ =>
        {
            events.Add("catch-up");
            return Task.CompletedTask;
        }));

        await api.Given()
            .When(Action(_ =>
            {
                events.Add("step");
                return Task.CompletedTask;
            }))
            .Then([], Ct);

        Assert.Equal(["step", "catch-up"], events);
    }

    [Fact]
    public async Task StepTracker_RunsTheStepInsideItsTrack()
    {
        var events = new List<string>();
        await using var api = Api().CatchUp(new TrackerOf(async (step, context) =>
        {
            events.Add("track started");
            await step(context.Token);
            events.Add("track ended");
        }));

        await api.Given()
            .When(Action(_ =>
            {
                events.Add("step");
                return Task.CompletedTask;
            }))
            .Then([], Ct);

        Assert.Equal(["track started", "step", "track ended"], events);
    }

    [Fact]
    public async Task TrackerThatNeverRunsTheStep_FailsSayingItMustCallTheStepOnce()
    {
        await using var api = Api().CatchUp(new TrackerOf((_, _) => Task.CompletedTask));

        var error = await Fails(api);

        Assert.Equal(
            "When action: the catch-up around the step returned without running the step; it must call the step exactly once.",
            error.Message);
    }

    [Fact]
    public async Task TrackerThatRunsTheStepTwice_FailsSayingItMustCallTheStepOnce()
    {
        await using var api = Api().CatchUp(new TrackerOf(async (step, context) =>
        {
            await step(context.Token);
            await Assert.ThrowsAsync<AssertionException>(() => step(context.Token));
        }));

        var error = await Fails(api);

        Assert.Equal(
            "When action: the catch-up around the step called the step 2 times; it must call the step exactly once. The step ran once.",
            error.Message);
    }

    [Fact]
    public async Task TrackerThatNeverEnds_FailsAtTheDeadlineWithItsProgress()
    {
        await using var api = Api().CatchUp(new TrackerOf(async (step, context) =>
        {
            await step(context.Token);
            context.NotCaughtUp("Wolverine handler of OrderPlaced", "1 message still running");
            PassTheDeadline();
            await Forever(context);
        }));

        var error = await Fails(api);

        Assert.Equal(
            "When action: the app didn't catch up within 00:00:01. Wolverine handler of OrderPlaced: 1 message still running.",
            error.Message);
    }

    [Fact]
    public async Task ExpectingNothingPublishedWithAPluginsCatchUpClass_PassesAtOnce()
    {
        var recorded = new Recorded<Observed>();
        await using var api = Api().Use(new RecordingPlugin(recorded, new CatchUpOf(_ => Task.CompletedTask)));

        await api.Given().When(Acting()).Then([ExpectNothingPublishedIn(recorded)], Ct);
    }

    [Fact]
    public async Task ExpectingNothingAppendedWithAPluginsCatchUpClass_PassesAtOnce()
    {
        var recorded = new Recorded<Observed>();
        await using var api = Api().Use(new AppendingPlugin(recorded, new CatchUpOf(_ => Task.CompletedTask)));

        await api.Given().When(Acting()).Then([ExpectNothingAppendedIn(recorded)], Ct);
    }

    [Fact]
    public async Task ExpectingNothingPublishedWithAPluginsStepTracker_PassesAtOnce()
    {
        var recorded = new Recorded<Observed>();
        await using var api = Api().Use(new TrackingPlugin(recorded, new TrackerOf((step, context) => step(context.Token))));

        await api.Given().When(Acting()).Then([ExpectNothingPublishedIn(recorded)], Ct);
    }

    [Fact]
    public async Task ExpectingNothingPublishedWhenAMessageWasWithAPluginsCatchUpClass_FailsAtOnce()
    {
        var recorded = new Recorded<Observed>();
        var cartId = Guid.NewGuid();
        await using var api = Api().Use(new RecordingPlugin(recorded, new CatchUpOf(_ => Task.CompletedTask)));

        await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given()
                .When(Action(context =>
                {
                    recorded.Add(new Observed(new OrderPlaced(cartId), context.Traceparent));
                    return Task.CompletedTask;
                }))
                .Then([ExpectNothingPublishedIn(recorded)], Ct));
    }

    [Fact]
    public async Task CatchUpReportingAConsumerBehindAgainAfterItCaughtUp_ListsItAgain()
    {
        await using var api = Api().CatchUp(new CatchUpOf(async context =>
        {
            context.NotCaughtUp("A", "first");
            context.CaughtUp("A");
            context.NotCaughtUp("A", "second");
            PassTheDeadline();
            await Forever(context);
        }));

        var error = await Fails(api);

        Assert.Equal("When action: the app didn't catch up within 00:00:01. A: second.", error.Message);
    }

    [Fact]
    public async Task TwoCatchUpsThatNeverCatchUp_AreListedInTheOrderTheyFirstReported()
    {
        var secondReported = new TaskCompletionSource();
        await using var api = Api()
            .CatchUp(new CatchUpOf(async context =>
            {
                await secondReported.Task;
                context.NotCaughtUp("first", "reported later");
                PassTheDeadline();
                await Forever(context);
            }))
            .CatchUp(new CatchUpOf(async context =>
            {
                context.NotCaughtUp("second", "reported first");
                secondReported.SetResult();
                await Forever(context);
            }));

        var error = await Fails(api);

        Assert.Equal(
            "When action: the app didn't catch up within 00:00:01. second: reported first. first: reported later.",
            error.Message);
    }

    [Fact]
    public async Task CatchUpThatNeverReturns_LetsAnotherReport()
    {
        await using var api = Api()
            .CatchUp(new CatchUpOf(Forever))
            .CatchUp(new CatchUpOf(async context =>
            {
                context.NotCaughtUp("B", "behind");
                PassTheDeadline();
                await Forever(context);
            }));

        var error = await Fails(api);

        Assert.Equal("When action: the app didn't catch up within 00:00:01. B: behind.", error.Message);
    }

    [Fact]
    public async Task CatchUpReturningWithAConsumerStillBehind_CountsItAsCaughtUp()
    {
        await using var api = Api().CatchUp(new CatchUpOf(context =>
        {
            context.NotCaughtUp("A", "behind");
            return Task.CompletedTask;
        }));

        await api.Given().When(Acting()).Then([], Ct);
    }

    [Fact]
    public async Task CatchingUp_GivesTheTimeLeftUntilTheDeadline()
    {
        var timeLeft = TimeSpan.Zero;
        await using var api = Api().CatchUp(new CatchUpOf(context =>
        {
            clock.Advance(TimeSpan.FromMilliseconds(400));
            timeLeft = context.TimeLeft;
            return Task.CompletedTask;
        }));

        await api.Given().When(Acting()).Then([], Ct);

        Assert.Equal(TimeSpan.FromMilliseconds(600), timeLeft);
    }

    [Fact]
    public async Task CatchingUpBeforeTheStepEnds_GivesTheWholeDeadline()
    {
        var timeLeft = TimeSpan.Zero;
        await using var api = Api().CatchUp(new TrackerOf(async (step, context) =>
        {
            timeLeft = context.TimeLeft;
            await step(context.Token);
        }));

        await api.Given().When(Acting()).Then([], Ct);

        Assert.Equal(OneSecond, timeLeft);
    }

    [Fact]
    public async Task CatchingUpAfterTheDeadline_GivesNoTimeLeft()
    {
        var timeLeft = OneSecond;
        await using var api = Api().CatchUp(new CatchUpOf(async context =>
        {
            context.NotCaughtUp("OrderStatus projection", "processed up to event 117 of 120");
            clock.Advance(TimeSpan.FromSeconds(2));
            timeLeft = context.TimeLeft;
            await Forever(context);
        }));

        await Fails(api);

        Assert.Equal(TimeSpan.Zero, timeLeft);
    }

    [Fact]
    public async Task GivenStepThatNeverCatchesUp_FailsNamingIt()
    {
        await using var api = Api().CatchUp(new CatchUpOf(async context =>
        {
            PassTheDeadline();
            await Forever(context);
        }));

        var error = await Assert.ThrowsAsync<AssertionException>(() => api.Given(Acting()).When(Acting()).Then([], Ct));

        Assert.StartsWith("Given step 1 action: the app didn't catch up within 00:00:01.", error.Message);
    }

    [Fact]
    public async Task CancellingWhileACatchUpClassWaits_EndsWithOperationCanceled()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        await using var api = Api().CatchUp(new CatchUpOf(async context =>
        {
            await cancellation.CancelAsync();
            await Task.Delay(Timeout.Infinite, context.Token);
        }));

        var error = await Assert.ThrowsAsync<OperationCanceledException>(() =>
            api.Given().When(Acting()).Then([], cancellation.Token));

        Assert.StartsWith("Then was cancelled while waiting for catch-up after the When action.", error.Message);
    }
}

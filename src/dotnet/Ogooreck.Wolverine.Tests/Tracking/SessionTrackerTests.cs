using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Ogooreck.Assertions;
using Ogooreck.Testing;
using Ogooreck.Wolverine.Tests.Fixtures;
using Wolverine;
using Xunit;
using static Ogooreck.API.ApiSpecification;
using static Ogooreck.Wolverine.Tests.Fixtures.ShopRequests;

namespace Ogooreck.Wolverine.Tests.Tracking;

public class SessionTrackerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly Guid cartId = Guid.NewGuid();

    private string Json => $"{{\"cartId\":\"{cartId}\"}}";

    private static AppApi App() => AppApi.WithDeadline(TimeSpan.FromSeconds(30));

    [Fact]
    public async Task MessageMovedToTheDeadLetterQueue_LetsTheNextStepRun()
    {
        await using var app = App();
        await using var spec = app.With(setup => setup.Clock(new FakeTimeProvider()));

        await spec.Given(Publish(new RejectedShipment(cartId))).When(GetCart(cartId)).Then([], Ct);
    }

    [Fact]
    public async Task ExpectingTheMessageWolverineDeadLettered_Passes()
    {
        await using var app = App();
        await using var spec = app.With(setup => setup.Clock(new FakeTimeProvider()));

        await spec.Given().When(Publish(new RejectedShipment(cartId))).Then([
            Messaging.Wolverine.ExpectDeadLettered(new RejectedShipment(cartId)),
            Messaging.Wolverine.ExpectConsumerSkip(new RejectedShipment(cartId))
        ], Ct);
    }

    [Fact]
    public async Task MessageRequeuedOnEveryFailure_FailsTheStepOnItsFourthDeliveryWithTheHandlersException()
    {
        await using var app = App();
        await using var spec = app.With(setup => setup.Clock(new FakeTimeProvider()));

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            spec.Given().When(Publish(new RetriedShipment(cartId))).Then([], Ct));

        Assert.Equal(
            $"When publish: Wolverine handler of RetriedShipment failed on RetriedShipment {Json}: The warehouse of cart {cartId} is closed.",
            error.Message);
    }

    [Fact]
    public async Task ExpectingTheHandlerToFailOnTheRequeuedMessage_Passes()
    {
        await using var app = App();
        await using var spec = app.With(setup => setup.Clock(new FakeTimeProvider()));

        await spec.Given().When(Publish(new RetriedShipment(cartId))).Then([
            Messaging.Wolverine.ExpectHandlerFailure(new RetriedShipment(cartId)),
            Messaging.Wolverine.ExpectConsumerFailure(new RetriedShipment(cartId))
        ], Ct);
    }

    [Fact]
    public async Task HandlerFailingPastTheAllowedAttempts_FailsTheStep()
    {
        await using var app = App();
        await using var spec = app.With(setup => setup.Clock(new FakeTimeProvider()).Use(Messaging.Wolverine.ConsumerFailsAfter(attempts: 1)));

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            spec.Given().When(Publish(new RetriedShipment(cartId))).Then([], Ct));

        Assert.StartsWith("When publish: Wolverine handler of RetriedShipment failed on RetriedShipment", error.Message);
    }

    [Fact]
    public async Task AppThatKeepsSendingPastTheDeadline_LetsTheNextTestRun()
    {
        await using var app = AppApi.WithDeadline(TimeSpan.FromSeconds(2));
        await using (var passing = app.With(setup => setup.Clock(new PassingClock())))
            await Assert.ThrowsAsync<AssertionException>(() =>
                passing.Given().When(StartHeartbeat(cartId)).Then([], Ct));
        await using var frozen = app.With(setup => setup.Clock(new FakeTimeProvider()).Deadline(TimeSpan.FromSeconds(30)));

        await frozen.Given().When(GetCart(cartId)).Then([], Ct);
    }

    [Fact]
    public async Task SendingAMessageToAnotherTransport_DoesNotHoldTheStep()
    {
        await using var app = App();
        await using var spec = app.With(setup => setup.Clock(new FakeTimeProvider()));

        await spec.Given().When(Publish(new ExternalNotice(cartId))).Then([], Ct);
    }

    [Fact]
    public async Task WaitingForTheHandlers_TracesTheDeliveriesTheFailedHandlersAndHowTheWaitEnded()
    {
        var stopped = new ConcurrentQueue<Activity>();
        using var listener = Listening(stopped);
        await using var app = App();
        await using var spec = app.With(setup => setup.Clock(new FakeTimeProvider()));

        await spec.Given().When(Publish(new ScheduledReminder(cartId))).Then([], Ct);

        var waiting = WaitOf(stopped, nameof(WaitingForTheHandlers_TracesTheDeliveriesTheFailedHandlersAndHowTheWaitEnded));
        Assert.Equal(1, waiting.GetTagItem("ogooreck.wolverine.deliveries"));
        Assert.Equal(0, waiting.GetTagItem("ogooreck.wolverine.failed_messages"));
        Assert.Equal("Completed", waiting.GetTagItem("ogooreck.wolverine.session_status"));
        Assert.Equal(false, waiting.GetTagItem("ogooreck.wolverine.stopped_waiting"));
    }

    [Fact]
    public async Task WaitingForTheHandlers_TracesEachRecordAsAnEventAtItsTime()
    {
        var stopped = new ConcurrentQueue<Activity>();
        using var listener = Listening(stopped);
        await using var app = App();
        await using var spec = app.With(setup => setup.Clock(new FakeTimeProvider()));

        await spec.Given().When(Publish(new ScheduledReminder(cartId))).Then([], Ct);

        var waiting = WaitOf(stopped, nameof(WaitingForTheHandlers_TracesEachRecordAsAnEventAtItsTime));
        var events = waiting.Events.ToArray();
        Assert.Equal(["Sent", "Received", "ExecutionStarted", "ExecutionFinished", "MessageSucceeded"], events.Select(recorded => recorded.Name));
        Assert.All(events, recorded => Assert.Equal(nameof(ScheduledReminder), recorded.Tags.Single(tag => tag.Key == "ogooreck.wolverine.message_type").Value));
        Assert.Single(events.Select(recorded => recorded.Tags.Single(tag => tag.Key == "ogooreck.wolverine.message_id").Value).Distinct());
        Assert.Equal(events.Select(recorded => recorded.Timestamp).Order(), events.Select(recorded => recorded.Timestamp));
        Assert.InRange(events[0].Timestamp, waiting.StartTimeUtc, events[^1].Timestamp);
        Assert.InRange(events[^1].Timestamp, events[0].Timestamp, waiting.StartTimeUtc + waiting.Duration);
    }

    [Fact]
    public async Task WaitingForALongChainOfMessages_TracesOnlyItsFirstAndLastSixtyRecords()
    {
        var stopped = new ConcurrentQueue<Activity>();
        using var listener = Listening(stopped);
        await using var app = App();
        await using var spec = app.With(setup => setup.Clock(new FakeTimeProvider()));

        await spec.Given().When(Publish(new PackingStep(cartId, StepsLeft: 49))).Then([], Ct);

        var events = WaitOf(stopped, nameof(WaitingForALongChainOfMessages_TracesOnlyItsFirstAndLastSixtyRecords)).Events.ToArray();
        Assert.Equal(121, events.Length);
        Assert.Equal("entries dropped", events[60].Name);
        Assert.Equal(130, events[60].Tags.Single(tag => tag.Key == "ogooreck.wolverine.dropped_entries").Value);
        Assert.Equal("Sent", events[0].Name);
        Assert.Equal("MessageSucceeded", events[^1].Name);
    }

    [Fact]
    public async Task StepSlowerThanTheDeadline_StillCompletes()
    {
        await using var app = App();
        await using var spec = app.With(setup => setup.Clock(new FakeTimeProvider()).Deadline(TimeSpan.FromMilliseconds(50)));

        await spec.Given().When(Action(ctx => Task.Delay(TimeSpan.FromMilliseconds(100), ctx.CancellationToken))).Then([], Ct);
    }

    [Fact]
    public async Task SessionTimingOutBeforeTheDeadline_FailsAtTheDeadlineNamingTheHandler()
    {
        var clock = new FakeTimeProvider();
        var sessionEnded = new TaskCompletionSource();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Ogooreck.Wolverine",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = span =>
            {
                if (span.DisplayName == "Wolverine wait for the handlers")
                    sessionEnded.TrySetResult();
            }
        };
        ActivitySource.AddActivityListener(listener);
        await using var app = App();
        await using var spec = app.With(setup => setup.Clock(clock).Deadline(TimeSpan.FromMilliseconds(100)));
        using var stuck = new StuckShipments(cartId);

        var then = spec.Given().When(Publish(new StuckShipment(cartId))).Then([], Ct);
        await sessionEnded.Task.WaitAsync(Ct);
        clock.Advance(TimeSpan.FromMilliseconds(100));
        var error = await Assert.ThrowsAsync<AssertionException>(() => then);

        Assert.Equal(
            "When publish: the app didn't catch up within 00:00:00.1000000. Wolverine handler of StuckShipment: not caught up. Open messages: 1.",
            error.Message);
    }

    [Fact]
    public async Task HandlerStillRunningAtTheDeadline_LetsTheNextTestRun()
    {
        await using var app = AppApi.WithDeadline(TimeSpan.FromMilliseconds(200));
        using var stuck = new StuckShipments(cartId);
        await Assert.ThrowsAsync<AssertionException>(() =>
            app.Given().When(Publish(new StuckShipment(cartId))).Then([], Ct));
        await using var frozen = app.With(setup => setup.Clock(new FakeTimeProvider()).Deadline(TimeSpan.FromSeconds(30)));

        await frozen.Given().When(GetCart(cartId)).Then([], Ct);
    }

    [Fact]
    public async Task SchedulingAMessage_DoesNotHoldTheStep()
    {
        await using var app = App();
        await using var spec = app.With(setup => setup.Clock(new FakeTimeProvider()));

        await spec.Given()
            .When(Action(async _ =>
            {
                await using var scope = app.Services.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IMessageBus>()
                    .ScheduleAsync(new ScheduledReminder(cartId), TimeSpan.FromHours(1));
            }))
            .Then([], Ct);
    }

    private static ActivityListener Listening(ConcurrentQueue<Activity> stopped)
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name is "Ogooreck" or "Ogooreck.Wolverine",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = stopped.Enqueue
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }

    private static Activity WaitOf(IReadOnlyCollection<Activity> stopped, string test)
    {
        var runs = stopped.Where(span => $"{span.GetTagItem("test.case.name")}" == $"{typeof(SessionTrackerTests).FullName}.{test}")
            .Select(span => span.TraceId).ToHashSet();
        var steps = stopped.Where(span => runs.Contains(span.TraceId)).Select(span => $"{span.GetTagItem("ogooreck.step.trace_id")}").ToHashSet();
        return Assert.Single(stopped, span => steps.Contains(span.TraceId.ToHexString()) && span.DisplayName == "Wolverine wait for the handlers");
    }
}

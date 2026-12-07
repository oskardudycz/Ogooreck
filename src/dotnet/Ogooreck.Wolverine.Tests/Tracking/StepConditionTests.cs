using System.Diagnostics;
using Microsoft.Extensions.Time.Testing;
using Ogooreck.API;
using Ogooreck.Assertions;
using Ogooreck.Wolverine.Tests.Fixtures;
using Wolverine;
using Wolverine.Tracking;
using Xunit;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Wolverine.Tests.Tracking;

public class StepConditionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly Guid cartId = Guid.NewGuid();
    private readonly Envelope envelope;

    public StepConditionTests() =>
        envelope = new Envelope(new RetriedShipment(cartId)) { Destination = new Uri("local://retriedshipment") };

    private sealed class Session(Func<Func<CancellationToken, Task>, CatchUpContext, Task> track): IStepTracker
    {
        public Task Track(Func<CancellationToken, Task> step, CatchUpContext context) => track(step, context);
    }

    private static ApiSpecification Replaying(Func<CatchUpContext, Task> session) =>
        For(() => Task.FromResult(new Uri("http://localhost")))
            .Clock(new FakeTimeProvider())
            .Deadline(TimeSpan.FromSeconds(30))
            .CatchUp(new Session(async (step, context) =>
            {
                await step(context.Token);
                await session(context);
            }));

    private EnvelopeRecord Recorded(MessageEventType type) => new(type, envelope, 0, null);

    private void RequeuedAfterTheHandlerFailed(StepCondition condition)
    {
        using var delivery = new Activity("Ogooreck.Wolverine.Tests.Fixtures.RetriedShipment").Start();
        delivery.SetStatus(ActivityStatusCode.Error, nameof(WarehouseClosed));
        delivery.AddException(new WarehouseClosed($"The warehouse of cart {cartId} is closed."));
        condition.Record(Recorded(MessageEventType.Requeued));
    }

    [Fact]
    public async Task HandlerFailureKnownFromTheRequeue_FailsTheStepAfterTheAllowedAttempts()
    {
        await using var spec = Replaying(context =>
        {
            var condition = new StepCondition(context, attempts: 1, delivered => new Observed(delivered.Message!, null));
            condition.Record(Recorded(MessageEventType.Received));
            condition.Record(Recorded(MessageEventType.ExecutionStarted));
            RequeuedAfterTheHandlerFailed(condition);
            condition.Record(Recorded(MessageEventType.ExecutionStarted));
            return Task.CompletedTask;
        });

        var error = await Assert.ThrowsAsync<AssertionException>(() => spec.Given().When(Action(_ => Task.CompletedTask)).Then([], Ct));

        Assert.Equal(
            $"When action: Wolverine handler of RetriedShipment failed on RetriedShipment {{\"cartId\":\"{cartId}\"}}: The warehouse of cart {cartId} is closed.",
            error.Message);
    }

    [Fact]
    public async Task RequeuingAMessageAfterItsFailureWasReported_LeavesTheConditionCompleted()
    {
        var completed = false;
        await using var spec = Replaying(context =>
        {
            var condition = new StepCondition(context, attempts: 1, delivered => new Observed(delivered.Message!, null));
            condition.Record(Recorded(MessageEventType.Received));
            condition.Record(Recorded(MessageEventType.ExecutionStarted));
            RequeuedAfterTheHandlerFailed(condition);
            condition.Record(Recorded(MessageEventType.ExecutionStarted));
            condition.Record(Recorded(MessageEventType.ExecutionFinished));
            RequeuedAfterTheHandlerFailed(condition);
            completed = condition.IsCompleted();
            return Task.CompletedTask;
        });

        await Assert.ThrowsAsync<AssertionException>(() => spec.Given().When(Action(_ => Task.CompletedTask)).Then([], Ct));

        Assert.True(completed);
    }

    [Fact]
    public async Task HandlerFailureReportedWhileTheSessionChecksForCompletion_StillFailsTheStep()
    {
        var sessionEnded = new TaskCompletionSource();
        var stepDecided = new TaskCompletionSource();
        StepCondition? condition = null;
        await using var spec = Replaying(async context =>
        {
            condition = new StepCondition(context, attempts: 1, delivered =>
            {
                if (condition!.IsCompleted())
                {
                    sessionEnded.SetResult();
                    stepDecided.Task.Wait(Ct);
                }

                return new Observed(delivered.Message!, null);
            });
            condition.Record(Recorded(MessageEventType.Received));
            condition.Record(Recorded(MessageEventType.ExecutionStarted));
            RequeuedAfterTheHandlerFailed(condition);
            var anotherThread = Task.Run(() => condition.Record(Recorded(MessageEventType.ExecutionStarted)), Ct);
            await Task.WhenAny(sessionEnded.Task, anotherThread);
        });

        try
        {
            var error = await Assert.ThrowsAsync<AssertionException>(() => spec.Given().When(Action(_ => Task.CompletedTask)).Then([], Ct));

            Assert.StartsWith("When action: Wolverine handler of RetriedShipment failed on RetriedShipment", error.Message);
        }
        finally
        {
            stepDecided.SetResult();
        }
    }
}

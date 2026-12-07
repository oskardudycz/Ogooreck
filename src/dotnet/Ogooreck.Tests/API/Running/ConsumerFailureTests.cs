using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Time.Testing;
using Ogooreck.API;
using Ogooreck.Assertions;
using Xunit;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Tests.API.Running;

public class ConsumerFailureTests: IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public record OrderPlaced(Guid CartId);

    public record ShipOrder(Guid CartId);

    private const string Shipping = "RabbitMQ queue shipping";
    private const string Billing = "RabbitMQ queue billing";

    private readonly Guid cartId = Guid.NewGuid();
    private readonly Recorded<Observed> recorded = new();
    private readonly ConcurrentQueue<Activity> stopped = new();
    private readonly ActivityListener listener;

    public ConsumerFailureTests()
    {
        listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Ogooreck",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = stopped.Enqueue
        };
        ActivitySource.AddActivityListener(listener);
    }

    public void Dispose() => listener.Dispose();

    private sealed class CatchUpOf(Func<CatchUpContext, Task> catchUp): ICatchUp
    {
        public Task CatchUp(CatchUpContext context) => catchUp(context);
    }

    private sealed class TrackerOf(Func<Func<CancellationToken, Task>, CatchUpContext, Task> track): IStepTracker
    {
        public Task Track(Func<CancellationToken, Task> step, CatchUpContext context) => track(step, context);
    }

    private ApiSpecification Api(params ICatchUp[] catchUps)
    {
        var api = For(() => Task.FromResult(new Uri("http://localhost")))
            .Clock(new FakeTimeProvider())
            .Deadline(TimeSpan.FromSeconds(30));
        foreach (var catchUp in catchUps)
            api.Recording(recorded, observed => observed, catchUp);
        return api;
    }

    private static ICatchUp Failing(string consumer, object message, Exception error) =>
        new CatchUpOf(context =>
        {
            context.Failed(consumer, new Observed(message, null), error);
            return Task.CompletedTask;
        });

    private static ICatchUp FailingWithoutAMessage(string consumer, Exception error) =>
        new CatchUpOf(context =>
        {
            context.Failed(consumer, error);
            return Task.CompletedTask;
        });

    private static ICatchUp Skipping(string consumer, object message, Exception? error) =>
        new CatchUpOf(context =>
        {
            context.Skipped(consumer, new Observed(message, null), error);
            return Task.CompletedTask;
        });

    private static ICatchUp OnlyAfter(int step, ICatchUp catchUp)
    {
        var steps = 0;
        return new CatchUpOf(context => Interlocked.Increment(ref steps) == step ? catchUp.CatchUp(context) : Task.CompletedTask);
    }

    private static TestStep Acting() => Action(_ => Task.CompletedTask);

    private string Json(Guid id) => $"{{\"cartId\":\"{id}\"}}";

    [Fact]
    public async Task ConsumerFailure_FailsTheStepAtOnceNamingTheConsumerMessageAndError()
    {
        var error = new InvalidOperationException("the warehouse is closed");
        await using var api = Api(Failing(Shipping, new ShipOrder(cartId), error));

        var failure = await Assert.ThrowsAsync<AssertionException>(() => api.Given().When(Acting()).Then([], Ct));

        Assert.Equal($"When action: RabbitMQ queue shipping failed on ShipOrder {Json(cartId)}: the warehouse is closed", failure.Message);
        Assert.Same(error, failure.InnerException);
    }

    [Fact]
    public async Task ConsumerFailureWithoutAMessage_FailsTheStepAtOnceNamingTheConsumerAndError()
    {
        var error = new InvalidOperationException("the broker is unreachable");
        await using var api = Api(FailingWithoutAMessage(Shipping, error));

        var failure = await Assert.ThrowsAsync<AssertionException>(() => api.Given().When(Acting()).Then([], Ct));

        Assert.Equal("When action: RabbitMQ queue shipping failed: the broker is unreachable", failure.Message);
        Assert.Same(error, failure.InnerException);
    }

    [Fact]
    public async Task ExpectingAConsumerFailure_PassesForAFailureWithoutAMessage()
    {
        await using var api = Api(FailingWithoutAMessage(Shipping, new InvalidOperationException("the broker is unreachable")));

        await api.Given().When(Acting()).Then([ExpectConsumerFailure()], Ct);
    }

    [Fact]
    public async Task ExpectingAConsumerFailureWithoutAMessageWhenNoneFailed_FailsSayingSo()
    {
        await using var api = Api(new CatchUpOf(_ => Task.CompletedTask));

        var failure = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given().When(Acting()).Then([ExpectConsumerFailure()], Ct));

        Assert.Equal("When action: ExpectConsumerFailure(): expected a consumer to fail, but no consumer failed.", failure.Message);
    }

    [Fact]
    public async Task ExpectingAConsumerFailureOnAMessage_FailsTheStepOnAFailureWithoutOne()
    {
        await using var api = Api(FailingWithoutAMessage(Shipping, new InvalidOperationException("the broker is unreachable")));

        var failure = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given().When(Acting()).Then([ExpectConsumerFailure(new OrderPlaced(cartId))], Ct));

        Assert.Equal("When action: RabbitMQ queue shipping failed: the broker is unreachable", failure.Message);
    }

    [Fact]
    public async Task ConsumerFailureAfterAGivenStep_FailsThatStepEvenWhenExpected()
    {
        await using var api = Api(OnlyAfter(1, Failing(Shipping, new ShipOrder(cartId), new InvalidOperationException("closed"))));

        var failure = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(Acting()).When(Acting()).Then([ExpectConsumerFailure(new ShipOrder(cartId))], Ct));

        Assert.StartsWith("Given step 1 action: RabbitMQ queue shipping failed on ShipOrder", failure.Message);
    }

    [Fact]
    public async Task ExpectingTheReportedConsumerFailure_Passes()
    {
        await using var api = Api(Failing(Shipping, new OrderPlaced(cartId), new InvalidOperationException("closed")));

        await api.Given().When(Acting()).Then([ExpectConsumerFailure(new OrderPlaced(cartId))], Ct);
    }

    [Fact]
    public async Task ExpectingAConsumerFailureWhenNoneFailed_FailsSayingSo()
    {
        await using var api = Api(new CatchUpOf(_ => Task.CompletedTask));

        var failure = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given().When(Acting()).Then([ExpectConsumerFailure(new OrderPlaced(cartId))], Ct));

        Assert.Equal(
            $"When action: ExpectConsumerFailure(...): expected a consumer to fail on OrderPlaced {Json(cartId)}, but no consumer failed.",
            failure.Message);
    }

    [Fact]
    public async Task ExpectingAConsumerFailureOnAnotherMessage_FailsTheStepOnTheReportedOne()
    {
        await using var api = Api(Failing(Shipping, new ShipOrder(cartId), new InvalidOperationException("closed")));

        var failure = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given().When(Acting()).Then([ExpectConsumerFailure(new OrderPlaced(cartId))], Ct));

        Assert.Equal($"When action: RabbitMQ queue shipping failed on ShipOrder {Json(cartId)}: closed", failure.Message);
    }

    [Fact]
    public async Task ExpectingOneOfTwoConsumerFailures_FailsTheStepOnTheOther()
    {
        await using var api = Api(
            Failing(Shipping, new OrderPlaced(cartId), new InvalidOperationException("closed")),
            Failing(Shipping, new ShipOrder(cartId), new InvalidOperationException("no trucks")));

        var failure = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given().When(Acting()).Then([ExpectConsumerFailure(new OrderPlaced(cartId))], Ct));

        Assert.Equal($"When action: RabbitMQ queue shipping failed on ShipOrder {Json(cartId)}: no trucks", failure.Message);
    }

    [Fact]
    public async Task ExpectingAFailureOfAnotherConsumer_DoesNotCount()
    {
        await using var api = Api(Failing(Billing, new ShipOrder(cartId), new InvalidOperationException("closed")));

        var failure = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given().When(Acting()).Then([ExpectConsumerFailure(new ShipOrder(cartId), Shipping)], Ct));

        Assert.Equal($"When action: RabbitMQ queue billing failed on ShipOrder {Json(cartId)}: closed", failure.Message);
    }

    [Fact]
    public async Task ExpectingAFailureOfTheConsumerThatFailed_Passes()
    {
        await using var api = Api(Failing(Shipping, new ShipOrder(cartId), new InvalidOperationException("closed")));

        await api.Given().When(Acting()).Then([ExpectConsumerFailure(new ShipOrder(cartId), Shipping)], Ct);
    }

    [Fact]
    public async Task ExpectingAFailureOfAConsumerThatDidNotFail_FailsNamingIt()
    {
        await using var api = Api(new CatchUpOf(_ => Task.CompletedTask));

        var failure = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given().When(Acting()).Then([ExpectConsumerFailure(new ShipOrder(cartId), Shipping)], Ct));

        Assert.Equal(
            $"When action: ExpectConsumerFailure(...): expected RabbitMQ queue shipping to fail on ShipOrder {Json(cartId)}, but it didn't.",
            failure.Message);
    }

    [Fact]
    public async Task ExpectingAConsumerFailureOnAMessageWithOtherFields_DoesNotCount()
    {
        var other = Guid.NewGuid();
        await using var api = Api(Failing(Shipping, new OrderPlaced(other), new InvalidOperationException("closed")));

        var failure = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given().When(Acting()).Then([ExpectConsumerFailure(new OrderPlaced(cartId))], Ct));

        Assert.Equal($"When action: RabbitMQ queue shipping failed on OrderPlaced {Json(other)}: closed", failure.Message);
    }

    [Fact]
    public async Task ExpectingTheSameConsumerFailureTwice_PassesBoth()
    {
        await using var api = Api(Failing(Shipping, new OrderPlaced(cartId), new InvalidOperationException("closed")));

        await api.Given().When(Acting())
            .Then([ExpectConsumerFailure(new OrderPlaced(cartId)), ExpectConsumerFailure(new OrderPlaced(cartId), Shipping)], Ct);
    }

    [Fact]
    public async Task ConsumerFailure_IsRecordedOnTheCatchUpSpan()
    {
        await using var api = Api(Failing(Shipping, new ShipOrder(cartId), new InvalidOperationException("closed")));

        var failure = await Assert.ThrowsAsync<AssertionException>(() => api.Given().When(Acting()).Then([], Ct));

        var catchUp = stopped.Single(span => span.DisplayName == "catch-up" && span.StatusDescription == failure.Message);
        Assert.Equal(ActivityStatusCode.Error, catchUp.Status);
    }

    [Fact]
    public async Task ConsumerSkip_LetsTheNextStepRunAndIsListedOnTheCatchUpSpan()
    {
        await using var api = Api(OnlyAfter(1, Skipping(Shipping, new ShipOrder(cartId), new InvalidOperationException("damaged"))));

        await api.Given(Acting()).When(Acting()).Then([], Ct);

        Assert.Equal([$"RabbitMQ queue shipping skipped ShipOrder {Json(cartId)}: damaged"], SkippedOnTheCatchUpSpans());
    }

    [Fact]
    public async Task ExpectingTheReportedConsumerSkip_Passes()
    {
        await using var api = Api(Skipping(Shipping, new ShipOrder(cartId), new InvalidOperationException("damaged")));

        await api.Given().When(Acting()).Then([ExpectConsumerSkip(new ShipOrder(cartId)), ExpectConsumerSkip(new ShipOrder(cartId), Shipping)], Ct);
    }

    [Fact]
    public async Task ExpectingAConsumerSkipWhenNoneSkipped_FailsSayingSo()
    {
        await using var api = Api(new CatchUpOf(_ => Task.CompletedTask));

        var failure = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given().When(Acting()).Then([ExpectConsumerSkip(new ShipOrder(cartId))], Ct));

        Assert.Equal(
            $"When action: ExpectConsumerSkip(...): expected a consumer to skip ShipOrder {Json(cartId)}, but no consumer skipped it.",
            failure.Message);
    }

    [Fact]
    public async Task ExpectingASkipByAnotherConsumer_FailsNamingTheConsumer()
    {
        await using var api = Api(Skipping(Billing, new ShipOrder(cartId), null));

        var failure = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given().When(Acting()).Then([ExpectConsumerSkip(new ShipOrder(cartId), Shipping)], Ct));

        Assert.Equal(
            $"When action: ExpectConsumerSkip(...): expected RabbitMQ queue shipping to skip ShipOrder {Json(cartId)}, but it didn't.",
            failure.Message);
    }

    [Fact]
    public async Task ExpectingASkipThatHappenedInGiven_FailsAsIfNothingWasSkipped()
    {
        await using var api = Api(OnlyAfter(1, Skipping(Shipping, new ShipOrder(cartId), new InvalidOperationException("damaged"))));

        var failure = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(Acting()).When(Acting()).Then([ExpectConsumerSkip(new ShipOrder(cartId))], Ct));

        Assert.EndsWith("but no consumer skipped it.", failure.Message);
    }

    [Fact]
    public async Task SkipWithoutAnError_IsListedWithoutOne()
    {
        await using var api = Api(Skipping(Shipping, new ShipOrder(cartId), null));

        await api.Given().When(Acting()).Then([], Ct);

        Assert.Equal([$"RabbitMQ queue shipping skipped ShipOrder {Json(cartId)}"], SkippedOnTheCatchUpSpans());
    }

    [Fact]
    public async Task ExpectingAConsumerFailureOnASkippedMessage_FailsSayingNoneFailed()
    {
        await using var api = Api(Skipping(Shipping, new ShipOrder(cartId), new InvalidOperationException("damaged")));

        var failure = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given().When(Acting()).Then([ExpectConsumerFailure(new ShipOrder(cartId))], Ct));

        Assert.EndsWith("but no consumer failed.", failure.Message);
    }

    [Fact]
    public async Task ConsumerFailureWhileAnotherIsStillBehind_FailsTheStepAtOnce()
    {
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var api = Api(
            new CatchUpOf(async context =>
            {
                context.NotCaughtUp("A", "behind");
                await using (context.Token.Register(cancelled.SetResult))
                    await Task.Delay(Timeout.Infinite, context.Token);
            }),
            Failing(Shipping, new ShipOrder(cartId), new InvalidOperationException("closed")));

        var failure = await Assert.ThrowsAsync<AssertionException>(() => api.Given().When(Acting()).Then([], Ct));

        Assert.Equal($"When action: RabbitMQ queue shipping failed on ShipOrder {Json(cartId)}: closed", failure.Message);
        await cancelled.Task.WaitAsync(Ct);
    }

    [Fact]
    public async Task StepTrackerReportingAFailure_FailsTheStepAtOnce()
    {
        await using var api = Api().CatchUp(new TrackerOf(async (step, context) =>
        {
            await step(context.Token);
            context.Failed("Wolverine handler of ShipOrder", new Observed(new ShipOrder(cartId), null), new InvalidOperationException("closed"));
            await Task.Delay(Timeout.Infinite, context.Token);
        }));

        var failure = await Assert.ThrowsAsync<AssertionException>(() => api.Given().When(Acting()).Then([], Ct));

        Assert.Equal($"When action: Wolverine handler of ShipOrder failed on ShipOrder {Json(cartId)}: closed", failure.Message);
    }

    [Fact]
    public async Task StepTrackerReportingAnExpectedFailure_LetsTheStepGoOn()
    {
        await using var api = Api().CatchUp(new TrackerOf(async (step, context) =>
        {
            await step(context.Token);
            context.Failed("Wolverine handler of ShipOrder", new Observed(new ShipOrder(cartId), null), new InvalidOperationException("closed"));
        }));

        await api.Given().When(Acting()).Then([ExpectConsumerFailure(new ShipOrder(cartId))], Ct);
    }

    [Fact]
    public async Task StepTrackerReportingASkip_ListsItOnTheCatchUpSpan()
    {
        await using var api = Api().CatchUp(new TrackerOf(async (step, context) =>
        {
            await step(context.Token);
            context.Skipped("Wolverine handler of ShipOrder", new Observed(new ShipOrder(cartId), null), new InvalidOperationException("dead-lettered"));
        }));

        await api.Given().When(Acting()).Then([ExpectConsumerSkip(new ShipOrder(cartId))], Ct);

        Assert.Equal([$"Wolverine handler of ShipOrder skipped ShipOrder {Json(cartId)}: dead-lettered"], SkippedOnTheCatchUpSpans());
    }

    private string[] SkippedOnTheCatchUpSpans() =>
    [
        .. stopped.Where(span => span.DisplayName == "catch-up")
            .Select(span => span.GetTagItem("ogooreck.catch_up.skipped"))
            .OfType<string[]>()
            .SelectMany(items => items)
            .Where(item => item.Contains(cartId.ToString()))
    ];
}

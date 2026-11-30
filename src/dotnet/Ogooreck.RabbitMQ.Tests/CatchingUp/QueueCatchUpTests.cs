using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Time.Testing;
using Ogooreck.API;
using Ogooreck.Assertions;
using Ogooreck.RabbitMQ.Tests.Fixtures;
using Ogooreck.Sample.RabbitMQ.Events;
using RabbitMQ.Client;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.API.ApiSpecification;
using static Ogooreck.RabbitMQ.Tests.Fixtures.ShopRequests;

namespace Ogooreck.RabbitMQ.Tests.CatchingUp;

public class QueueCatchUpTests(RabbitMQBroker broker): IDisposable
{
    private readonly Guid cartId = Guid.NewGuid();
    private readonly CancellationToken ct = TestContext.Current.CancellationToken;
    private readonly FakeTimeProvider clock = new();
    private readonly TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ConcurrentQueue<Activity> stopped = new();
    private ActivityListener? listener;

    public void Dispose() => listener?.Dispose();

    private string Json => $"{{\"cartId\":\"{cartId}\"}}";

    private RabbitMQApi App(RabbitMQPlugin? plugin = null) =>
        new(broker, AppSettings.Own() with { Deadline = TimeSpan.FromSeconds(30) }, plugin);

    private static Func<IChannel, ulong, int, Task> NackedWithRequeueUntil(int delivery) =>
        async (channel, tag, delivered) =>
        {
            if (delivered <= delivery)
                await channel.BasicNackAsync(tag, false, true);
            else
                await channel.BasicAckAsync(tag, false);
        };

    private static Task Rejected(IChannel channel, ulong tag, int _) => channel.BasicRejectAsync(tag, false).AsTask();

    private static Task NackedWithoutRequeue(IChannel channel, ulong tag, int _) => channel.BasicNackAsync(tag, false, false).AsTask();

    private void ListenToSpans()
    {
        listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Ogooreck",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = stopped.Enqueue
        };
        ActivitySource.AddActivityListener(listener);
    }

    private string[] SkippedOnTheCatchUpSpans() =>
    [
        .. stopped.Where(span => span.DisplayName == "catch-up")
            .Select(span => span.GetTagItem("ogooreck.catch_up.skipped"))
            .OfType<string[]>()
            .SelectMany(items => items)
            .Where(item => item.Contains(cartId.ToString()))
    ];

    [Fact]
    public async Task CatchingUpWithAClockThatNeverMoves_EndsOnceTheConsumerHandledTheMessage()
    {
        await using var app = App();
        await using var shop = app.With(spec => spec.Clock(clock));

        await shop.Given(CheckOut(cartId))
            .When(GetOrder(cartId))
            .Then([ExpectResponse(OK, Body(new { status = "Shipped" }))], ct);
    }

    [Fact]
    public async Task MessageNackedWithRequeueEveryTime_FailsTheStepOnItsFourthDelivery()
    {
        await using var app = App(Messaging.RabbitMQ.ConsumerFailsAfter(attempts: 3));
        await using var shop = app.With(spec => spec.Clock(clock));
        var queue = new TestQueue(app);

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            shop.Given(queue.Consumed(NackedWithRequeueUntil(4))).When(queue.Published(new ShipOrder(cartId))).Then([], ct));

        Assert.Equal($"Given:{Environment.NewLine}  1. action{Environment.NewLine}When action: RabbitMQ queue {queue.Name} failed on ShipOrder {Json}: delivered 4 times", error.Message);
    }

    [Fact]
    public async Task HandlerThatThrowsOnEveryDelivery_FailsTheStepWithItsLastException()
    {
        await using var app = App();
        await using var shop = app.With(spec => spec.Clock(clock));
        var queue = new TestQueue(app);

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            shop.Given(queue.Consumed(async (channel, tag, delivered) =>
                {
                    if (delivered > 4)
                    {
                        await channel.BasicAckAsync(tag, false);
                        return;
                    }

                    await channel.BasicNackAsync(tag, false, true);
                    throw new InvalidOperationException($"The warehouse is closed, delivery {delivered}");
                }))
                .When(queue.Published(new ShipOrder(cartId))).Then([], ct));

        Assert.Equal($"Given:{Environment.NewLine}  1. action{Environment.NewLine}When action: RabbitMQ queue {queue.Name} failed on ShipOrder {Json}: The warehouse is closed, delivery 3",
            error.Message);
    }

    [Fact]
    public async Task MessageRedeliveredWithDefaultSettings_FailsTheStepOnItsFourthDelivery()
    {
        await using var app = App();
        await using var shop = app.With(spec => spec.Clock(clock));
        var queue = new TestQueue(app);

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            shop.Given(queue.Consumed(NackedWithRequeueUntil(4))).When(queue.Published(new ShipOrder(cartId))).Then([], ct));

        Assert.EndsWith(": delivered 4 times", error.Message);
    }

    [Fact]
    public async Task MessageDeliveredThreeTimesThenHandled_IsNotAFailure()
    {
        await using var app = App();
        await using var shop = app.With(spec => spec.Clock(clock));
        var queue = new TestQueue(app);

        await shop.Given(queue.Consumed(NackedWithRequeueUntil(2))).When(queue.Published(new ShipOrder(cartId))).Then([], ct);
    }

    [Fact]
    public async Task ExpectingTheQueueConsumerToFailOnTheRedeliveredMessage_Passes()
    {
        await using var app = App();
        await using var shop = app.With(spec => spec.Clock(clock));
        var queue = new TestQueue(app);

        await shop.Given(queue.Consumed(NackedWithRequeueUntil(4)))
            .When(queue.Published(new ShipOrder(cartId)))
            .Then([Messaging.RabbitMQ.ExpectQueueConsumerFailure(queue.Name, new ShipOrder(cartId))], ct);
    }

    [Fact]
    public async Task ExpectingAConsumerFailureOnTheRedeliveredMessage_Passes()
    {
        await using var app = App();
        await using var shop = app.With(spec => spec.Clock(clock));
        var queue = new TestQueue(app);

        await shop.Given(queue.Consumed(NackedWithRequeueUntil(4)))
            .When(queue.Published(new ShipOrder(cartId)))
            .Then([Messaging.RabbitMQ.ExpectConsumerFailure(new ShipOrder(cartId))], ct);
    }

    [Fact]
    public async Task ExpectingAFailureOfAnotherQueue_DoesNotCount()
    {
        await using var app = App();
        await using var shop = app.With(spec => spec.Clock(clock));
        var queue = new TestQueue(app);

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            shop.Given(queue.Consumed(NackedWithRequeueUntil(4)))
                .When(queue.Published(new ShipOrder(cartId)))
                .Then([Messaging.RabbitMQ.ExpectQueueConsumerFailure("billing", new ShipOrder(cartId))], ct));

        Assert.Equal($"Given:{Environment.NewLine}  1. action{Environment.NewLine}When action: RabbitMQ queue {queue.Name} failed on ShipOrder {Json}: delivered 4 times", error.Message);
    }

    [Fact]
    public async Task MessageRejectedWithoutRequeue_CountsAsCaughtUpAndSkipped()
    {
        ListenToSpans();
        await using var app = App();
        await using var shop = app.With(spec => spec.Clock(clock));
        var queue = new TestQueue(app);

        await shop.Given(queue.Consumed(Rejected)).When(queue.Published(new ShipOrder(cartId))).Then([], ct);

        Assert.Equal([$"RabbitMQ queue {queue.Name} skipped ShipOrder {Json}"], SkippedOnTheCatchUpSpans());
    }

    [Fact]
    public async Task MessageNackedWithoutRequeue_CountsAsCaughtUpAndSkipped()
    {
        ListenToSpans();
        await using var app = App();
        await using var shop = app.With(spec => spec.Clock(clock));
        var queue = new TestQueue(app);

        await shop.Given(queue.Consumed(NackedWithoutRequeue)).When(queue.Published(new ShipOrder(cartId))).Then([], ct);

        Assert.Equal([$"RabbitMQ queue {queue.Name} skipped ShipOrder {Json}"], SkippedOnTheCatchUpSpans());
    }

    [Fact]
    public async Task ExpectingTheQueueConsumerToRejectTheRejectedMessage_Passes()
    {
        await using var app = App();
        await using var shop = app.With(spec => spec.Clock(clock));
        var queue = new TestQueue(app);

        await shop.Given(queue.Consumed(Rejected))
            .When(queue.Published(new ShipOrder(cartId)))
            .Then([Messaging.RabbitMQ.ExpectQueueConsumerRejected(queue.Name, new ShipOrder(cartId))], ct);
    }

    [Fact]
    public async Task ExpectingAConsumerSkipOfTheRejectedMessage_Passes()
    {
        await using var app = App();
        await using var shop = app.With(spec => spec.Clock(clock));
        var queue = new TestQueue(app);

        await shop.Given(queue.Consumed(Rejected))
            .When(queue.Published(new ShipOrder(cartId)))
            .Then([Messaging.RabbitMQ.ExpectConsumerSkip(new ShipOrder(cartId))], ct);
    }

    [Fact]
    public async Task ExpectingARejectionByAnotherQueue_DoesNotCount()
    {
        await using var app = App();
        await using var shop = app.With(spec => spec.Clock(clock));
        var queue = new TestQueue(app);

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            shop.Given(queue.Consumed(Rejected))
                .When(queue.Published(new ShipOrder(cartId)))
                .Then([Messaging.RabbitMQ.ExpectQueueConsumerRejected("billing", new ShipOrder(cartId))], ct));

        Assert.Equal(
            $"Given:{Environment.NewLine}  1. action{Environment.NewLine}When action: ExpectConsumerSkip(...): expected RabbitMQ queue billing to skip ShipOrder {Json}, but it didn't.",
            error.Message);
    }

    [Fact]
    public async Task WaitingOnlyForTheShippingQueue_RunsTheNextStepWhileAnotherQueueIsBehind()
    {
        var settings = AppSettings.Own() with { Deadline = TimeSpan.FromSeconds(30) };
        await using var app = new RabbitMQApi(broker, settings, Messaging.RabbitMQ.WaitingOnlyFor(settings.Queues.ShippingQueue));
        await using var shop = app.With(spec => spec.Clock(clock));
        var blocked = new TestQueue(app);

        try
        {
            await shop.Given(blocked.Consumed((_, _, _) => release.Task), blocked.Published(new ShipOrder(cartId)), CheckOut(cartId))
                .When(GetOrder(cartId))
                .Then([ExpectResponse(OK, Body(new { status = "Shipped" }))], ct);
        }
        finally
        {
            release.TrySetResult();
        }
    }

    [Fact]
    public async Task WaitingOnlyForAQueueTheAppDoesNotConsume_FailsTheFirstStep()
    {
        var settings = AppSettings.Own();
        await using var shop = new RabbitMQApi(broker, settings, Messaging.RabbitMQ.WaitingOnlyFor("billing"));

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            shop.Given().When(GetOrder(cartId)).Then([], ct));

        Assert.Equal(
            $"When request: plugin RabbitMQPlugin failed to start: RabbitMQ plugin: WaitingOnlyFor names queue billing, but the app consumes only: {settings.Queues.ShippingQueue}.",
            error.Message);
    }

    [Fact]
    public async Task ConsumingFromTwoQueues_CountsTheirHandlersApart()
    {
        var deadline = TimeSpan.FromSeconds(2);
        await using var app = new RabbitMQApi(broker, AppSettings.Own() with { Deadline = deadline });
        var handling = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocked = new TestQueue(app);
        await using var shop = app.With(spec => spec.Clock(clock)
            .CatchUp(_ =>
            {
                if (handling.Task.IsCompleted)
                    clock.Advance(deadline);
                return Task.CompletedTask;
            }));

        var error = await Assert.ThrowsAsync<AssertionException>(async () =>
        {
            try
            {
                await shop.Given(blocked.Consumed((_, _, _) =>
                    {
                        handling.TrySetResult();
                        return release.Task;
                    }))
                    .When(blocked.Published(new ShipOrder(cartId), handlerStarted: handling.Task)).Then([], ct);
            }
            finally
            {
                release.TrySetResult();
            }
        });

        Assert.Contains($"RabbitMQ queue {blocked.Name}: not caught up. Handlers running: 1. Requeues pending: 0.", error.Message);
        Assert.DoesNotContain($"RabbitMQ queue {app.Queues.ShippingQueue}: not caught up. Handlers running: 1.", error.Message);
    }

    [Fact]
    public async Task CatchingUpWithYourOwnCatchUp_ReplacesTheQueueCatchUp()
    {
        var settings = AppSettings.Own() with { ConsumeShippingOutsideTheContainer = true };
        await using var shop = new RabbitMQApi(broker, settings,
            Messaging.RabbitMQ.CatchingUpWith(new UntilEmpty(broker, settings.Queues.ShippingQueue)));

        await shop.Given()
            .When(GetOrder(cartId))
            .Then([ExpectResponse(NotFound)], ct);
    }

    private sealed class UntilEmpty(RabbitMQBroker broker, string queue): ICatchUp
    {
        public Task CatchUp(CatchUpContext context) => broker.UntilEmpty(queue, context.Token);
    }
}

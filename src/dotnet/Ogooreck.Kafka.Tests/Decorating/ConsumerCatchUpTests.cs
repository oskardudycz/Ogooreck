using System.Collections.Concurrent;
using System.Diagnostics;
using Confluent.Kafka;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using Ogooreck.API;
using Ogooreck.Assertions;
using Ogooreck.Kafka.Tests.Fixtures;
using Ogooreck.Sample.Kafka.Events;
using Ogooreck.Sample.Kafka.Shipping;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.API.ApiSpecification;
using static Ogooreck.Kafka.Tests.Fixtures.ShopRequests;

namespace Ogooreck.Kafka.Tests.Decorating;

public class ConsumerCatchUpTests(KafkaBroker broker): IDisposable
{
    private readonly Guid cartId = Guid.NewGuid();
    private readonly CancellationToken ct = TestContext.Current.CancellationToken;
    private readonly ShippingFaults faults = new();
    private readonly TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Dispose() => release.TrySetResult();

    private string Json => $"{{\"cartId\":\"{cartId}\"}}";

    private TestStep PlaceOrderReadAgainAndAgain() =>
        Request(async client =>
        {
            var response = await client.PostAsync($"/carts/{cartId}/checkout", null, ct);
            await faults.Reread(cartId).WaitAsync(ct);
            return response;
        });

    [Fact]
    public async Task CatchingUpWithAClockThatNeverMoves_EndsOnceTheConsumersReachTheEndOffsets()
    {
        await broker.App.Given().When(GetCart(cartId)).Then([ExpectResponse(OK)], ct);
        await using var shop = broker.App.With(spec => spec.Clock(new FakeTimeProvider()));

        await shop.Given()
            .When(CheckOut(cartId))
            .Then([ExpectPublishedIn(Messaging.Kafka.Published, new CartConfirmed(cartId), new OrderPlaced(cartId), new ShipOrder(cartId))], ct);
    }

    [Fact]
    public async Task AConsumerTheAppStartsAfterTheFirstStep_IsWaitedForInTheNextCatchUp()
    {
        var app = AppSettings.Own(await broker.NewTopic());
        var services = new AppServicesPlugin();
        await using var shop = new KafkaApi(broker, app,
            new ExtraConsumerPlugin(broker, $"audit-{Guid.NewGuid()}"), Messaging.Kafka, services);
        await shop.Given().When(GetCart(cartId)).Then([ExpectResponse(OK)], ct);

        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var audit = services.Services.GetServices<IConsumer<string, string>>().First();
        audit.Subscribe(app.Topic);
        var joined = new TaskCompletionSource();
        var auditing = Task.Run(() =>
        {
            while (!stopping.IsCancellationRequested)
            {
                audit.Consume(TimeSpan.FromMilliseconds(100));
                if (audit.Assignment.Count > 0)
                    joined.TrySetResult();
            }
        }, CancellationToken.None);
        await joined.Task.WaitAsync(ct);

        await shop.Given()
            .When(CheckOut(cartId))
            .Then([ExpectPublishedIn(Messaging.Kafka.Published, new CartConfirmed(cartId), new OrderPlaced(cartId), new ShipOrder(cartId))], ct);

        await stopping.CancelAsync();
        await auditing.ContinueWith(_ => { }, TaskScheduler.Default);
        audit.Close();
    }

    [Fact]
    public async Task AConsumerTheAppClosesAfterTheFirstStep_IsNoLongerWaitedFor()
    {
        var app = AppSettings.Own(await broker.NewTopic());
        var services = new AppServicesPlugin();
        await using var shop = new KafkaApi(broker, app,
            new ExtraConsumerPlugin(broker, $"audit-{Guid.NewGuid()}"), Messaging.Kafka, services);
        await shop.Given().When(GetCart(cartId)).Then([ExpectResponse(OK)], ct);
        var audit = services.Services.GetServices<IConsumer<string, string>>().First();
        await ConsumeUntilJoined(audit, app.Topic);

        audit.Close();

        await shop.Given()
            .When(CheckOut(cartId))
            .Then([ExpectPublishedIn(Messaging.Kafka.Published, new CartConfirmed(cartId), new OrderPlaced(cartId), new ShipOrder(cartId))], ct);
    }

    [Fact]
    public async Task AConsumerTheAppClosesAndDisposesAfterTheFirstStep_IsNoLongerWaitedFor()
    {
        var app = AppSettings.Own(await broker.NewTopic());
        var services = new AppServicesPlugin();
        await using var shop = new KafkaApi(broker, app,
            new ExtraConsumerPlugin(broker, $"audit-{Guid.NewGuid()}"), Messaging.Kafka, services);
        await shop.Given().When(GetCart(cartId)).Then([ExpectResponse(OK)], ct);
        var audit = services.Services.GetServices<IConsumer<string, string>>().First();
        await ConsumeUntilJoined(audit, app.Topic);

        audit.Close();
        audit.Dispose();

        await shop.Given()
            .When(CheckOut(cartId))
            .Then([ExpectPublishedIn(Messaging.Kafka.Published, new CartConfirmed(cartId), new OrderPlaced(cartId), new ShipOrder(cartId))], ct);
    }

    [Fact]
    public async Task DecoratedConsumerThatRejoinsItsGroup_IsStillRecognizedAsOwnConsumer()
    {
        var app = AppSettings.Own(await broker.NewTopic());
        var services = new AppServicesPlugin();
        await using var shop = new KafkaApi(broker, app,
            new ExtraConsumerPlugin(broker, $"audit-{Guid.NewGuid()}"), Messaging.Kafka, services);
        await shop.Given().When(GetCart(cartId)).Then([ExpectResponse(OK)], ct);

        var audit = services.Services.GetServices<IConsumer<string, string>>().First();
        using (var firstJoin = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            audit.Subscribe(app.Topic);
            var firstPolling = Poll(audit, firstJoin.Token);
            while (audit.Assignment.Count == 0 || string.IsNullOrEmpty(audit.MemberId))
                await Task.Delay(TimeSpan.FromMilliseconds(20), ct);
            await shop.Given().When(GetCart(cartId)).Then([ExpectResponse(OK)], ct);
            await firstJoin.CancelAsync();
            await firstPolling;
        }

        var firstMemberId = audit.MemberId;
        audit.Unsubscribe();
        audit.Subscribe(app.Topic);
        using var rejoined = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var polling = Poll(audit, rejoined.Token);
        while (audit.Assignment.Count == 0 || string.IsNullOrEmpty(audit.MemberId) || audit.MemberId == firstMemberId)
            await Task.Delay(TimeSpan.FromMilliseconds(20), ct);

        await shop.Given()
            .When(CheckOut(cartId))
            .Then([ExpectPublishedIn(Messaging.Kafka.Published, new CartConfirmed(cartId), new OrderPlaced(cartId), new ShipOrder(cartId))], ct);

        await rejoined.CancelAsync();
        await polling;
        audit.Close();
    }

    [Fact]
    public async Task ConsumerResolvedButNotYetPolling_IsSkippedUntilItStartsConsuming()
    {
        var app = AppSettings.Own(await broker.NewTopic());
        var services = new AppServicesPlugin();
        await using var shop = new KafkaApi(broker, app,
            new ExtraConsumerPlugin(broker, $"audit-{Guid.NewGuid()}"), Messaging.Kafka, services);
        await shop.Given().When(GetCart(cartId)).Then([ExpectResponse(OK)], ct);

        var audit = services.Services.GetServices<IConsumer<string, string>>().First();
        await shop.Given()
            .When(CheckOut(cartId))
            .Then([ExpectPublishedIn(Messaging.Kafka.Published, new CartConfirmed(cartId), new OrderPlaced(cartId), new ShipOrder(cartId))], ct);

        audit.Close();
    }

    private static Task Poll(IConsumer<string, string> consumer, CancellationToken ct) =>
        Task.Run(() =>
        {
            try
            {
                while (true)
                    consumer.Consume(ct);
            }
            catch (OperationCanceledException)
            {
            }
        }, CancellationToken.None);

    private async Task ConsumeUntilJoined(IConsumer<string, string> consumer, string topic)
    {
        consumer.Subscribe(topic);
        while (consumer.Assignment.Count == 0)
            await Task.Run(() => consumer.Consume(TimeSpan.FromMilliseconds(100)), ct);
    }

    [Fact]
    public async Task RecordReadAgainAndAgain_FailsTheStepOnItsFourthRead()
    {
        var app = AppSettings.Own(await broker.NewTopic());
        faults.RereadOf(cartId, 4);
        await using var shop = new KafkaApi(broker, app, Messaging.Kafka.ConsumerFailsAfter(attempts: 3), new SharedFaultsPlugin(faults));

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            shop.Given().When(PlaceOrderReadAgainAndAgain()).Then([], ct));

        Assert.Equal(
            $"When request POST /carts/{cartId}/checkout: Kafka consumer group {app.ShippingGroupId} failed on OrderPlaced {Json}: read 4 times",
            error.Message);
    }

    [Fact]
    public async Task RecordReadTwiceThenCommitted_IsNotAFailure()
    {
        var app = AppSettings.Own(await broker.NewTopic());
        faults.RereadOf(cartId, 1);
        await using var shop = new KafkaApi(broker, app, Messaging.Kafka, new SharedFaultsPlugin(faults));

        await shop.Given()
            .When(CheckOut(cartId))
            .Then([ExpectPublishedIn(Messaging.Kafka.Published, new CartConfirmed(cartId), new OrderPlaced(cartId), new ShipOrder(cartId))], ct);
    }

    [Fact]
    public async Task ConsumerReportingTheEndOfAPartition_IsNotFailedForReadingTheNextRecordOnce()
    {
        var app = AppSettings.Own(await broker.NewTopic()) with { PartitionEof = true };
        await using var shop = new KafkaApi(broker, app, Messaging.Kafka.ConsumerFailsAfter(attempts: 1));

        await shop.Given()
            .When(CheckOut(cartId))
            .Then([ExpectPublishedIn(Messaging.Kafka.Published, new CartConfirmed(cartId), new OrderPlaced(cartId), new ShipOrder(cartId))], ct);
    }

    [Fact]
    public async Task ExpectingTheGroupToFailOnTheRecordReadAgainAndAgain_Passes()
    {
        var app = AppSettings.Own(await broker.NewTopic());
        faults.RereadOf(cartId, 4);
        await using var shop = new KafkaApi(broker, app, Messaging.Kafka, new SharedFaultsPlugin(faults));

        await shop.Given()
            .When(PlaceOrderReadAgainAndAgain())
            .Then([Messaging.Kafka.ExpectConsumerGroupFailure(app.ShippingGroupId, new OrderPlaced(cartId))], ct);
    }

    [Fact]
    public async Task ExpectingAConsumerFailureOnTheRecordReadAgainAndAgain_Passes()
    {
        var app = AppSettings.Own(await broker.NewTopic());
        faults.RereadOf(cartId, 4);
        await using var shop = new KafkaApi(broker, app, Messaging.Kafka, new SharedFaultsPlugin(faults));

        await shop.Given()
            .When(PlaceOrderReadAgainAndAgain())
            .Then([Messaging.Kafka.ExpectConsumerFailure(new OrderPlaced(cartId))], ct);
    }

    [Fact]
    public async Task WaitingOnlyForTheShippingGroup_RunsTheNextStepWhileAnotherGroupIsBehind()
    {
        var app = AppSettings.Own(await broker.NewTopic());
        await using var shop = new KafkaApi(broker, app, new BlockedGroup(broker, app.Topic, release.Task),
            Messaging.Kafka.WaitingOnlyFor(app.ShippingGroupId));

        await shop.Given(CheckOut(cartId))
            .When(GetCart(cartId))
            .Then([ExpectResponse(OK)], ct);
    }

    [Fact]
    public async Task GroupStillBehindAtTheDeadline_FailsSayingHowFarItGot()
    {
        var app = AppSettings.Own(await broker.NewTopic());
        await using var shop = new KafkaApi(broker, app, new BlockedGroup(broker, app.Topic, release.Task), Messaging.Kafka);
        await using var hurried = shop.With(spec => spec.Deadline(TimeSpan.FromSeconds(3)));

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            hurried.Given().When(CheckOut(cartId)).Then([], ct));

        Assert.StartsWith($"When request POST /carts/{cartId}/checkout: the app didn't catch up within 00:00:03.", error.Message);
        Assert.Contains($" Kafka consumer group blocked-", error.Message);
        Assert.Contains($"has not caught up (inside Consume: False): {app.Topic} partition 0 position", error.Message);
    }

    [Fact]
    public async Task WaitingOnlyForAGroupNoConsumerIsIn_FailsWhenThePluginStarts()
    {
        var app = AppSettings.Own(await broker.NewTopic());
        await using var shop = new KafkaApi(broker, app, Messaging.Kafka.WaitingOnlyFor("billing"));

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            shop.Given().When(GetCart(cartId)).Then([], ct));

        Assert.Equal(
            $"When request: plugin KafkaPlugin`2 failed to start: Kafka plugin: WaitingOnlyFor names group billing, but the app's consumers are in: {app.ShippingGroupId}.",
            error.Message);
    }

    [Fact]
    public async Task StartingThePluginPastTheDeadline_FailsTheFirstStepWithTheBrokerErrorsTraced()
    {
        var stopped = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Ogooreck.Kafka",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = stopped.Enqueue
        };
        ActivitySource.AddActivityListener(listener);
        await using var consuming = KafkaPlugin.Consuming(() => Task.FromResult("localhost:1"), ["shop-events"]);
        await using var shop = broker.PublishOnly.With(spec => spec.Deadline(TimeSpan.FromMilliseconds(500)).Use(consuming));

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            shop.Given().When(GetCart(cartId)).Then([], ct));

        Assert.Equal("When request: plugin KafkaConsumingPlugin didn't start within 00:00:00.5000000.", error.Message);
        Assert.Contains(stopped, span => span.DisplayName == "Kafka wait for the consumer's partitions" &&
                                         span.Events.Any(happened => happened.Name.StartsWith("Kafka error: ", StringComparison.Ordinal) &&
                                                                     happened.Name.Contains("localhost:1")));
    }

    [Fact]
    public async Task CatchingUpWithYourOwnCatchUp_ReplacesTheConsumerCatchUp()
    {
        var waited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var shop = broker.PublishOnly.With(spec => spec.Use(Messaging.Kafka.CatchingUpWith(new Marking(waited))));

        await shop.Given().When(CheckOut(cartId)).Then([ExpectPublishedIn(Messaging.Kafka.Published, new CartConfirmed(cartId), new OrderPlaced(cartId))], ct);

        Assert.True(waited.Task.IsCompleted);
    }

    private sealed class Marking(TaskCompletionSource waited): ICatchUp
    {
        public Task CatchUp(CatchUpContext context)
        {
            waited.TrySetResult();
            return Task.CompletedTask;
        }
    }

    private sealed class BlockedGroup(KafkaBroker broker, string topic, Task release): ISpecificationPlugin
    {
        public void Register(SpecificationPluginRegistration registration) =>
            registration.Services(services =>
            {
                var consumer = new ConsumerBuilder<string, string>(new ConsumerConfig
                {
                    BootstrapServers = broker.BootstrapServers,
                    GroupId = $"blocked-{Guid.NewGuid()}",
                    AutoOffsetReset = AutoOffsetReset.Earliest,
                    FetchWaitMaxMs = 10
                }).Build();
                services.Insert(0, ServiceDescriptor.Singleton<IConsumer<string, string>>(consumer));
                services.AddHostedService(provider =>
                    new Blocking(provider.GetServices<IConsumer<string, string>>().First(), topic, release));
            });
    }

    private sealed class Blocking(IConsumer<string, string> consumer, string topic, Task release): BackgroundService
    {
        protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
            Task.Run(async () =>
            {
                consumer.Subscribe(topic);
                try
                {
                    while (true)
                    {
                        try
                        {
                            consumer.Consume(stoppingToken);
                        }
                        catch (ConsumeException)
                        {
                            continue;
                        }

                        await release.WaitAsync(stoppingToken);
                    }
                }
                catch (OperationCanceledException)
                {
                }
                finally
                {
                    consumer.Close();
                }
            }, stoppingToken);
    }
}

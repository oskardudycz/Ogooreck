using Confluent.Kafka;
using Ogooreck.Assertions;
using Ogooreck.Kafka.Tests.Fixtures;
using Ogooreck.Sample.Kafka.Core;
using Ogooreck.Sample.Kafka.Events;
using Xunit;
using static Ogooreck.API.ApiSpecification;
using static Ogooreck.Kafka.Tests.Fixtures.ShopRequests;

namespace Ogooreck.Kafka.Tests.Consuming;

public class QuietCatchUpTests(KafkaBroker broker)
{
    private readonly Guid cartId = Guid.NewGuid();
    private readonly CancellationToken ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task ConsumingWithQuietFor_AllowsExpectNothingPublishedAndUnorderedChecks()
    {
        await using var kafka = KafkaPlugin.Consuming(() => Task.FromResult(broker.BootstrapServers), [KafkaOptions.DefaultTopic])
            .MessageTypes(typeof(CartConfirmed), typeof(OrderPlaced), typeof(ShipOrder))
            .QuietFor(TimeSpan.FromMilliseconds(100));
        await using var shop = broker.PublishOnly.With(spec => spec.Use(kafka));

        await shop.Given()
            .When(GetCart(cartId))
            .Then([ExpectNothingPublishedIn(kafka.Published)], ct);

        await shop.Given()
            .When(CheckOutAndShip(cartId))
            .Then([
                ExpectPublishedInAnyOrderIn(kafka.Published,
                    new ShipOrder(cartId), new OrderPlaced(cartId), new CartConfirmed(cartId))
            ], ct);
    }

    [Fact]
    public async Task ConsumingWithWaitingForGroups_WaitsUntilTheAppsConsumerGroupCatchesUp()
    {
        await using var kafka = KafkaPlugin.Consuming(() => Task.FromResult(broker.BootstrapServers), [AppSettings.SharedTopic])
            .MessageTypes(typeof(CartConfirmed), typeof(OrderPlaced), typeof(ShipOrder))
            .WaitingForGroups(AppSettings.Shared.ShippingGroupId)
            .QuietFor(TimeSpan.FromMilliseconds(100));
        await using var shop = broker.App.With(spec => spec.Use(kafka));

        await shop.Given()
            .When(CheckOut(cartId))
            .Then([
                ExpectPublishedInAnyOrderIn(kafka.Published,
                    new ShipOrder(cartId), new OrderPlaced(cartId), new CartConfirmed(cartId))
            ], ct);
    }

    [Fact]
    public async Task ConsumingWithWaitingForAnUnassignedGroup_FailsAtDeadlineSayingItHasNoAssignedPartitions()
    {
        var missingGroup = $"missing-{Guid.NewGuid()}";
        await using var kafka = KafkaPlugin.Consuming(() => Task.FromResult(broker.BootstrapServers), [KafkaOptions.DefaultTopic])
            .QuietFor(TimeSpan.FromMilliseconds(50))
            .WaitingForGroups(missingGroup);
        await using var shop = broker.PublishOnly.With(spec => spec.Deadline(TimeSpan.FromSeconds(1)).Use(kafka));

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            shop.Given().When(GetCart(cartId)).Then([], ct));

        Assert.Contains($"Kafka consumer group {missingGroup}: has no assigned partitions.", error.Message);
    }

    [Fact]
    public void EvaluatingLagReport_ReportsUnassignedLaggingAndCaughtUpStates()
    {
        var partition = new TopicPartition("orders", new Partition(0));

        Assert.Equal("has no assigned partitions", KafkaGroups.LagReport([], new Dictionary<TopicPartition, Offset>(), new Dictionary<TopicPartition, long>()));
        Assert.Equal("has not caught up: orders partition 0 committed Unset [-1001], end 3",
            KafkaGroups.LagReport([partition], new Dictionary<TopicPartition, Offset> { [partition] = Offset.Unset }, new Dictionary<TopicPartition, long> { [partition] = 3 }));
        Assert.Equal("has not caught up: orders partition 0 committed 1, end 3",
            KafkaGroups.LagReport([partition], new Dictionary<TopicPartition, Offset> { [partition] = new Offset(1) }, new Dictionary<TopicPartition, long> { [partition] = 3 }));
        Assert.Null(KafkaGroups.LagReport([partition], new Dictionary<TopicPartition, Offset> { [partition] = Offset.Unset }, new Dictionary<TopicPartition, long> { [partition] = 0 }));
        Assert.Null(KafkaGroups.LagReport([partition], new Dictionary<TopicPartition, Offset> { [partition] = new Offset(3) }, new Dictionary<TopicPartition, long> { [partition] = 3 }));
    }
}

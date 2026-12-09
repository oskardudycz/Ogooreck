using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using Confluent.Kafka;
using Microsoft.Extensions.DependencyInjection;
using Ogooreck.API;
using Ogooreck.Assertions;
using Ogooreck.Kafka;
using Ogooreck.Kafka.Tests.Fixtures;
using Ogooreck.Sample.Kafka.Core;
using Ogooreck.Sample.Kafka.Events;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.API.ApiSpecification;
using static Ogooreck.Kafka.Tests.Fixtures.ShopRequests;

namespace Ogooreck.Kafka.Tests.Consuming;

public class ConsumingOptionsTests(KafkaBroker broker)
{
    private readonly Guid cartId = Guid.NewGuid();
    private readonly CancellationToken ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task ConsumingTheTopic_ReadsWithThePluginsOptions()
    {
        await using var kafka = KafkaPlugin.Consuming(() => Task.FromResult(broker.BootstrapServers), [KafkaOptions.DefaultTopic])
            .MessageTypes(name => new[] { typeof(CartConfirmed), typeof(OrderPlaced) }.FirstOrDefault(type => type.FullName == name))
            .Headers(new MessageHeaders())
            .Json(JsonSerializerOptions.Web);
        await using var shop = broker.PublishOnly.With(spec => spec.Use(kafka));

        await shop.Given()
            .When(CheckOut(cartId))
            .Then([ExpectPublishedIn(kafka.Published, new CartConfirmed(cartId), new OrderPlaced(cartId))], ct);
    }

    [Fact]
    public async Task ConsumingWithAReadFunction_ReadsWithIt()
    {
        await using var kafka = KafkaPlugin.Consuming(() => Task.FromResult(broker.BootstrapServers), [KafkaOptions.DefaultTopic])
            .Read(recorded => new Observed(new OrderPlaced(Guid.TryParse(recorded.Message.Key, out var id) ? id : Guid.Empty),
                recorded.Message.Headers?.TryGetLastBytes("traceparent", out var traceparent) == true ? Encoding.UTF8.GetString(traceparent) : null));
        await using var shop = broker.PublishOnly.With(spec => spec.Use(kafka));

        await shop.Given()
            .When(CheckOut(cartId))
            .Then([ExpectPublishedIn(kafka.Published, new OrderPlaced(cartId))], ct);
    }

    [Fact]
    public async Task StartingTheConsumingPlugin_TracesItsWaitForThePartitions()
    {
        var stopped = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Ogooreck.Kafka",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = stopped.Enqueue
        };
        ActivitySource.AddActivityListener(listener);
        var topic = await broker.NewTopic();
        await using var kafka = KafkaPlugin.Consuming(() => Task.FromResult(broker.BootstrapServers), [topic]);
        await using var shop = broker.PublishOnly.With(spec => spec.Use(kafka));

        await shop.Given().When(GetCart(cartId)).Then([ExpectResponse(OK)], ct);

        var waiting = Assert.Single(stopped, span => span.DisplayName == "Kafka wait for the consumer's partitions" &&
                                                     span.Events.Any(happened => happened.Name.Contains(topic)));
        Assert.Equal(["the consumer started polling", $"assigned partitions: {topic} [0], {topic} [1], {topic} [2]"],
            waiting.Events.Select(happened => happened.Name));
    }

    [Fact]
    public async Task StartingTheConsumingPluginBeforeItsTopicExists_StartsOnceTheTopicIsCreated()
    {
        var topic = $"shop-events-{Guid.NewGuid()}";
        await using var kafka = KafkaPlugin.Consuming(() => Task.FromResult(broker.BootstrapServers), [topic]);
        await using var shop = broker.PublishOnly.With(spec => spec.Use(kafka));

        var then = shop.Given().When(GetCart(cartId)).Then([ExpectResponse(OK)], ct);
        await Task.Delay(TimeSpan.FromSeconds(1), ct);
        await broker.NewTopic(topic);
        await then;

        Assert.True(await broker.HasConsumerOf(topic));
    }

    [Fact]
    public async Task StartingTheConsumingPluginRightAfterItsTopicIsCreated_StartsOnceThePartitionsAnswer()
    {
        var topic = await broker.NewTopic(partitions: 100);
        await using var kafka = KafkaPlugin.Consuming(() => Task.FromResult(broker.BootstrapServers), [topic]);
        await using var shop = broker.PublishOnly.With(spec => spec.Use(kafka));

        await shop.Given().When(GetCart(cartId)).Then([ExpectResponse(OK)], ct);

        Assert.True(await broker.HasConsumerOf(topic));
    }

    [Fact]
    public async Task DisposingTheConsumingPlugin_StopsItsConsumer()
    {
        var topic = await broker.NewTopic();
        var kafka = KafkaPlugin.Consuming(() => Task.FromResult(broker.BootstrapServers), [topic]);
        await using var shop = broker.PublishOnly.With(spec => spec.Use(kafka));
        await shop.Given().When(GetCart(cartId)).Then([ExpectResponse(OK)], ct);
        Assert.True(await broker.HasConsumerOf(topic));

        await kafka.DisposeAsync();

        Assert.False(await broker.HasConsumerOf(topic));
    }
}

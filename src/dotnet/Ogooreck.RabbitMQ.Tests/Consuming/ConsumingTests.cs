using System.Text;
using System.Text.Json;
using Ogooreck.API;
using Ogooreck.Assertions;
using Ogooreck.RabbitMQ.Tests.Fixtures;
using Ogooreck.Sample.RabbitMQ.Events;
using RabbitMQ.Client;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.API.ApiSpecification;
using static Ogooreck.RabbitMQ.Tests.Fixtures.ShopRequests;

namespace Ogooreck.RabbitMQ.Tests.Consuming;

public class ConsumingTests(RabbitMQBroker broker)
{
    private readonly Guid cartId = Guid.NewGuid();
    private readonly CancellationToken ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task ConsumingTheExchange_RecordsPublishedMessagesWithoutDecorating()
    {
        var exchange = broker.App.Queues.Exchange;
        await using var rabbit = RabbitMQPlugin.Consuming(broker.ConnectionString, exchange)
            .MessageTypes(typeof(CartConfirmed), typeof(OrderPlaced), typeof(ShipOrder));
        await using var shop = broker.App.With(spec => spec.Use(rabbit));

        await shop.Given()
            .When(CheckOut(cartId))
            .Then([
                ExpectResponse(Accepted),
                ExpectPublishedIn(rabbit.Published, new CartConfirmed(cartId), new OrderPlaced(cartId), new ShipOrder(cartId))
            ], ct);
    }

    [Fact]
    public async Task ConsumingWithReaderOptions_ReadsMessagesWithThem()
    {
        var exchange = broker.App.Queues.Exchange;
        await using var rabbit = RabbitMQPlugin.Consuming(() => Task.FromResult(broker.ConnectionString), exchange)
            .MessageTypes(name => new[] { typeof(CartConfirmed), typeof(OrderPlaced), typeof(ShipOrder) }.FirstOrDefault(type => type.FullName == name))
            .Headers(new MessageHeaders())
            .Json(JsonSerializerOptions.Web);
        await using var shop = broker.App.With(spec => spec.Use(rabbit));

        await shop.Given()
            .When(CheckOut(cartId))
            .Then([ExpectPublishedIn(rabbit.Published, new CartConfirmed(cartId), new OrderPlaced(cartId))], ct);
    }

    [Fact]
    public async Task ConsumingWithCustomRead_ReadsMessagesWithIt()
    {
        var exchange = broker.App.Queues.Exchange;
        await using var rabbit = RabbitMQPlugin.Consuming(broker.ConnectionString, exchange)
            .Read(message =>
            {
                var traceparent = message.Properties.Headers?.TryGetValue("traceparent", out var raw) == true && raw is byte[] bytes
                    ? Encoding.UTF8.GetString(bytes)
                    : null;
                return new Observed(message.RoutingKey, traceparent);
            });
        await using var shop = broker.App.With(spec => spec.Use(rabbit));

        await shop.Given()
            .When(CheckOut(cartId))
            .Then([ExpectPublishedIn(rabbit.Published, nameof(CartConfirmed), nameof(OrderPlaced), nameof(ShipOrder))], ct);
    }

    [Fact]
    public async Task ConsumingWithQuietFor_AllowsExpectNothingPublishedAndUnorderedChecks()
    {
        var exchange = broker.App.Queues.Exchange;
        await using var rabbit = RabbitMQPlugin.Consuming(broker.ConnectionString, exchange)
            .MessageTypes(typeof(CartConfirmed), typeof(OrderPlaced), typeof(ShipOrder))
            .QuietFor(TimeSpan.FromMilliseconds(100));
        await using var shop = broker.App.With(spec => spec.Use(rabbit));

        await shop.Given()
            .When(GetOrder(cartId))
            .Then([ExpectNothingPublishedIn(rabbit.Published)], ct);

        await shop.Given()
            .When(CheckOut(cartId))
            .Then([
                ExpectPublishedInAnyOrderIn(rabbit.Published,
                    new ShipOrder(cartId), new OrderPlaced(cartId), new CartConfirmed(cartId))
            ], ct);
    }

    [Fact]
    public async Task ConsumingWithWaitingForQueues_WaitsUntilQueuesAreEmpty()
    {
        var exchange = broker.App.Queues.Exchange;
        await using var rabbit = RabbitMQPlugin.Consuming(broker.ConnectionString, exchange)
            .MessageTypes(typeof(CartConfirmed), typeof(OrderPlaced), typeof(ShipOrder))
            .WaitingForQueues(broker.App.Queues.ShippingQueue)
            .QuietFor(TimeSpan.FromMilliseconds(100));
        await using var shop = broker.App.With(spec => spec.Use(rabbit));

        await shop.Given()
            .When(CheckOut(cartId))
            .Then([
                ExpectPublishedInAnyOrderIn(rabbit.Published,
                    new ShipOrder(cartId), new OrderPlaced(cartId), new CartConfirmed(cartId))
            ], ct);
    }

    [Fact]
    public async Task ConsumingWithWaitingForAQueueWithReadyMessages_FailsAtDeadlineReportingTheCount()
    {
        var stuckQueue = $"stuck-{Guid.NewGuid()}";
        await using var connection = await new ConnectionFactory { Uri = new Uri(broker.ConnectionString) }.CreateConnectionAsync(ct);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: ct);
        await channel.QueueDeclareAsync(stuckQueue, durable: true, exclusive: false, autoDelete: false, cancellationToken: ct);
        try
        {
            await channel.BasicPublishAsync(string.Empty, stuckQueue, "{}"u8.ToArray(), ct);

            await using var rabbit = RabbitMQPlugin.Consuming(broker.ConnectionString, broker.App.Queues.Exchange)
                .QuietFor(TimeSpan.FromMilliseconds(50))
                .WaitingForQueues(stuckQueue);
            await using var shop = broker.App.With(spec => spec.Deadline(TimeSpan.FromMilliseconds(400)).Use(rabbit));

            var error = await Assert.ThrowsAsync<AssertionException>(() =>
                shop.Given().When(GetOrder(cartId)).Then([], ct));

            Assert.Contains($"RabbitMQ queue {stuckQueue}: 1 ready messages.", error.Message);
        }
        finally
        {
            await channel.QueueDeleteAsync(stuckQueue, cancellationToken: ct);
        }
    }

    [Fact]
    public async Task DisposingAnUnusedConsumingPlugin_Succeeds()
    {
        await using var rabbit = RabbitMQPlugin.Consuming(broker.ConnectionString, "unused");
        Assert.NotNull(rabbit.Published);
    }
}

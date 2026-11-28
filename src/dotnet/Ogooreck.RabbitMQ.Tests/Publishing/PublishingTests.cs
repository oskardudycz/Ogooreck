using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Ogooreck.API;
using Ogooreck.RabbitMQ.Tests.Fixtures;
using Ogooreck.Sample.RabbitMQ.Core;
using Ogooreck.Sample.RabbitMQ.Events;
using Xunit;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.RabbitMQ.Tests.Publishing;

public class PublishingTests(RabbitMQBroker broker)
{
    private readonly CancellationToken ct = TestContext.Current.CancellationToken;

    #region RabbitMQPublisherOverride

    [Fact]
    public async Task CustomPublisher_UsesTheAppsExchangeAndShippingStillCatchesUp()
    {
        var id = Guid.NewGuid();
        await using var api = broker.App.With(spec => spec
            .PublishingWith<EventPublisher>(async (publisher, request, _) =>
            {
                foreach (var message in request.Messages)
                    await publisher.Publish(message, request.Traceparent);
            }));

        await api.Given(Publish(new OrderPlaced(id)))
            .When(Fixtures.ShopRequests.GetOrder(id))
            .Then([
                ExpectResponse(System.Net.HttpStatusCode.OK,
                    Body(new { status = "Shipped" })),
                ExpectNothingPublished()
            ], ct);
    }

    #endregion

    [Fact]
    public async Task PublishStep_WithAMessagePublisherRegisteredInTheApp_PublishesThroughIt_AndStillRecords()
    {
        var id = Guid.NewGuid();
        var published = new List<PublishRequest>();
        var app = AppSettings.Own() with { ShipOrders = false };
        await using var api = new RabbitMQApi(broker, app, Messaging.RabbitMQ.PublishingTo(app.Queues.Exchange));
        api.Use(new ShopPublisherPlugin(published));

        await api.Given()
            .When(Publish(new OrderPlaced(id)))
            .Then([ExpectPublished(new OrderPlaced(id))], ct);

        Assert.Equal([new OrderPlaced(id)], Assert.Single(published).Messages);
    }

    [Fact]
    public async Task PublishingWith_TheRabbitMQPublisher_PublishesToTheExchangeTheCallbackNames()
    {
        var app = AppSettings.Own() with { ShipOrders = false };
        var plugin = RabbitMQPlugin.Decorating().PublishingTo(app.Queues.Exchange)
            .Read(recorded => new Observed(recorded.Exchange, (string?)recorded.Properties.Headers!["traceparent"]));
        await using var shop = new RabbitMQApi(broker, app, plugin);
        await using var api = shop.With(spec => spec.PublishingWith<IRabbitMQPublisher>((rabbit, request, token) =>
            rabbit.PublishToExchange("amq.fanout", request, token)));

        await api.Given()
            .When(Publish(new OrderPlaced(Guid.NewGuid())))
            .Then([ExpectPublishedIn(plugin.Published, "amq.fanout")], ct);
    }

    [Fact]
    public async Task Publishing_WritesTheRoutingHeadersAndJsonThePluginReads()
    {
        var id = Guid.NewGuid();
        var otherId = Guid.NewGuid();
        var names = new MessageHeaders
        {
            MessageType = "type",
            MessageId = "id",
            CorrelationId = "correlation",
            Traceparent = "trace"
        };
        var json = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
        var plugin = Messaging.RabbitMQ
            .PublishingTo(broker.App.Queues.Exchange, _ => "setup-only")
            .Headers(names).Json(json).MessageTypes(typeof(OrderPlaced));
        await using var api = broker.App.With(spec => spec.Use(plugin));

        await api.Given()
            .When(Publish(new OrderPlaced(id), new OrderPlaced(otherId)))
            .Then([ExpectPublishedIn(plugin.Published, new OrderPlaced(id), new OrderPlaced(otherId))], ct);
    }

    private sealed class ShopPublisherPlugin(List<PublishRequest> published): ISpecificationPlugin
    {
        public void Register(SpecificationPluginRegistration registration) =>
            registration.Services(services => services.AddScoped<IMessagePublisher>(provider =>
                new ShopPublisher(provider.GetRequiredService<EventPublisher>(), published)));
    }

    private sealed class ShopPublisher(EventPublisher publisher, List<PublishRequest> published): IMessagePublisher
    {
        public async Task Publish(PublishRequest request, CancellationToken ct)
        {
            published.Add(request);
            foreach (var message in request.Messages)
                await publisher.Publish(message, request.Traceparent);
        }
    }
}

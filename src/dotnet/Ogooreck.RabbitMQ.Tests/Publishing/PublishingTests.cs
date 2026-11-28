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
    public async Task Publishing_UsesCustomRoutingHeadersAndJsonAndPreservesLaterPluginOptions()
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
            .PublishingTo(broker.App.Queues.Exchange, _ => "setup-only", json, names)
            .Headers(names).Json(json).MessageTypes(typeof(OrderPlaced));
        await using var api = broker.App.With(spec => spec.Use(plugin));

        await api.Given()
            .When(Publish(new OrderPlaced(id), new OrderPlaced(otherId)))
            .Then([ExpectPublishedIn(plugin.Published, new OrderPlaced(id), new OrderPlaced(otherId))], ct);
    }

    [Fact]
    public async Task Publishing_InheritsTheAppsJsonOptions()
    {
        var id = Guid.NewGuid();
        var json = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
        var app = AppSettings.Own() with { ShipOrders = false };
        var plugin = Messaging.RabbitMQ
            .PublishingTo(app.Queues.Exchange, _ => "setup-only")
            .Json(json);
        await using var api = new RabbitMQApi(broker, app, plugin);
        api.Use(new JsonOptionsPlugin());

        await api.Given()
            .When(Publish(new OrderPlaced(id)))
            .Then([ExpectPublishedIn(plugin.Published, new OrderPlaced(id))], ct);
    }

    private sealed class JsonOptionsPlugin: ISpecificationPlugin
    {
        public void Register(SpecificationPluginRegistration registration) =>
            registration.Services(services => services.ConfigureHttpJsonOptions(options =>
                options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower));
    }
}

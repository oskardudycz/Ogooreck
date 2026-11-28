using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Ogooreck.API;
using Ogooreck.Kafka;
using Ogooreck.Kafka.Tests.Fixtures;
using Ogooreck.Sample.Kafka.Core;
using Ogooreck.Sample.Kafka.Events;
using Xunit;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Kafka.Tests.Publishing;

public class PublishingTests(KafkaBroker broker)
{
    private readonly CancellationToken ct = TestContext.Current.CancellationToken;

    #region KafkaPublisherOverride

    [Fact]
    public async Task CustomPublisher_UsesTheAppsTopicAndShippingStillCatchesUp()
    {
        var id = Guid.NewGuid();
        await using var api = broker.App.With(spec => spec
            .PublishingWith<EventPublisher>(async (publisher, request, _) =>
            {
                foreach (var message in request.Messages)
                    await publisher.Publish(id.ToString(), message,
                        request.Traceparent);
            }));

        await api.Given(Publish(new OrderPlaced(id)))
            .When(Fixtures.ShopRequests.GetCart(id))
            .Then([
                ExpectResponse(System.Net.HttpStatusCode.OK,
                    Body(new { cartId = id, shipped = true })),
                ExpectNothingPublished()
            ], ct);
    }

    #endregion

    [Fact]
    public async Task PublishStep_WithAMessagePublisherRegisteredInTheApp_PublishesThroughIt_AndStillRecords()
    {
        var id = Guid.NewGuid();
        var published = new List<PublishRequest>();
        await using var api = new KafkaApi(broker, AppSettings.WithoutShipping(),
            Messaging.Kafka.PublishingTo(KafkaOptions.DefaultTopic), new ShopPublisherPlugin(published));

        await api.Given()
            .When(Publish(new OrderPlaced(id)))
            .Then([ExpectPublished(new OrderPlaced(id))], ct);

        Assert.Equal([new OrderPlaced(id)], Assert.Single(published).Messages);
    }

    #region KafkaPublishToTopic

    [Fact]
    public async Task PublishToTopic_ProducesToTheTopicItNames()
    {
        var plugin = KafkaPlugin.Decorating()
            .PublishingTo(AppSettings.SharedTopic)
            .Read(recorded => new Observed(recorded.Topic,
                Encoding.UTF8.GetString(
                    recorded.Message.Headers.GetLastBytes("traceparent"))));
        await using var app = new KafkaApi(broker,
            AppSettings.WithoutShipping(), plugin);
        await using var api = app.With(spec => spec
            .PublishingWith<IKafkaPublisher>((kafka, request, token) =>
                kafka.PublishToTopic(KafkaOptions.DefaultTopic,
                    request, token)));

        await api.Given()
            .When(Publish(new OrderPlaced(Guid.NewGuid())))
            .Then([
                ExpectPublishedIn(plugin.Published,
                    KafkaOptions.DefaultTopic)
            ], ct);
    }

    #endregion

    [Fact]
    public async Task Publishing_WritesTheHeadersAndJsonThePluginReads()
    {
        var id = Guid.NewGuid();
        var names = new MessageHeaders
        {
            MessageType = "type",
            MessageId = "id",
            CorrelationId = "correlation",
            Traceparent = "trace"
        };
        var json = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
        var plugin = Messaging.Kafka
            .PublishingTo(KafkaOptions.DefaultTopic, _ => id.ToString())
            .Headers(names).Json(json).MessageTypes(typeof(OrderPlaced), typeof(OrderPaid));
        await using var api = broker.PublishOnly.With(spec => spec.Use(plugin));

        await api.Given()
            .When(Publish(new OrderPlaced(id), new OrderPaid(id)))
            .Then([ExpectPublishedIn(plugin.Published, new OrderPlaced(id), new OrderPaid(id))], ct);
    }

    [Fact]
    public async Task Publishing_EncodesJsonBytesWithThePluginsOptions()
    {
        var id = Guid.NewGuid();
        var json = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
        var plugin = KafkaPlugin.Decorating<string, byte[]>()
            .PublishingTo(KafkaOptions.DefaultTopic)
            .Json(json).MessageTypes(typeof(OrderPlaced));
        await using var api = new KafkaApi(broker, AppSettings.WithoutShipping(), new ExtraProducerPlugin<byte[]>(broker),
            plugin);

        await api.Given()
            .When(Publish(new OrderPlaced(id)))
            .Then([ExpectPublishedIn(plugin.Published, new OrderPlaced(id))], ct);
    }

    [Fact]
    public async Task Publishing_CanUseTheAppsOwnValueFormat()
    {
        var plugin = KafkaPlugin.Decorating<string, int>()
            .PublishingTo(KafkaOptions.DefaultTopic, _ => "cart", message => ((string)message).Length)
            .Read(recorded => new Observed(recorded.Message.Value,
                Encoding.UTF8.GetString(recorded.Message.Headers.GetLastBytes("traceparent"))));
        await using var api = new KafkaApi(broker, AppSettings.WithoutShipping(), new ExtraProducerPlugin<int>(broker), plugin);

        await api.Given()
            .When(Publish("hello"))
            .Then([ExpectPublishedIn(plugin.Published, 5)], ct);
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
                await publisher.Publish(Guid.NewGuid().ToString(), message, request.Traceparent);
        }
    }
}

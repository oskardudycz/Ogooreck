using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Ogooreck.API;
using Ogooreck.Kafka;
using Ogooreck.Kafka.Tests.Decorating;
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
    public async Task Publishing_UsesCustomHeadersAndJsonAndPreservesLaterPluginOptions()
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
            .PublishingTo(Sample.Kafka.Core.KafkaOptions.DefaultTopic, _ => id.ToString(), json, names)
            .Headers(names).Json(json).MessageTypes(typeof(OrderPlaced), typeof(OrderPaid));
        await using var api = broker.PublishOnly.With(spec => spec.Use(plugin));

        await api.Given()
            .When(Publish(new OrderPlaced(id), new OrderPaid(id)))
            .Then([ExpectPublishedIn(plugin.Published, new OrderPlaced(id), new OrderPaid(id))], ct);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Publishing_InheritsTheAppsJsonOptionsUnlessTheSpecificationOverridesThem(bool overridden)
    {
        var id = Guid.NewGuid();
        var json = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
        var plugin = Messaging.Kafka
            .PublishingTo(Sample.Kafka.Core.KafkaOptions.DefaultTopic, _ => id.ToString())
            .Json(json);
        await using var api = new KafkaApi(broker, AppSettings.WithoutShipping(), plugin,
            new JsonOptionsPlugin(overridden ? JsonNamingPolicy.CamelCase : JsonNamingPolicy.SnakeCaseLower));
        if (overridden)
            api.Json(json);

        await api.Given()
            .When(Publish(new OrderPlaced(id)))
            .Then([ExpectPublishedIn(plugin.Published, new OrderPlaced(id))], ct);
    }

    [Fact]
    public async Task Publishing_EncodesJsonBytesWithTheAppsOptions()
    {
        var id = Guid.NewGuid();
        var json = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
        var plugin = KafkaPlugin.Decorating<string, byte[]>()
            .PublishingTo(Sample.Kafka.Core.KafkaOptions.DefaultTopic)
            .Json(json).MessageTypes(typeof(OrderPlaced));
        await using var api = new KafkaApi(broker, AppSettings.WithoutShipping(), new ExtraProducerPlugin<byte[]>(broker),
            plugin, new JsonOptionsPlugin(JsonNamingPolicy.SnakeCaseLower));

        await api.Given()
            .When(Publish(new OrderPlaced(id)))
            .Then([ExpectPublishedIn(plugin.Published, new OrderPlaced(id))], ct);
    }

    [Fact]
    public async Task Publishing_CanUseTheAppsOwnValueFormat()
    {
        var plugin = KafkaPlugin.Decorating<string, int>()
            .PublishingTo(Sample.Kafka.Core.KafkaOptions.DefaultTopic, _ => "cart", message => ((string)message).Length)
            .Read(recorded => new Observed(recorded.Message.Value,
                Encoding.UTF8.GetString(recorded.Message.Headers.GetLastBytes("traceparent"))));
        await using var api = new KafkaApi(broker, AppSettings.WithoutShipping(), new ExtraProducerPlugin<int>(broker), plugin);

        await api.Given()
            .When(Publish("hello"))
            .Then([ExpectPublishedIn(plugin.Published, 5)], ct);
    }

    private sealed class JsonOptionsPlugin(JsonNamingPolicy naming): ISpecificationPlugin
    {
        public void Register(SpecificationPluginRegistration registration) =>
            registration.Services(services => services.ConfigureHttpJsonOptions(options =>
                options.SerializerOptions.PropertyNamingPolicy = naming));
    }
}

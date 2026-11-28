using System.Text.Json;
using Ogooreck.API;
using RabbitMQ.Client;

namespace Ogooreck.RabbitMQ;

internal sealed class RabbitMQPublisher(IConnection connection, RabbitMQPublishing publishing, PluginSettings settings)
    : IRabbitMQPublisher
{
    public Task Publish(PublishRequest request, CancellationToken ct) =>
        PublishToExchange(publishing.Exchange, request, ct);

    public async Task PublishToExchange(string exchange, PublishRequest request, CancellationToken ct)
    {
        var names = settings.Headers;
        await using var channel = await connection.CreateChannelAsync(new CreateChannelOptions(true, true), ct);
        foreach (var message in request.Messages)
        {
            var id = Guid.NewGuid().ToString();
            await channel.BasicPublishAsync(new CachedString(exchange), new CachedString(publishing.RoutingKey(message)),
                false,
                new BasicProperties
                {
                    ContentType = "application/json",
                    Headers = new Dictionary<string, object?>
                    {
                        [names.MessageType] = message.GetType().FullName,
                        [names.MessageId] = id,
                        [names.CorrelationId] = id,
                        [names.Traceparent] = request.Traceparent
                    }
                }, JsonSerializer.SerializeToUtf8Bytes(message, message.GetType(), settings.Json), ct);
        }
    }
}

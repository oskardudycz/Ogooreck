using System.Text.Json;
using Ogooreck.API;
using RabbitMQ.Client;

namespace Ogooreck.RabbitMQ;

public sealed partial class RabbitMQPlugin
{
    /// <summary>Configures <c>Publish(...)</c> steps to publish JSON messages through the app's connection to an existing exchange.</summary>
    /// <remarks>Routing keys default to the message type's name, with the app's JSON options and the recommended headers. Supply routing, JSON or header overrides when needed. Each message carries the step's trace context and its own message and correlation id.</remarks>
    /// <example>
    /// <code>
    /// Messaging.RabbitMQ.PublishingTo("shop")
    /// </code>
    /// </example>
    public RabbitMQPlugin PublishingTo(string exchange, Func<object, string>? routingKey = null,
        JsonSerializerOptions? json = null, MessageHeaders? headers = null)
    {
        var route = routingKey ?? (message => message.GetType().Name);
        var names = headers ?? new MessageHeaders();
        return With(settings with
        {
            Publishing = async (connection, request, appJson, ct) =>
            {
                await using var channel = await connection.CreateChannelAsync(new CreateChannelOptions(true, true), ct);
                foreach (var message in request.Messages)
                {
                    var id = Guid.NewGuid().ToString();
                    await channel.BasicPublishAsync(new CachedString(exchange), new CachedString(route(message)), false,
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
                        }, JsonSerializer.SerializeToUtf8Bytes(message, message.GetType(), json ?? appJson), ct);
                }
            }
        });
    }
}

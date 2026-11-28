using Ogooreck.API;

namespace Ogooreck.RabbitMQ;

public sealed partial class RabbitMQPlugin
{
    /// <summary>Configures <c>Publish(...)</c> steps to publish JSON messages through the app's connection to an existing exchange.</summary>
    /// <remarks>
    /// Routing keys default to the message type's name. Messages use the plugin's <see cref="Headers"/> names and <see cref="Json"/> options, so the plugin reads back what it publishes.
    /// Each message carries the step's trace context and its own message and correlation id.
    /// An <see cref="IMessagePublisher"/> registered in the app's services publishes instead, and the plugin still records what it sends.
    /// </remarks>
    /// <example>
    /// <code>
    /// Messaging.RabbitMQ.PublishingTo("shop")
    /// </code>
    /// </example>
    public RabbitMQPlugin PublishingTo(string exchange, Func<object, string>? routingKey = null) =>
        With(settings with
        {
            Publishing = new RabbitMQPublishing(exchange, routingKey ?? (message => message.GetType().Name))
        });
}

using Ogooreck.API;

namespace Ogooreck.RabbitMQ;

/// <summary>
/// The RabbitMQ plugin's publisher in the app's services, for a test that publishes to another exchange than the one given to <c>PublishingTo(exchange)</c>.
/// It publishes through the app's connection with the routing key, headers and JSON of the plugin in the app's setup, and <see cref="IMessagePublisher.Publish"/> publishes to that plugin's exchange.
/// </summary>
/// <example>
/// <code>
/// shop.With(spec =&gt; spec.PublishingWith&lt;IRabbitMQPublisher&gt;((rabbit, request, token) =&gt;
///     rabbit.PublishToExchange("amq.fanout", request, token)))
/// </code>
/// </example>
public interface IRabbitMQPublisher: IMessagePublisher
{
    /// <summary>Publishes the whole batch in order to the exchange with publisher confirms, carrying the step's trace context. The exchange must already exist.</summary>
    /// <example>
    /// <code>
    /// rabbit.PublishToExchange("amq.fanout", request, token)
    /// </code>
    /// </example>
    public Task PublishToExchange(string exchange, PublishRequest request, CancellationToken ct);
}

namespace Ogooreck.API;

/// <summary>Puts the messages of a <c>Publish</c> step on the bus. The Wolverine, Kafka and RabbitMQ plugins register their own publisher in the app's services; register yours there to publish your way and keep the plugin's recording and catch-up.</summary>
/// <example>
/// <code>
/// services.AddScoped&lt;IMessagePublisher&gt;(_ =&gt; new AppPublisher(seen, disposed))
/// </code>
/// </example>
public interface IMessagePublisher
{
    /// <summary>Publishes the whole batch in order and returns once the bus has taken it. Carry <see cref="PublishRequest.Traceparent"/> into the messages so recording and causation can tell which step sent them.</summary>
    /// <example>
    /// <code>
    /// For&lt;Program&gt;().PublishingWith&lt;IMessagePublisher&gt;()
    /// </code>
    /// </example>
    public Task Publish(PublishRequest request, CancellationToken ct);
}

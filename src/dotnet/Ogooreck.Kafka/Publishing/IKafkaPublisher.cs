using Ogooreck.API;

namespace Ogooreck.Kafka;

/// <summary>
/// The Kafka plugin's publisher in the app's services, for a test that publishes to another topic than the one given to <c>PublishingTo(topic)</c>.
/// It produces through the app's producer with the key, value, headers and JSON of the plugin in the app's setup, and <see cref="IMessagePublisher.Publish"/> produces to that plugin's topic.
/// </summary>
/// <example>
/// <code>
/// app.With(spec =&gt; spec
///     .PublishingWith&lt;IKafkaPublisher&gt;((kafka, request, token) =&gt;
///         kafka.PublishToTopic(KafkaOptions.DefaultTopic,
///             request, token)))
/// </code>
/// </example>
public interface IKafkaPublisher: IMessagePublisher
{
    /// <summary>Produces the whole batch in order to the topic, carrying the step's trace context. The topic must already exist.</summary>
    /// <example>
    /// <code>
    /// kafka.PublishToTopic(KafkaOptions.DefaultTopic, request, token)
    /// </code>
    /// </example>
    public Task PublishToTopic(string topic, PublishRequest request, CancellationToken ct);
}

using System.Text.Json;
using Ogooreck.API;

namespace Ogooreck.Kafka;

public sealed partial class KafkaPlugin<TKey, TValue>
{
    /// <summary>Configures <c>Publish(...)</c> steps to produce to a topic through the app's producer, with your key and value functions and the step's trace context.</summary>
    /// <remarks>
    /// The topic must already exist. Headers use the plugin's <see cref="Headers"/> names, so the plugin reads back what it publishes. Each message gets its own message and correlation id.
    /// An <see cref="IMessagePublisher"/> registered in the app's services publishes instead, and the plugin still records what it sends.
    /// </remarks>
    /// <example>
    /// <code>
    /// KafkaPlugin.Decorating&lt;string, int&gt;().PublishingTo(KafkaOptions.DefaultTopic, _ =&gt; "cart", message =&gt; ((string)message).Length)
    /// </code>
    /// </example>
    public KafkaPlugin<TKey, TValue> PublishingTo(string topic, Func<object, TKey> key, Func<object, TValue> value) =>
        PublishingTo(topic, key, (message, _) => value(message));

    internal KafkaPlugin<TKey, TValue> PublishingTo(string topic, Func<object, TKey> key,
        Func<object, JsonSerializerOptions, TValue> value) =>
        With(publishing: new KafkaPublishing<TKey, TValue>(topic, key, value));
}

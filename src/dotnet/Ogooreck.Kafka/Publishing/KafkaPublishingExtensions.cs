using System.Text.Json;

namespace Ogooreck.Kafka;

/// <summary>Configures publishing of JSON messages through an app's string-keyed Kafka producer.</summary>
public static class KafkaPublishingExtensions
{
    /// <summary>Configures <c>Publish(...)</c> steps to publish JSON to a topic without a message key, with the plugin's <c>Json(...)</c> options.</summary>
    /// <example>
    /// <code>
    /// Messaging.Kafka.PublishingTo(Topic)
    /// </code>
    /// </example>
    public static KafkaPlugin<string, string> PublishingTo(this KafkaPlugin<string, string> plugin, string topic) =>
        plugin.PublishingTo(topic, _ => null!);

    /// <summary>Configures <c>Publish(...)</c> steps with a topic and message key. Values are JSON with the plugin's <c>Json(...)</c> options.</summary>
    /// <example>
    /// <code>
    /// Messaging.Kafka.PublishingTo(KafkaOptions.DefaultTopic, _ =&gt; id.ToString())
    /// </code>
    /// </example>
    public static KafkaPlugin<string, string> PublishingTo(this KafkaPlugin<string, string> plugin, string topic,
        Func<object, string> key) =>
        plugin.PublishingTo(topic, key,
            (message, options) => JsonSerializer.Serialize(message, message.GetType(), options));

    /// <summary>Configures <c>Publish(...)</c> steps to produce UTF-8 JSON bytes with a message key and the plugin's <c>Json(...)</c> options.</summary>
    /// <example>
    /// <code>
    /// KafkaPlugin.Decorating&lt;string, byte[]&gt;().PublishingTo(KafkaOptions.DefaultTopic, _ =&gt; id.ToString())
    /// </code>
    /// </example>
    public static KafkaPlugin<string, byte[]> PublishingTo(this KafkaPlugin<string, byte[]> plugin, string topic,
        Func<object, string> key) =>
        plugin.PublishingTo(topic, key,
            (message, options) => JsonSerializer.SerializeToUtf8Bytes(message, message.GetType(), options));

    /// <summary>Configures <c>Publish(...)</c> steps to publish UTF-8 JSON bytes without a message key, with the plugin's <c>Json(...)</c> options.</summary>
    /// <example>
    /// <code>
    /// KafkaPlugin.Decorating&lt;string, byte[]&gt;().PublishingTo(KafkaOptions.DefaultTopic)
    /// </code>
    /// </example>
    public static KafkaPlugin<string, byte[]> PublishingTo(this KafkaPlugin<string, byte[]> plugin, string topic) =>
        plugin.PublishingTo(topic, _ => null!);
}

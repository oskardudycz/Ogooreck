using System.Text.Json;
using Ogooreck.API;

namespace Ogooreck.Kafka;

/// <summary>Configures publishing of JSON messages through an app's string-keyed Kafka producer.</summary>
public static class KafkaPublishingExtensions
{
    /// <summary>Configures <c>Publish(...)</c> steps to publish JSON to a topic without a message key, inheriting the app's JSON options.</summary>
    /// <example>
    /// <code>
    /// Messaging.Kafka.PublishingTo("shop")
    /// </code>
    /// </example>
    public static KafkaPlugin<string, string> PublishingTo(this KafkaPlugin<string, string> plugin, string topic,
        JsonSerializerOptions? json = null, MessageHeaders? headers = null) =>
        plugin.PublishingTo(topic, _ => null!, json, headers);

    /// <summary>Configures <c>Publish(...)</c> steps with a topic and message key. Values inherit the app's JSON options unless <paramref name="json"/> overrides them.</summary>
    /// <example>
    /// <code>
    /// Messaging.Kafka.PublishingTo("shop", message =&gt; ((OrderPlaced)message).CartId.ToString())
    /// </code>
    /// </example>
    public static KafkaPlugin<string, string> PublishingTo(this KafkaPlugin<string, string> plugin, string topic,
        Func<object, string> key, JsonSerializerOptions? json = null, MessageHeaders? headers = null) =>
        plugin.PublishingTo(topic, key,
            (message, options) => JsonSerializer.Serialize(message, message.GetType(), options), json, headers);

    /// <summary>Configures <c>Publish(...)</c> steps to produce UTF-8 JSON bytes, inheriting the app's JSON options unless <paramref name="json"/> overrides them.</summary>
    /// <example>
    /// <code>
    /// KafkaPlugin.Decorating&lt;string, byte[]&gt;().PublishingTo("shop", message =&gt; "cart")
    /// </code>
    /// </example>
    public static KafkaPlugin<string, byte[]> PublishingTo(this KafkaPlugin<string, byte[]> plugin, string topic,
        Func<object, string> key, JsonSerializerOptions? json = null, MessageHeaders? headers = null) =>
        plugin.PublishingTo(topic, key,
            (message, options) => JsonSerializer.SerializeToUtf8Bytes(message, message.GetType(), options), json, headers);

    /// <summary>Configures <c>Publish(...)</c> steps to publish UTF-8 JSON bytes without a message key, inheriting the app's JSON options.</summary>
    /// <example>
    /// <code>
    /// KafkaPlugin.Decorating&lt;string, byte[]&gt;().PublishingTo("shop")
    /// </code>
    /// </example>
    public static KafkaPlugin<string, byte[]> PublishingTo(this KafkaPlugin<string, byte[]> plugin, string topic,
        JsonSerializerOptions? json = null, MessageHeaders? headers = null) =>
        plugin.PublishingTo(topic, _ => null!, json, headers);
}

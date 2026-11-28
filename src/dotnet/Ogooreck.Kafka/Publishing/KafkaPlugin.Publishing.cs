using System.Text;
using System.Text.Json;
using Confluent.Kafka;
using Ogooreck.API;

namespace Ogooreck.Kafka;

public sealed partial class KafkaPlugin<TKey, TValue>
{
    /// <summary>Configures <c>Publish(...)</c> steps to produce to a topic through the app's producer, with your key and value functions and the step's trace context.</summary>
    /// <remarks>The topic must already exist. Headers use the recommended names unless <paramref name="headers"/> supplies the app's names. Each message gets its own message and correlation id.</remarks>
    /// <example>
    /// <code>
    /// KafkaPlugin.Decorating&lt;string, int&gt;().PublishingTo("shop", _ =&gt; "cart", message =&gt; ((string)message).Length)
    /// </code>
    /// </example>
    public KafkaPlugin<TKey, TValue> PublishingTo(string topic, Func<object, TKey> key, Func<object, TValue> value,
        MessageHeaders? headers = null) =>
        PublishingTo(topic, key, (message, _) => value(message), null, headers);

    internal KafkaPlugin<TKey, TValue> PublishingTo(string topic, Func<object, TKey> key,
        Func<object, JsonSerializerOptions, TValue> value, JsonSerializerOptions? json, MessageHeaders? headers)
    {
        var names = headers ?? new MessageHeaders();
        return With(publishing: async (producer, request, appJson, ct) =>
        {
            foreach (var message in request.Messages)
            {
                var id = Guid.NewGuid().ToString();
                await producer.ProduceAsync(topic, new Message<TKey, TValue>
                {
                    Key = key(message),
                    Value = value(message, json ?? appJson),
                    Headers = new Headers
                    {
                        { names.MessageType, Encoding.UTF8.GetBytes(message.GetType().FullName!) },
                        { names.MessageId, Encoding.UTF8.GetBytes(id) },
                        { names.CorrelationId, Encoding.UTF8.GetBytes(id) },
                        { names.Traceparent, Encoding.UTF8.GetBytes(request.Traceparent) }
                    }
                }, ct);
            }
        });
    }
}

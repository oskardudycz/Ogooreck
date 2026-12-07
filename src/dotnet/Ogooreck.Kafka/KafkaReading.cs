using System.Text;
using System.Text.Json;
using Confluent.Kafka;
using Ogooreck.API;

namespace Ogooreck.Kafka;

internal sealed record KafkaReading<TKey, TValue>(
    MessageReader Reader,
    MessageHeaders Headers,
    JsonSerializerOptions Json,
    Func<KafkaMessage<TKey, TValue>, Observed>? Custom)
{
    public static KafkaReading<TKey, TValue> Default { get; } =
        new(new MessageReader(), new MessageHeaders(), JsonSerializerOptions.Web, null);

    public KafkaReading<TKey, TValue> With(Func<MessageReader, MessageReader> change) =>
        this with { Reader = change(Reader) };

    public KafkaReading<TKey, TValue> WithHeaders(MessageHeaders names) =>
        this with { Reader = Reader.Headers(names), Headers = names };

    public KafkaReading<TKey, TValue> WithJson(JsonSerializerOptions options) =>
        this with { Reader = Reader.Json(options), Json = options };

    public Observed Read(KafkaMessage<TKey, TValue> recorded)
    {
        if (Custom is not null)
            return Custom(recorded);

        return Reader.Read(name => HeaderOf(recorded.Message, name), Body(recorded.Message.Value));
    }

    public string? TraceparentOf(Message<TKey, TValue> message) => HeaderOf(message, Headers.Traceparent);

    private static string? HeaderOf(Message<TKey, TValue> message, string name) =>
        message.Headers is { } headers && headers.TryGetLastBytes(name, out var bytes)
            ? Encoding.UTF8.GetString(bytes)
            : null;

    private static ReadOnlyMemory<byte> Body(TValue value) =>
        value switch
        {
            string text => Encoding.UTF8.GetBytes(text),
            byte[] bytes => bytes,
            _ => throw new InvalidOperationException(
                $"The Kafka plugin reads message values of type string or byte[], but this one is {typeof(TValue).Name}. Give the plugin a Read(...) function that turns it into an Observed.")
        };
}

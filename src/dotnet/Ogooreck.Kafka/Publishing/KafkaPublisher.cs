using System.Text;
using Confluent.Kafka;
using Ogooreck.API;

namespace Ogooreck.Kafka;

internal sealed class KafkaPublisher<TKey, TValue>(
    IProducer<TKey, TValue> producer,
    KafkaPublishing<TKey, TValue> publishing,
    KafkaReading<TKey, TValue> reading): IKafkaPublisher
{
    public Task Publish(PublishRequest request, CancellationToken ct) => PublishToTopic(publishing.Topic, request, ct);

    public async Task PublishToTopic(string topic, PublishRequest request, CancellationToken ct)
    {
        var names = reading.Headers;
        foreach (var message in request.Messages)
        {
            var id = Guid.NewGuid().ToString();
            await producer.ProduceAsync(topic, new Message<TKey, TValue>
            {
                Key = publishing.Key(message),
                Value = publishing.Value(message, reading.Json),
                Headers = new Headers
                {
                    { names.MessageType, Encoding.UTF8.GetBytes(message.GetType().FullName!) },
                    { names.MessageId, Encoding.UTF8.GetBytes(id) },
                    { names.CorrelationId, Encoding.UTF8.GetBytes(id) },
                    { names.Traceparent, Encoding.UTF8.GetBytes(request.Traceparent) }
                }
            }, ct);
        }
    }
}

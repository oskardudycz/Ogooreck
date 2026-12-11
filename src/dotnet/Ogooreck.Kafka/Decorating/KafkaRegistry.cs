using System.Collections.Concurrent;
using Ogooreck.API;

namespace Ogooreck.Kafka;

internal sealed class KafkaRegistry<TKey, TValue>
{
    public Recorded<KafkaMessage<TKey, TValue>> Published { get; } = new();

    public CallOrder Order { get; } = new();

    public ConcurrentDictionary<TrackedConsumer<TKey, TValue>, byte> Consumers { get; } = new();

    public ConcurrentDictionary<TopicPartitionOffsetKey, int> Reads { get; } = new();

    public ChangeSignal Changed { get; } = new();
}

internal sealed record TopicPartitionOffsetKey(string Topic, int Partition, long Offset);

using System.Text.Json;

namespace Ogooreck.Kafka;

internal sealed record KafkaPublishing<TKey, TValue>(
    string Topic,
    Func<object, TKey> Key,
    Func<object, JsonSerializerOptions, TValue> Value);

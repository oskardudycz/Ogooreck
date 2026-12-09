using Confluent.Kafka;
using Ogooreck.Kafka.Tests.Fixtures;

namespace Ogooreck.Kafka.Tests.Decorating;

public sealed class OutsideConsumer: IAsyncDisposable
{
    private readonly IConsumer<string, string> consumer;
    private readonly CancellationTokenSource stopping = new();
    private readonly TaskCompletionSource assigned = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Task polling;

    private OutsideConsumer(KafkaBroker broker, string topic, string groupId, string clientId)
    {
        consumer = new ConsumerBuilder<string, string>(new ConsumerConfig
        {
            BootstrapServers = broker.BootstrapServers,
            GroupId = groupId,
            ClientId = clientId,
            HeartbeatIntervalMs = 100
        })
            .SetPartitionsAssignedHandler((_, _) => assigned.TrySetResult())
            .Build();
        consumer.Subscribe(topic);
        polling = Task.Run(Poll);
    }

    public static async Task<OutsideConsumer> Joined(KafkaBroker broker, string topic, string groupId, string clientId,
        CancellationToken ct)
    {
        await KnownToTheBroker(broker, topic, ct);
        var outside = new OutsideConsumer(broker, topic, groupId, clientId);
        await await Task.WhenAny(outside.assigned.Task, outside.polling).WaitAsync(ct);
        return outside;
    }

    private static async Task KnownToTheBroker(KafkaBroker broker, string topic, CancellationToken ct)
    {
        using var producer = new ProducerBuilder<string, string>(new ProducerConfig { BootstrapServers = broker.BootstrapServers })
            .Build();
        await producer.ProduceAsync(topic, new Message<string, string> { Key = topic, Value = "" }, ct);
    }

    private void Poll()
    {
        while (!stopping.IsCancellationRequested)
            consumer.Consume(TimeSpan.FromMilliseconds(50));
    }

    public async ValueTask DisposeAsync()
    {
        await stopping.CancelAsync();
        await polling;
        consumer.Close();
        consumer.Dispose();
        stopping.Dispose();
    }
}

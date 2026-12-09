using System.Collections.Concurrent;
using System.Diagnostics;
using Confluent.Kafka;
using Ogooreck.API;

namespace Ogooreck.Kafka;

internal sealed class KafkaConsumption(Func<Task<string>> bootstrapServers, string[] topics): IAsyncDisposable
{
    private readonly CancellationTokenSource stopping = new();
    private readonly Lock gate = new();
    private readonly ConcurrentQueue<ActivityEvent> happened = new();
    private Task? started;
    private Task consuming = Task.CompletedTask;

    public Recorded<KafkaMessage<string, string>> Published { get; } = new();

    public async Task Start(CatchUpContext context, TimeSpan requestTimeout)
    {
        using var waiting = KafkaTracing.Source.StartActivity("Kafka wait for the consumer's partitions")!;
        Task consumer;
        lock (gate)
            consumer = started ??= StartConsumer(requestTimeout);
        try
        {
            await consumer.WaitAsync(context.Token);
        }
        finally
        {
            foreach (var recorded in happened.Where(recorded => recorded.Timestamp >= waiting.StartTimeUtc))
                waiting.AddEvent(recorded);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await stopping.CancelAsync();
        await consuming;
    }

    private async Task StartConsumer(TimeSpan requestTimeout)
    {
        var servers = await bootstrapServers();
        var assigned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var consumer = new ConsumerBuilder<string, string>(new ConsumerConfig
        {
            BootstrapServers = servers,
            GroupId = $"ogooreck-{Guid.NewGuid()}",
            EnableAutoCommit = false
        })
            .SetErrorHandler((_, error) => Happened($"Kafka error: {error.Reason}"))
            .SetPartitionsAssignedHandler((assigning, partitions) =>
            {
                Happened($"assigned partitions: {string.Join(", ", partitions.OrderBy(partition => partition.Topic).ThenBy(partition => partition.Partition.Value).Select(partition => $"{partition.Topic} [{partition.Partition.Value}]"))}");
                var ends = partitions.Select(partition =>
                    new TopicPartitionOffset(partition, EndOf(assigning, partition, requestTimeout))).ToList();
                assigned.TrySetResult();
                return ends;
            })
            .Build();
        consumer.Subscribe(topics);
        consuming = Task.Run(() => Consume(consumer));
        await assigned.Task;
    }

    private Offset EndOf(IConsumer<string, string> consumer, TopicPartition partition, TimeSpan requestTimeout)
    {
        while (true)
        {
            try
            {
                return consumer.QueryWatermarkOffsets(partition, requestTimeout).High;
            }
            catch (KafkaException exception) when (exception.Error.Code == ErrorCode.NotLeaderForPartition && !stopping.IsCancellationRequested)
            {
                Happened($"Kafka error: {partition.Topic} [{partition.Partition.Value}]: {exception.Error.Reason}");
            }
        }
    }

    private void Happened(string name) => happened.Enqueue(new ActivityEvent(name));

    private void Consume(IConsumer<string, string> consumer)
    {
        using (consumer)
        {
            Happened("the consumer started polling");
            try
            {
                while (true)
                {
                    try
                    {
                        var result = consumer.Consume(stopping.Token);
                        Published.Add(new KafkaMessage<string, string>(result.Topic, result.Message));
                    }
                    catch (ConsumeException exception)
                    {
                        Happened($"Kafka error: {exception.Error.Reason}");
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                consumer.Close();
            }
        }
    }
}

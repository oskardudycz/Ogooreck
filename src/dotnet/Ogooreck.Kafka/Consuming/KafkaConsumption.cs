using System.Collections.Concurrent;
using System.Diagnostics;
using Confluent.Kafka;
using Ogooreck.API;

namespace Ogooreck.Kafka;

internal sealed class KafkaConsumption(Func<Task<string>> bootstrapServers, string[] topics): IAsyncDisposable
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(20);
    private readonly CancellationTokenSource stopping = new();
    private readonly Lock gate = new();
    private readonly ConcurrentQueue<ActivityEvent> happened = new();
    private Task? started;
    private Task consuming = Task.CompletedTask;
    private string? servers;
    private IAdminClient? admin;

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

    public async Task<bool> IsQuiet(string[] groups, CatchUpContext context, TimeSpan requestTimeout)
    {
        var client = AdminClient();
        var described = await KafkaGroups.Describe(client, groups, requestTimeout).WaitAsync(context.Token);
        var assigned = described.ToDictionary(
            group => group.GroupId,
            group => group.Members.SelectMany(member => member.Assignment.TopicPartitions).Distinct().ToArray());
        var allPartitions = assigned.Values.SelectMany(partitions => partitions).Distinct().ToArray();
        var committed = allPartitions.Length == 0
            ? new Dictionary<string, Dictionary<TopicPartition, Offset>>()
            : await KafkaGroups.CommittedOffsets(client,
                [.. assigned.Where(entry => entry.Value.Length > 0).Select(entry => new ConsumerGroupTopicPartitions(entry.Key, [.. entry.Value]))],
                requestTimeout).WaitAsync(context.Token);
        var ends = allPartitions.Length == 0
            ? new Dictionary<TopicPartition, long>()
            : await KafkaGroups.EndOffsets(client, allPartitions, requestTimeout).WaitAsync(context.Token);

        var quiet = true;
        foreach (var group in groups)
        {
            var partitions = assigned[group];
            var report = KafkaGroups.LagReport(partitions, committed.GetValueOrDefault(group, []), ends);
            var consumerName = $"Kafka consumer group {group}";
            if (report is null)
                context.CaughtUp(consumerName);
            else
            {
                quiet = false;
                context.NotCaughtUp(consumerName, report);
            }
        }

        return quiet;
    }

    public async ValueTask DisposeAsync()
    {
        await stopping.CancelAsync();
        await consuming;
        admin?.Dispose();
    }

    private IAdminClient AdminClient()
    {
        lock (gate)
            return admin ??= new AdminClientBuilder(new AdminClientConfig { BootstrapServers = servers! }).Build();
    }

    private async Task StartConsumer(TimeSpan requestTimeout)
    {
        servers = await bootstrapServers();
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
                    new TopicPartitionOffset(partition,
                        PartitionOffsets.EndOf(() => assigning.QueryWatermarkOffsets(partition, requestTimeout),
                            partition, Happened, RetryDelay, stopping.Token))).ToList();
                assigned.TrySetResult();
                return ends;
            })
            .Build();
        consumer.Subscribe(topics);
        consuming = Task.Run(() => Consume(consumer));
        await assigned.Task;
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

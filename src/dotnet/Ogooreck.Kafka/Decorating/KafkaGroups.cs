using Confluent.Kafka;
using Confluent.Kafka.Admin;

namespace Ogooreck.Kafka;

internal static class KafkaGroups
{
    public static HashSet<string> ExistingTopics(IAdminClient admin, TimeSpan timeout)
    {
        using (KafkaTracing.Source.StartActivity("Kafka GetMetadata"))
            return [.. admin.GetMetadata(timeout).Topics.Select(topic => topic.Topic)];
    }

    public static async Task<IReadOnlyList<ConsumerGroupDescription>> DescribeActive(IAdminClient admin, TimeSpan timeout)
    {
        ListConsumerGroupsResult listing;
        using (KafkaTracing.Source.StartActivity("Kafka ListConsumerGroups"))
            listing = await admin.ListConsumerGroupsAsync(new ListConsumerGroupsOptions { RequestTimeout = timeout });
        var active = listing.Valid
            .Where(group => group.State is not ConsumerGroupState.Empty)
            .Select(group => group.GroupId)
            .ToList();
        return await Describe(admin, active, timeout);
    }

    public static async Task<IReadOnlyList<ConsumerGroupDescription>> Describe(IAdminClient admin, IReadOnlyCollection<string> groups,
        TimeSpan timeout)
    {
        if (groups.Count == 0)
            return [];
        using (KafkaTracing.Source.StartActivity("Kafka DescribeConsumerGroups"))
            return (await admin.DescribeConsumerGroupsAsync(groups,
                new DescribeConsumerGroupsOptions { RequestTimeout = timeout })).ConsumerGroupDescriptions;
    }

    public static async Task<Dictionary<TopicPartition, long>> EndOffsets(IAdminClient admin,
        IReadOnlyCollection<TopicPartition> partitions, TimeSpan timeout)
    {
        ListOffsetsResult listed;
        using (KafkaTracing.Source.StartActivity("Kafka ListOffsets"))
            listed = await admin.ListOffsetsAsync(
                partitions.Select(partition => new TopicPartitionOffsetSpec
                { TopicPartition = partition, OffsetSpec = OffsetSpec.Latest() }),
                new ListOffsetsOptions { RequestTimeout = timeout });
        return listed.ResultInfos.ToDictionary(info => info.TopicPartitionOffsetError.TopicPartition,
            info => info.TopicPartitionOffsetError.Offset.Value);
    }

    public static async Task<Dictionary<string, Dictionary<TopicPartition, Offset>>> CommittedOffsets(IAdminClient admin,
        IReadOnlyCollection<ConsumerGroupTopicPartitions> groups, TimeSpan timeout)
    {
        List<ListConsumerGroupOffsetsResult> listed;
        using (KafkaTracing.Source.StartActivity("Kafka ListConsumerGroupOffsets"))
            listed = await admin.ListConsumerGroupOffsetsAsync(groups,
                new ListConsumerGroupOffsetsOptions { RequestTimeout = timeout });
        return listed.ToDictionary(
            result => result.Group,
            result => result.Partitions.ToDictionary(entry => entry.TopicPartition, entry => entry.Offset));
    }

    public static string? LagReport(IReadOnlyCollection<TopicPartition> assigned,
        IReadOnlyDictionary<TopicPartition, Offset> committed, IReadOnlyDictionary<TopicPartition, long> ends)
    {
        if (assigned.Count == 0)
            return "has no assigned partitions";

        var behind = assigned
            .OrderBy(partition => partition.Topic)
            .ThenBy(partition => partition.Partition.Value)
            .Select(partition => (Partition: partition, Committed: committed[partition], End: ends[partition]))
            .Where(item => item.End > 0 && (item.Committed == Offset.Unset || item.Committed.Value < item.End))
            .Select(item => $"{item.Partition.Topic} partition {item.Partition.Partition.Value} committed {item.Committed}, end {item.End}")
            .ToArray();
        return behind.Length == 0 ? null : $"has not caught up: {string.Join(", ", behind)}";
    }
}

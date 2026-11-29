using Confluent.Kafka;
using Confluent.Kafka.Admin;

namespace Ogooreck.Kafka;

internal static class KafkaGroups
{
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
}

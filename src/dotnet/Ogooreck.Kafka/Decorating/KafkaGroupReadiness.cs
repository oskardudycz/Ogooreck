using Confluent.Kafka;

namespace Ogooreck.Kafka;

internal static class KafkaGroupReadiness
{
    public static string? ProblemOf(bool assigned, bool fetching, ConsumerGroupState state) =>
        !assigned ? "has no partitions assigned"
        : !fetching ? "has not started fetching its partitions"
        : IsRebalancing(state) ? "is still rebalancing"
        : null;

    public static bool IsRebalancing(ConsumerGroupState state) => state is not ConsumerGroupState.Stable;
}

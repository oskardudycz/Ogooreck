using Confluent.Kafka;
using Xunit;

namespace Ogooreck.Kafka.Tests.Decorating;

public class KafkaGroupReadinessTests
{
    [Theory]
    [InlineData(false, false, ConsumerGroupState.Stable, "has no partitions assigned")]
    [InlineData(false, true, ConsumerGroupState.PreparingRebalance, "has no partitions assigned")]
    [InlineData(true, false, ConsumerGroupState.Stable, "has not started fetching its partitions")]
    [InlineData(true, false, ConsumerGroupState.CompletingRebalance, "has not started fetching its partitions")]
    [InlineData(true, true, ConsumerGroupState.PreparingRebalance, "is still rebalancing")]
    [InlineData(true, true, ConsumerGroupState.CompletingRebalance, "is still rebalancing")]
    [InlineData(true, true, ConsumerGroupState.Stable, null)]
    public void AGroup_IsReadyOnlyOnceItsConsumersAreAssignedAndFetching_AndItIsStable(bool assigned, bool fetching,
        ConsumerGroupState state, string? problem) =>
        Assert.Equal(problem, KafkaGroupReadiness.ProblemOf(assigned, fetching, state));
}

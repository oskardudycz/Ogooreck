using Confluent.Kafka;
using Xunit;

namespace Ogooreck.Kafka.Tests.Consuming;

public class PartitionOffsetsTests
{
    private static readonly TopicPartition Partition = new("orders", new Partition(0));

    [Theory]
    [InlineData(ErrorCode.NotLeaderForPartition)]
    [InlineData(ErrorCode.LeaderNotAvailable)]
    public void QueryingEndOffsetAfterATransientLeaderError_RetriesAndRecordsTheRefusal(ErrorCode error)
    {
        var attempts = 0;
        var events = new List<string>();

        var offset = PartitionOffsets.EndOf(() =>
            ++attempts == 1
                ? throw new KafkaException(new Error(error, "leader not ready"))
                : new WatermarkOffsets(0, 7),
            Partition, events.Add, TimeSpan.Zero, CancellationToken.None);

        Assert.Equal(new Offset(7), offset);
        Assert.Equal(2, attempts);
        Assert.Equal(["Kafka error: orders [0]: leader not ready"], events);
    }

    [Fact]
    public void QueryingEndOffsetWhenCancelled_StopsRetryingATransientLeaderError()
    {
        using var stopping = new CancellationTokenSource();
        stopping.Cancel();

        var exception = Assert.Throws<KafkaException>(() =>
            PartitionOffsets.EndOf(
                () => throw new KafkaException(new Error(ErrorCode.NotLeaderForPartition, "no leader")),
                Partition, _ => { }, TimeSpan.Zero, stopping.Token));

        Assert.Equal(ErrorCode.NotLeaderForPartition, exception.Error.Code);
    }

    [Fact]
    public void QueryingEndOffsetWithANonLeaderError_RethrowsWithoutRetrying()
    {
        var attempts = 0;

        var exception = Assert.Throws<KafkaException>(() =>
            PartitionOffsets.EndOf(() =>
            {
                attempts++;
                throw new KafkaException(new Error(ErrorCode.Local_TimedOut, "timed out"));
            }, Partition, _ => { }, TimeSpan.Zero, CancellationToken.None));

        Assert.Equal(1, attempts);
        Assert.Equal(ErrorCode.Local_TimedOut, exception.Error.Code);
    }
}

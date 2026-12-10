using Confluent.Kafka;

namespace Ogooreck.Kafka;

internal static class PartitionOffsets
{
    public static Offset EndOf(Func<WatermarkOffsets> query, TopicPartition partition, Action<string> happened,
        TimeSpan retryDelay, CancellationToken ct)
    {
        while (true)
        {
            try
            {
                return query().High;
            }
            catch (KafkaException exception) when (IsTransientLeaderError(exception.Error.Code) && !ct.IsCancellationRequested)
            {
                happened($"Kafka error: {partition.Topic} [{partition.Partition.Value}]: {exception.Error.Reason}");
                ct.WaitHandle.WaitOne(retryDelay);
            }
        }
    }

    private static bool IsTransientLeaderError(ErrorCode code) =>
        code is ErrorCode.NotLeaderForPartition or ErrorCode.LeaderNotAvailable;
}

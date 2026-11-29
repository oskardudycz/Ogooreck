namespace Ogooreck.Kafka;

internal sealed class KafkaSignal
{
    private readonly Lock gate = new();
    private TaskCompletionSource next = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Next
    {
        get
        {
            lock (gate)
                return next.Task;
        }
    }

    public void Raise()
    {
        TaskCompletionSource raised;
        lock (gate)
        {
            raised = next;
            next = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        raised.SetResult();
    }
}

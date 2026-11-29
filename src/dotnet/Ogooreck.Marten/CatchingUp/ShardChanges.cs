using JasperFx.Events.Projections;

namespace Ogooreck.Marten;

internal sealed class ShardChanges: IObserver<ShardState>
{
    private readonly Lock gate = new();
    private TaskCompletionSource next = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Next()
    {
        lock (gate)
            return next.Task;
    }

    public void OnNext(ShardState value) => Swap().SetResult();

    public void OnCompleted() =>
        Swap().SetException(new InvalidOperationException("Marten stopped tracking the progress of the async projections."));

    public void OnError(Exception error) => Swap().SetException(error);

    private TaskCompletionSource Swap()
    {
        lock (gate)
        {
            var changed = next;
            next = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return changed;
        }
    }
}

using JasperFx.Events.Projections;
using Ogooreck.API;

namespace Ogooreck.Marten;

internal sealed class ShardChanges: IObserver<ShardState>
{
    private readonly ChangeSignal signal = new();

    public Task Next() => signal.Next;

    public void OnNext(ShardState value) => signal.Notify();

    public void OnCompleted() =>
        signal.Fail(new InvalidOperationException("Marten stopped tracking the progress of the async projections."));

    public void OnError(Exception error) => signal.Fail(error);
}

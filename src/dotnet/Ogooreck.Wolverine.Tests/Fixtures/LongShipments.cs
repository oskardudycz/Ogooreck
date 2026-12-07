using System.Collections.Concurrent;

namespace Ogooreck.Wolverine.Tests.Fixtures;

public record StuckShipment(Guid CartId);

public record PackingStep(Guid CartId, int StepsLeft);

public static class LongShipmentHandlers
{
    public static Task Handle(StuckShipment shipment) => StuckShipments.Released(shipment.CartId);

    public static PackingStep? Handle(PackingStep step) =>
        step.StepsLeft > 0 ? step with { StepsLeft = step.StepsLeft - 1 } : null;
}

public sealed class StuckShipments(Guid cartId): IDisposable
{
    private static readonly ConcurrentDictionary<Guid, TaskCompletionSource> Releases = new();

    public static Task Released(Guid cartId) => ReleaseOf(cartId).Task;

    public void Dispose() => ReleaseOf(cartId).TrySetResult();

    private static TaskCompletionSource ReleaseOf(Guid cartId) =>
        Releases.GetOrAdd(cartId, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
}

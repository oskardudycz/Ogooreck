using System.Collections.Concurrent;

namespace Ogooreck.Sample.Kafka.Shipping;

public sealed class ShippingFaults
{
    private readonly ConcurrentDictionary<Guid, byte> failingFirstTry = new();

    private readonly ConcurrentDictionary<Guid, TaskCompletionSource> held = new();

    private readonly ConcurrentDictionary<Guid, int> rereading = new();

    private readonly ConcurrentDictionary<Guid, TaskCompletionSource> reread = new();

    private readonly TaskCompletionSource handlerBlocked = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task HandlerBlocked => handlerBlocked.Task;

    public void BlockedTheHandler() => handlerBlocked.TrySetResult();

    public void FailFirstTryOf(Guid cartId) => failingFirstTry[cartId] = 0;

    public void HoldShippingOf(Guid cartId) =>
        held[cartId] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    public void ReleaseShippingOf(Guid cartId)
    {
        if (held.TryGetValue(cartId, out var holding))
            holding.TrySetResult();
    }

    public Task ShippingOf(Guid cartId) => held.TryGetValue(cartId, out var holding) ? holding.Task : Task.CompletedTask;

    public void RereadOf(Guid cartId, int times)
    {
        rereading[cartId] = times;
        reread[cartId] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public Task Reread(Guid cartId) => reread[cartId].Task;

    public bool Rereads(Guid cartId)
    {
        if (!rereading.TryGetValue(cartId, out var left) || left == 0 || !rereading.TryUpdate(cartId, left - 1, left))
            return false;
        if (left == 1)
            reread[cartId].TrySetResult();
        return true;
    }

    public bool Fails(Guid cartId, int attempt) => attempt == 1 && failingFirstTry.ContainsKey(cartId);
}

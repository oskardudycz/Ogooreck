using System.Collections.Concurrent;

namespace Ogooreck.Sample.RabbitMQ.Shipping;

public sealed class ShippingFaults
{
    private readonly ConcurrentDictionary<Guid, byte> nackingFirstTry = new();
    private readonly ConcurrentDictionary<Guid, byte> rejectingFirstTry = new();
    private readonly ConcurrentDictionary<Guid, byte> blocking = new();
    private readonly ConcurrentDictionary<Guid, byte> missingExchange = new();
    private readonly ConcurrentDictionary<Guid, TaskCompletionSource> held = new();
    private readonly TaskCompletionSource handlerBlocked = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ConcurrentDictionary<Guid, byte> tried = new();

    public void NackTheFirstTryOf(Guid cartId) => nackingFirstTry[cartId] = 0;

    public void RejectTheFirstTryOf(Guid cartId) => rejectingFirstTry[cartId] = 0;

    public void BlockTheHandlerOf(Guid cartId) => blocking[cartId] = 0;

    public void PublishToAMissingExchangeFor(Guid cartId) => missingExchange[cartId] = 0;

    public Task HandlerBlocked => handlerBlocked.Task;

    public void BlockedTheHandler() => handlerBlocked.TrySetResult();

    public void HoldShippingOf(Guid cartId) =>
        held[cartId] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    public void ReleaseShippingOf(Guid cartId)
    {
        if (held.TryGetValue(cartId, out var holding))
            holding.TrySetResult();
    }

    public bool Blocks(Guid cartId) => blocking.ContainsKey(cartId);

    public bool PublishesToAMissingExchange(Guid cartId) => missingExchange.ContainsKey(cartId);

    public Task ShippingOf(Guid cartId) => held.TryGetValue(cartId, out var holding) ? holding.Task : Task.CompletedTask;

    public FirstTry? FirstTryOf(Guid cartId) =>
        !tried.TryAdd(cartId, 0) ? null
        : nackingFirstTry.ContainsKey(cartId) ? FirstTry.Nack
        : rejectingFirstTry.ContainsKey(cartId) ? FirstTry.Reject
        : null;
}

public enum FirstTry
{
    Nack,
    Reject
}

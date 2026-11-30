using System.Collections.Concurrent;

namespace Ogooreck.Sample.RabbitMQ.Orders;

public sealed class OrderStatuses
{
    private readonly ConcurrentDictionary<Guid, string> statuses = new();
    private int handled;

    public int Handled => handled;

    public int ShippedCount => statuses.Count(order => order.Value == "Shipped");

    public void Placed(Guid cartId) => statuses[cartId] = "Placed";

    public void Handling() => Interlocked.Increment(ref handled);

    public void Ship(Guid cartId) => statuses[cartId] = "Shipped";

    public string? StatusOf(Guid cartId) => statuses.GetValueOrDefault(cartId);
}

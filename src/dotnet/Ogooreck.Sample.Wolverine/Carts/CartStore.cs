using System.Collections.Concurrent;
using Ogooreck.Sample.Wolverine.Carts.Expiring;
using Ogooreck.Sample.Wolverine.Events;
using Wolverine;

namespace Ogooreck.Sample.Wolverine.Carts;

public class CartStore(TimeProvider clock, IServiceProvider services)
{
    private static readonly TimeSpan ExpiresAfter = TimeSpan.FromDays(1);

    private readonly ConcurrentDictionary<Guid, List<CartEvent>> carts = new();
    private readonly ConcurrentDictionary<Guid, ITimer> expirations = new();

    public ShoppingCart Get(Guid cartId)
    {
        if (!carts.TryGetValue(cartId, out var events))
            return new ShoppingCart.Initial();
        lock (events)
            return events.Aggregate<CartEvent, ShoppingCart>(new ShoppingCart.Initial(), ShoppingCart.Evolve);
    }

    public void Append(Guid cartId, CartEvent @event)
    {
        var events = carts.GetOrAdd(cartId, _ => []);
        lock (events)
            events.Add(@event);

        expirations.GetOrAdd(cartId,
            id => clock.CreateTimer(_ => Expire(id), null, ExpiresAfter, Timeout.InfiniteTimeSpan));
    }

    public IReadOnlyList<string> Products(Guid cartId) =>
        Get(cartId) switch
        {
            ShoppingCart.Open(var products) => products,
            ShoppingCart.Confirmed(var products) => products,
            _ => []
        };

    public static OrderPlaced OrderFor(Guid cartId, IReadOnlyList<string> products) =>
        new(cartId) { Total = products.Sum(PriceList.Of), Products = products };

    private void Expire(Guid cartId)
    {
        using var scope = services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IMessageBus>().PublishAsync(new ExpireCart(cartId)).AsTask()
            .GetAwaiter().GetResult();
    }
}

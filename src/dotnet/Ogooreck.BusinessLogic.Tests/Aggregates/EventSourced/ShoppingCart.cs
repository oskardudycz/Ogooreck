using Ogooreck.BusinessLogic.Tests.Aggregates.EventSourced.Core;

namespace Ogooreck.BusinessLogic.Tests.Aggregates.EventSourced;

using Ogooreck.Sample.Wolverine.Events;

public class ShoppingCart: Aggregate
{
    private readonly List<string> products = [];

    private bool isConfirmed;

    public static ShoppingCart Initial() => new();

    public static ShoppingCart Create(Guid cartId, string product, decimal unitPrice, DateTimeOffset now)
    {
        var cart = new ShoppingCart();
        cart.AddProduct(cartId, product, unitPrice, now);
        return cart;
    }

    private ShoppingCart() { }

    public static ShoppingCart Evolve(ShoppingCart cart, object @event)
    {
        switch (@event)
        {
            case ProductAdded added:
                cart.Apply(added);
                break;
            case CartConfirmed:
                cart.isConfirmed = true;
                break;
        }

        return cart;
    }

    public void AddProduct(string product, decimal unitPrice, DateTimeOffset now) =>
        AddProduct(Id, product, unitPrice, now);

    public void Confirm(DateTimeOffset now)
    {
        if (isConfirmed)
            throw new InvalidOperationException("Cart already closed");
        if (products.Count == 0)
            throw new InvalidOperationException("Cart is empty");

        Enqueue(new CartConfirmed(Id, now));
        isConfirmed = true;
    }

    private void AddProduct(Guid cartId, string product, decimal unitPrice, DateTimeOffset now)
    {
        if (isConfirmed)
            throw new InvalidOperationException("Cart already closed");

        var @event = new ProductAdded(cartId, product, unitPrice, now);

        Enqueue(@event);
        Apply(@event);
    }

    private void Apply(ProductAdded @event)
    {
        Id = @event.CartId;
        products.Add(@event.Product);
    }
}

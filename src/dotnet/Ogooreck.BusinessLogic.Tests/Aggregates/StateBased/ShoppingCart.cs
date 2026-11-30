using Ogooreck.BusinessLogic.Tests.Aggregates.StateBased.Core;

namespace Ogooreck.BusinessLogic.Tests.Aggregates.StateBased;

public enum CartStatus
{
    Open,
    Confirmed
}

public class ShoppingCart: Aggregate
{
    private readonly List<string> products = [];

    public IReadOnlyList<string> Products => products;

    public decimal Total { get; private set; }

    public CartStatus Status { get; private set; }

    public DateTimeOffset? ConfirmedAt { get; private set; }

    public static ShoppingCart Create(Guid cartId) => new(cartId);

    private ShoppingCart(Guid id) => Id = id;

    public void AddProduct(string product, decimal unitPrice)
    {
        if (Status == CartStatus.Confirmed)
            throw new InvalidOperationException("Cart already closed");

        products.Add(product);
        Total += unitPrice;
    }

    public void Confirm(DateTimeOffset now)
    {
        if (Status == CartStatus.Confirmed)
            throw new InvalidOperationException("Cart already closed");
        if (products.Count == 0)
            throw new InvalidOperationException("Cart is empty");

        Status = CartStatus.Confirmed;
        ConfirmedAt = now;
    }
}

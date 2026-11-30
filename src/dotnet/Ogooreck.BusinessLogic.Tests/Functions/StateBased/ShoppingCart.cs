namespace Ogooreck.BusinessLogic.Tests.Functions.StateBased;

public record AddProduct(Guid CartId, string Product, decimal UnitPrice, DateTimeOffset Now);

public record ConfirmCart(Guid CartId, DateTimeOffset Now);

public enum CartStatus
{
    Open,
    Confirmed
}

public record ShoppingCart(
    Guid Id,
    string[] Products,
    decimal Total,
    CartStatus Status,
    DateTimeOffset? ConfirmedAt = null
)
{
    public static ShoppingCart Empty(Guid id) => new(id, [], 0, CartStatus.Open);
}

public static class ShoppingCartService
{
    public static ShoppingCart Handle(AddProduct command, ShoppingCart cart) =>
        cart.Status == CartStatus.Confirmed
            ? throw new InvalidOperationException("Cart already closed")
            : cart with
            {
                Products = [.. cart.Products, command.Product],
                Total = cart.Total + command.UnitPrice
            };

    public static ShoppingCart Handle(ConfirmCart command, ShoppingCart cart) =>
        cart switch
        {
            { Status: CartStatus.Confirmed } => throw new InvalidOperationException("Cart already closed"),
            { Products.Length: 0 } => throw new InvalidOperationException("Cart is empty"),
            _ => cart with { Status = CartStatus.Confirmed, ConfirmedAt = command.Now }
        };
}

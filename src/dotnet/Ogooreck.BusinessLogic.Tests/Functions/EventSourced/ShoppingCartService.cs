namespace Ogooreck.BusinessLogic.Tests.Functions.EventSourced;

using Ogooreck.Sample.Wolverine.Carts;
using Ogooreck.Sample.Wolverine.Events;
using static Ogooreck.Sample.Wolverine.Carts.ShoppingCart;
using static Ogooreck.Sample.Wolverine.Carts.ShoppingCart.Command;

public static class ShoppingCartService
{
    public static ProductAdded Handle(AddProduct command, ShoppingCart cart) =>
        cart is Confirmed
            ? throw new InvalidOperationException("Cart already closed")
            : new ProductAdded(command.CartId, command.Product, command.UnitPrice, command.Now);

    public static CartConfirmed Handle(ConfirmCart command, ShoppingCart cart) =>
        cart switch
        {
            Open { Products.Length: > 0 } => new CartConfirmed(command.CartId, command.Now),
            Confirmed => throw new InvalidOperationException("Cart already closed"),
            _ => throw new InvalidOperationException("Cart is empty")
        };
}

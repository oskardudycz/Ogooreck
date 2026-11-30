using Ogooreck.Sample.Wolverine.Events;

namespace Ogooreck.Sample.Wolverine.Carts;

using static ShoppingCart;
using static ShoppingCart.Command;

public static class ShoppingCartDecider
{
#pragma warning disable CS8509
    public static CartEvent Decide(Command command, ShoppingCart state) =>
        (state, command) switch
        {
            (Initial or Open, AddProduct(var cartId, var product, var unitPrice, var now)) =>
                new ProductAdded(cartId, product, unitPrice, now),

            (Open(var products), RemoveProduct(var cartId, var product, var now)) when products.Contains(product) =>
                new ProductRemoved(cartId, product, now),

            (Initial or Open, RemoveProduct(_, var product, _)) =>
                throw new InvalidOperationException($"{product} isn't in the cart"),

            (Open { Products.Length: > 0 }, ConfirmCart(var cartId, var now)) =>
                new CartConfirmed(cartId, now),

            (Initial or Open, ConfirmCart) =>
                throw new InvalidOperationException("Cart is empty"),

            (Confirmed, _) =>
                throw new InvalidOperationException("Cart already closed")
        };
#pragma warning restore CS8509
}

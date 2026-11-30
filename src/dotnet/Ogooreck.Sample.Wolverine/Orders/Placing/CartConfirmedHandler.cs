using Ogooreck.Sample.Wolverine.Carts;
using Ogooreck.Sample.Wolverine.Events;
using Ogooreck.Sample.Wolverine.Orders.GettingOrder;

namespace Ogooreck.Sample.Wolverine.Orders.Placing;

public static class CartConfirmedHandler
{
    public static OrderPlaced Handle(CartConfirmed cartConfirmed, CartStore carts, OrderViews orders)
    {
        var orderPlaced = CartStore.OrderFor(cartConfirmed.CartId, carts.Products(cartConfirmed.CartId));
        orders.Placed(cartConfirmed.CartId);
        return orderPlaced;
    }
}

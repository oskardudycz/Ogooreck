using Ogooreck.Sample.Wolverine.Events;

namespace Ogooreck.Sample.Wolverine.Carts;

public abstract record ShoppingCart
{
    public abstract record Command
    {
        public record AddProduct(Guid CartId, string Product, decimal UnitPrice, DateTimeOffset Now): Command;

        public record RemoveProduct(Guid CartId, string Product, DateTimeOffset Now): Command;

        public record ConfirmCart(Guid CartId, DateTimeOffset Now): Command;

        private Command() { }
    }

    public record Initial: ShoppingCart;

    public record Open(string[] Products): ShoppingCart;

    public record Confirmed(string[] Products): ShoppingCart;

    private ShoppingCart() { }

    public static ShoppingCart Evolve(ShoppingCart state, CartEvent @event) =>
        (state, @event) switch
        {
            (Initial, ProductAdded(_, var product, _, _)) =>
                new Open([product]),

            (Open(var products), ProductAdded(_, var product, _, _)) =>
                new Open([.. products, product]),

            (Open(var products), ProductRemoved(_, var product, _)) =>
                new Open([.. products.Where(inCart => inCart != product)]),

            (Open(var products), CartConfirmed) =>
                new Confirmed(products),

            _ => state
        };
}

using Ogooreck.BusinessLogic;

namespace Ogooreck.BusinessLogic.Tests.Aggregates.StateBased;

#region StateBasedAggregateTests

public class ShoppingCartTests
{
    private static readonly DateTimeOffset now =
        new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);

    private readonly Guid cartId = Guid.NewGuid();

    private readonly HandlerSpecification<ShoppingCart> Spec =
        Specification.For<ShoppingCart>();

    [Fact]
    public void AddingAProduct_AddsItsPriceToTheTotal() =>
        Spec.Given(ShoppingCart.Create(cartId))
            .When(cart => cart.AddProduct("socks", 7.5m))
            .Then((cart, _) =>
            {
                Assert.Equal(new[] { "socks" }, cart.Products);
                Assert.Equal(7.5m, cart.Total);
            });

    [Fact]
    public void ConfirmingACartWithAProduct_ConfirmsIt()
    {
        var cartWithSocks = ShoppingCart.Create(cartId);
        cartWithSocks.AddProduct("socks", 7.5m);

        Spec.Given(cartWithSocks)
            .When(cart => cart.Confirm(now))
            .Then((cart, _) =>
            {
                Assert.Equal(CartStatus.Confirmed, cart.Status);
                Assert.Equal(now, cart.ConfirmedAt);
            });
    }
}

#endregion

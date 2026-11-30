using Ogooreck.BusinessLogic;

namespace Ogooreck.BusinessLogic.Tests.Functions.StateBased;

#region StateBasedHandlerTests

using static ShoppingCartService;

public class ShoppingCartTests
{
    private static readonly DateTimeOffset now =
        new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);

    private readonly Guid cartId = Guid.NewGuid();

    private readonly HandlerSpecification<ShoppingCart> Spec =
        Specification.For<ShoppingCart>();

    [Fact]
    public void AddingAProduct_AddsItsPriceToTheTotal() =>
        Spec.Given(ShoppingCart.Empty(cartId))
            .When(cart =>
                Handle(new AddProduct(cartId, "socks", 7.5m, now), cart))
            .Then(ShoppingCart.Empty(cartId) with
            {
                Products = ["socks"],
                Total = 7.5m
            });

    [Fact]
    public void ConfirmingACartWithAProduct_ConfirmsIt()
    {
        var cartWithSocks = ShoppingCart.Empty(cartId) with
        {
            Products = ["socks"],
            Total = 7.5m
        };

        Spec.Given(cartWithSocks)
            .When(cart => Handle(new ConfirmCart(cartId, now), cart))
            .Then(cartWithSocks with
            {
                Status = CartStatus.Confirmed,
                ConfirmedAt = now
            });
    }
}

#endregion

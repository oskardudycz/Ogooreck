using Ogooreck.BusinessLogic;

namespace Ogooreck.BusinessLogic.Tests.Functions.EventSourced;

#region EventSourcedHandlerTests

using Ogooreck.Sample.Wolverine.Carts;
using Ogooreck.Sample.Wolverine.Events;
using static Ogooreck.Sample.Wolverine.Carts.ShoppingCart;
using static Ogooreck.Sample.Wolverine.Carts.ShoppingCart.Command;
using static ShoppingCartService;

public class ShoppingCartTests
{
    private static readonly DateTimeOffset now =
        new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);

    private readonly Guid cartId = Guid.NewGuid();

    private readonly HandlerSpecification<CartEvent, ShoppingCart> Spec =
        Specification.For<CartEvent, ShoppingCart>(
            Evolve, () => new Initial());

    [Fact]
    public void AddingAProduct_AddsItAtItsCurrentPrice() =>
        Spec.Given()
            .When(cart =>
                Handle(new AddProduct(cartId, "socks", 7.5m, now), cart))
            .Then(new ProductAdded(cartId, "socks", 7.5m, now));

    [Fact]
    public void ConfirmingACartWithAProduct_ConfirmsIt() =>
        Spec.Given(new ProductAdded(cartId, "socks", 7.5m, now))
            .When(cart => Handle(new ConfirmCart(cartId, now), cart))
            .Then(new CartConfirmed(cartId, now));
}

#endregion

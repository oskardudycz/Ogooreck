#region BusinessLogicUsings

using Ogooreck.BusinessLogic;

#endregion

namespace Ogooreck.BusinessLogic.Tests.Deciders;

#region ShoppingCartDeciderTests

using Ogooreck.Sample.Wolverine.Carts;
using Ogooreck.Sample.Wolverine.Events;
using static Ogooreck.Sample.Wolverine.Carts.ShoppingCart;
using static Ogooreck.Sample.Wolverine.Carts.ShoppingCart.Command;
using static Ogooreck.Sample.Wolverine.Carts.ShoppingCartDecider;

public class ShoppingCartTests
{
    private static readonly DateTimeOffset now =
        new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);

    private readonly Guid cartId = Guid.NewGuid();

    private readonly DeciderSpecification<Command, CartEvent, ShoppingCart>
        Spec = Specification.For<Command, CartEvent, ShoppingCart>(
            Decide, Evolve, () => new Initial());

    [Fact]
    public void AddingAProduct_AddsItAtItsCurrentPrice() =>
        Spec.Given()
            .When(new AddProduct(cartId, "socks", 7.5m, now))
            .Then(new ProductAdded(cartId, "socks", 7.5m, now));

    [Fact]
    public void RemovingOneOfTwoProducts_RemovesIt() =>
        Spec.Given(
                new ProductAdded(cartId, "socks", 7.5m, now),
                new ProductAdded(cartId, "shoes", 49.9m, now))
            .When(new RemoveProduct(cartId, "socks", now))
            .Then(new ProductRemoved(cartId, "socks", now));

    [Fact]
    public void ConfirmingACartWithAProduct_ConfirmsIt() =>
        Spec.Given(new ProductAdded(cartId, "socks", 7.5m, now))
            .When(new ConfirmCart(cartId, now))
            .Then(new CartConfirmed(cartId, now));

    [Fact]
    public void ConfirmingAnEmptyCart_IsRejected() =>
        Spec.Given(
                new ProductAdded(cartId, "socks", 7.5m, now),
                new ProductRemoved(cartId, "socks", now))
            .When(new ConfirmCart(cartId, now))
            .ThenThrows<InvalidOperationException>(exception =>
                Assert.Equal("Cart is empty", exception.Message));

    [Fact]
    public void AddingAProductToAConfirmedCart_IsRejected() =>
        Spec.Given(
                new ProductAdded(cartId, "socks", 7.5m, now),
                new CartConfirmed(cartId, now))
            .When(new AddProduct(cartId, "shoes", 49.9m, now))
            .ThenThrows<InvalidOperationException>(exception =>
                Assert.Equal("Cart already closed", exception.Message));
}

#endregion

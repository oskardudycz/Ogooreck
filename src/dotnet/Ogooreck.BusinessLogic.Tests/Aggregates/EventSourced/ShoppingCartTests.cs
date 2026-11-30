using Ogooreck.BusinessLogic;
using Ogooreck.BusinessLogic.Tests.Aggregates.EventSourced.Core;

namespace Ogooreck.BusinessLogic.Tests.Aggregates.EventSourced;

#region EventSourcedAggregateTests

using Ogooreck.Sample.Wolverine.Events;
using static AggregateTestExtensions<ShoppingCart>;

public class ShoppingCartTests
{
    private static readonly DateTimeOffset now =
        new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);

    private readonly Guid cartId = Guid.NewGuid();

    private readonly HandlerSpecification<ShoppingCart> Spec =
        Specification.For<ShoppingCart>(
            Handle, ShoppingCart.Evolve, ShoppingCart.Initial);

    [Fact]
    public void CreatingACart_AddsItsFirstProduct() =>
        Spec.Given()
            .When(() => ShoppingCart.Create(cartId, "socks", 7.5m, now))
            .Then(new ProductAdded(cartId, "socks", 7.5m, now));

    [Fact]
    public void ConfirmingACartWithAProduct_ConfirmsIt() =>
        Spec.Given(new ProductAdded(cartId, "socks", 7.5m, now))
            .When(cart => cart.Confirm(now))
            .Then(new CartConfirmed(cartId, now));
}

public static class AggregateTestExtensions<TAggregate>
    where TAggregate : Aggregate
{
    public static DecideResult<object, TAggregate> Handle(
        Handler<object, TAggregate> handle, TAggregate aggregate)
    {
        var result = handle(aggregate);
        var updatedAggregate = result.NewState ?? aggregate;
        return DecideResult.For(updatedAggregate,
            updatedAggregate.DequeueUncommittedEvents());
    }
}

#endregion

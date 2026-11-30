# Testing business logic

[Ogooreck](../README.md) · **Business logic** · [API](api-testing.md) · [Messaging](messaging.md) · [Telemetry](telemetry.md) · [Given / When / Then](given-when-then.md) · [Agents](coding-agents.md) · [Reference](reference.md)

Ogooreck provides a set of helpers to set up business logic tests. It's recommended to add such using to your tests:

<!-- snippet: BusinessLogicUsings -->
<a id='snippet-BusinessLogicUsings'></a>
```cs
using Ogooreck.BusinessLogic;
```
<sup><a href='/src/dotnet/Ogooreck.BusinessLogic.Tests/Deciders/ShoppingCartTests.cs#L1-L5' title='Snippet source file'>snippet source</a> | <a href='#snippet-BusinessLogicUsings' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

Read more in the [Testing business logic in Event Sourcing, and beyond!](https://event-driven.io/en/testing_event_sourcing/) article.

The samples below test the shopping cart of the [getting started](../README.md#getting-started) shop, written in five styles, so you can pick the one that matches your code. They share the shop's events and rules: a product is added at the price the endpoint resolved, an empty cart can't be confirmed, and a confirmed cart takes no more changes. The current time comes in from the caller, so each test states the exact event or state it expects.

## Decider and Command Handling tests

You can use `DeciderSpecification` to run decider and command handling tests. See the example:

**C#**

<!-- snippet: ShoppingCartDeciderTests -->
<a id='snippet-ShoppingCartDeciderTests'></a>
```cs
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
```
<sup><a href='/src/dotnet/Ogooreck.BusinessLogic.Tests/Deciders/ShoppingCartTests.cs#L9-L67' title='Snippet source file'>snippet source</a> | <a href='#snippet-ShoppingCartDeciderTests' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

The decider is one function that matches the cart's state against the command. It's the shop's own decider, which its [endpoint](/src/dotnet/Ogooreck.Sample.Wolverine/Carts/Configuration.cs) calls: see [ShoppingCartDecider.cs](/src/dotnet/Ogooreck.Sample.Wolverine/Carts/ShoppingCartDecider.cs), the commands and states in [ShoppingCart.cs](/src/dotnet/Ogooreck.Sample.Wolverine/Carts/ShoppingCart.cs), and the events in [ShopEvents.cs](/src/dotnet/Ogooreck.Sample.Wolverine/Events/ShopEvents.cs).

**F#**

<!-- snippet: FSharpShoppingCartDeciderTests -->
<a id='snippet-FSharpShoppingCartDeciderTests'></a>
```fs
module ShoppingCartTests

open System
open Deciders.ShoppingCart
open Deciders.ShoppingCartDecider
open Ogooreck.BusinessLogic
open FsCheck.Xunit

let spec = Specification.For(decide, evolve, Initial)

let socksAdded cartId now =
    ProductAdded
        { CartId = cartId
          Product = "socks"
          UnitPrice = 7.5m
          AddedAt = now }

[<Property>]
let ``adding a product, adds it at its current price`` cartId now =
    spec
        .Given()
        .When(
            AddProduct
                { CartId = cartId
                  Product = "socks"
                  UnitPrice = 7.5m
                  Now = now }
        )
        .Then(socksAdded cartId now)
    |> ignore

[<Property>]
let ``confirming a cart with a product, confirms it`` cartId now =
    spec
        .Given(socksAdded cartId now)
        .When(ConfirmCart { CartId = cartId; Now = now })
        .Then(CartConfirmed { CartId = cartId; ConfirmedAt = now })
    |> ignore

[<Property>]
let ``adding a product to a confirmed cart, is rejected`` cartId now =
    spec
        .Given(
            socksAdded cartId now,
            CartConfirmed { CartId = cartId; ConfirmedAt = now }
        )
        .When(
            AddProduct
                { CartId = cartId
                  Product = "shoes"
                  UnitPrice = 49.9m
                  Now = now }
        )
        .ThenThrows<InvalidOperationException>()
    |> ignore
```
<sup><a href='/src/dotnet/Ogooreck.BusinessLogic.FSharp.Tests/Deciders/ShoppingCartTests.fs#L1-L57' title='Snippet source file'>snippet source</a> | <a href='#snippet-FSharpShoppingCartDeciderTests' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

The F# tests are FsCheck properties, so each one runs with many generated ids and times. See full sample in [tests](/src/dotnet/Ogooreck.BusinessLogic.FSharp.Tests/Deciders/).

## Event-Sourced command handlers

You can use `HandlerSpecification` to run event-sourced command handling tests for pure functions and entities. See the example:

<!-- snippet: EventSourcedHandlerTests -->
<a id='snippet-EventSourcedHandlerTests'></a>
```cs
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
```
<sup><a href='/src/dotnet/Ogooreck.BusinessLogic.Tests/Functions/EventSourced/ShoppingCartTests.cs#L5-L38' title='Snippet source file'>snippet source</a> | <a href='#snippet-EventSourcedHandlerTests' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

Here each command has its own function, which takes the state and returns an event. When gives the function to run, and the specification builds the state from the Given events with `Evolve`. See full sample in [tests](/src/dotnet/Ogooreck.BusinessLogic.Tests/Functions/EventSourced/).

## State-based command handlers

You can use `HandlerSpecification` to run state-based command handling tests for pure functions and entities. See the example:

<!-- snippet: StateBasedHandlerTests -->
<a id='snippet-StateBasedHandlerTests'></a>
```cs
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
```
<sup><a href='/src/dotnet/Ogooreck.BusinessLogic.Tests/Functions/StateBased/ShoppingCartTests.cs#L5-L49' title='Snippet source file'>snippet source</a> | <a href='#snippet-StateBasedHandlerTests' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

Given is the current state, and Then is the state the function returned. See full sample in [tests](/src/dotnet/Ogooreck.BusinessLogic.Tests/Functions/StateBased/).

## Event-Driven Aggregate tests

You can use `HandlerSpecification` to run event-driven aggregate tests. See the example:

<!-- snippet: EventSourcedAggregateTests -->
<a id='snippet-EventSourcedAggregateTests'></a>
```cs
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
```
<sup><a href='/src/dotnet/Ogooreck.BusinessLogic.Tests/Aggregates/EventSourced/ShoppingCartTests.cs#L6-L48' title='Snippet source file'>snippet source</a> | <a href='#snippet-EventSourcedAggregateTests' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

The aggregate keeps the events it raised until `Handle` takes them, so Then checks the events of the When step only. See full sample in [tests](/src/dotnet/Ogooreck.BusinessLogic.Tests/Aggregates/EventSourced/).

## State-based Aggregate tests

You can use `HandlerSpecification` to run state-based aggregate tests. See the example:

<!-- snippet: StateBasedAggregateTests -->
<a id='snippet-StateBasedAggregateTests'></a>
```cs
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
```
<sup><a href='/src/dotnet/Ogooreck.BusinessLogic.Tests/Aggregates/StateBased/ShoppingCartTests.cs#L5-L43' title='Snippet source file'>snippet source</a> | <a href='#snippet-StateBasedAggregateTests' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

The aggregate changes its own state, so Then runs assertions on it. See full sample in [tests](/src/dotnet/Ogooreck.BusinessLogic.Tests/Aggregates/StateBased/).

# Testing business logic

[Ogooreck](../README.md) · **Business logic** · [API](api-testing.md) · [Messaging](messaging.md) · [Telemetry](telemetry.md) · [Given / When / Then](given-when-then.md) · [Agents](coding-agents.md) · [Reference](reference.md)

Ogooreck provides a set of helpers to set up business logic tests. It's recommended to add such using to your tests:

snippet: BusinessLogicUsings

Read more in the [Testing business logic in Event Sourcing, and beyond!](https://event-driven.io/en/testing_event_sourcing/) article.

The samples below test the shopping cart of the [getting started](../README.md#getting-started) shop, written in five styles, so you can pick the one that matches your code. They share the shop's events and rules: a product is added at the price the endpoint resolved, an empty cart can't be confirmed, and a confirmed cart takes no more changes. The current time comes in from the caller, so each test states the exact event or state it expects.

## Decider and Command Handling tests

You can use `DeciderSpecification` to run decider and command handling tests. See the example:

**C#**

snippet: ShoppingCartDeciderTests

The decider is one function that matches the cart's state against the command. It's the shop's own decider, which its [endpoint](/src/dotnet/Ogooreck.Sample.Wolverine/Carts/Configuration.cs) calls: see [ShoppingCartDecider.cs](/src/dotnet/Ogooreck.Sample.Wolverine/Carts/ShoppingCartDecider.cs), the commands and states in [ShoppingCart.cs](/src/dotnet/Ogooreck.Sample.Wolverine/Carts/ShoppingCart.cs), and the events in [ShopEvents.cs](/src/dotnet/Ogooreck.Sample.Wolverine/Events/ShopEvents.cs).

**F#**

snippet: FSharpShoppingCartDeciderTests

The F# tests are FsCheck properties, so each one runs with many generated ids and times. See full sample in [tests](/src/dotnet/Ogooreck.BusinessLogic.FSharp.Tests/Deciders/).

## Event-Sourced command handlers

You can use `HandlerSpecification` to run event-sourced command handling tests for pure functions and entities. See the example:

snippet: EventSourcedHandlerTests

Here each command has its own function, which takes the state and returns an event. When gives the function to run, and the specification builds the state from the Given events with `Evolve`. See full sample in [tests](/src/dotnet/Ogooreck.BusinessLogic.Tests/Functions/EventSourced/).

## State-based command handlers

You can use `HandlerSpecification` to run state-based command handling tests for pure functions and entities. See the example:

snippet: StateBasedHandlerTests

Given is the current state, and Then is the state the function returned. See full sample in [tests](/src/dotnet/Ogooreck.BusinessLogic.Tests/Functions/StateBased/).

## Event-Driven Aggregate tests

You can use `HandlerSpecification` to run event-driven aggregate tests. See the example:

snippet: EventSourcedAggregateTests

The aggregate keeps the events it raised until `Handle` takes them, so Then checks the events of the When step only. See full sample in [tests](/src/dotnet/Ogooreck.BusinessLogic.Tests/Aggregates/EventSourced/).

## State-based Aggregate tests

You can use `HandlerSpecification` to run state-based aggregate tests. See the example:

snippet: StateBasedAggregateTests

The aggregate changes its own state, so Then runs assertions on it. See full sample in [tests](/src/dotnet/Ogooreck.BusinessLogic.Tests/Aggregates/StateBased/).

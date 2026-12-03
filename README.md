[<img src="https://img.shields.io/badge/LinkedIn-0077B5?style=for-the-badge&logo=linkedin&logoColor=white" height="20px" />](https://www.linkedin.com/in/oskardudycz/) [![Github Sponsors](https://img.shields.io/static/v1?label=Sponsor&message=%E2%9D%A4&logo=GitHub&link=https://github.com/sponsors/event-driven-io)](https://github.com/sponsors/event-driven-io) [![blog](https://img.shields.io/badge/blog-event--driven.io-brightgreen)](https://event-driven.io/?utm_source=event_sourcing_net) [![blog](https://img.shields.io/badge/%F0%9F%9A%80-Architecture%20Weekly-important)](https://www.architecture-weekly.com/?utm_source=event_sourcing_net)
![Github Actions](https://github.com/oskardudycz/Ogooreck/actions/workflows/dotnet-ci.yml/badge.svg?branch=main)
[![Nuget Package](https://badgen.net/nuget/v/ogooreck)](https://www.nuget.org/packages/Ogooreck/)
[![Nuget](https://img.shields.io/nuget/dt/ogooreck)](https://www.nuget.org/packages/Ogooreck/)

# 🥒 Ogooreck

Ogooreck is a Sneaky Test library. It helps to write readable and self-documenting tests. It's both C# and F# friendly!

Main assumptions:
- write tests seamlessly,
- make them readable,
- cut needed boilerplate by the set of helpful extensions and wrappers,
- don't create a full-blown BDD framework,
- no Domain-Specific Language,
- don't replace testing frameworks (works with all, so XUnit, NUnit, MSTests, etc.),
- testing frameworks and assert library agnostic,
- keep things simple, but allow compositions and extension.

Current available for testing:
- [Business Logic](docs/business-logic.md),
- [API](docs/api-testing.md).

## What you get

A test describes one behaviour the way you'd tell it to a colleague: given what already happened, when someone does something, then this is what the system did. Ogooreck runs that description against your business logic in memory, or against your real ASP.NET Core app.

- **Tests that read as business scenarios.** A step is a plain `HttpClient` call that you name after what it does, such as `AddProduct` or `CheckOut`, write once and reuse in other tests.
- **The whole reaction in one Then.** One test checks the response, the messages the app published, the events it appended, which message caused which, and the spans and metrics it recorded.
- **Ogooreck knows when your app is done.** After each step, it waits until the app's Wolverine handlers, Marten projections, Kafka consumers or RabbitMQ consumers have processed what the step caused. The next step starts as soon as they finish.
- **Each test checks only what its own action caused.** Every step carries its own trace context, and Ogooreck uses it to pick out the messages and events of the When step. Tests can share one app, one broker and one database, and run in parallel.
- **Failures that say what happened.** A failing test names the step, what it expected and what the app did instead, as the [getting started](#read-a-failure) shows.
- **Setup that matches production.** A Given step sends a request, appends events to a stream, publishes a message as another system would, or moves the clock.
- **Telemetry you can test.** `ExpectTrace` and `ExpectMetric` check the spans and metrics that your dashboards and alerts rely on.
- **Test runs you can see.** Set `OTEL_EXPORTER_OTLP_ENDPOINT`, and each test shows up as a trace in the Aspire dashboard, Jaeger or any OpenTelemetry backend, with the app's spans under each step.
- **Help for coding agents.** The Ogooreck MCP server runs your tests for an agent and explains failing, flaky, slow and hanging tests from their spans. The package also ships an agent skill that teaches agents to write Ogooreck tests.
- **Fits what you already use.** xUnit, NUnit, MSTest or TUnit, any assertion library, C# or F#.

## Getting started

Add the package to your test project, next to a reference to the project of the app you test:

```shell
dotnet add package Ogooreck
```

We'll test a small shop. Customers add products to a cart and check out. Checking out confirms the cart, and the shop then places the order. The shop is an ASP.NET Core app that publishes its events with Wolverine.

### Test a business rule

The cart's rules live in a decider: a function that takes a command and the current state of the cart, and returns an event. The [endpoint](/src/dotnet/Ogooreck.Sample.Wolverine/Carts/Configuration.cs) resolves the current time and the product's price before it calls the decider, so they come in with the command. The decider is in [ShoppingCartDecider.cs](/src/dotnet/Ogooreck.Sample.Wolverine/Carts/ShoppingCartDecider.cs), its commands and states in [ShoppingCart.cs](/src/dotnet/Ogooreck.Sample.Wolverine/Carts/ShoppingCart.cs), and the events it returns, which the shop also publishes, in [ShopEvents.cs](/src/dotnet/Ogooreck.Sample.Wolverine/Events/ShopEvents.cs).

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

Given lists the events the cart already has. When runs the command. Then lists the event the decider returned, or the exception it threw. Because the time and the price come in with the command, each test states the exact event it expects. These tests run in memory, so they can cover every rule.

### Test the API

Now let's test the shop the way a client uses it. Write each request once, named after what it does:

<!-- snippet: WolverineShopRequests -->
<a id='snippet-WolverineShopRequests'></a>
```cs
public static TestStep AddProduct(Guid cartId, string product) =>
    Request(client => client.PostAsJsonAsync($"/carts/{cartId}/products",
        new { product }, TestContext.Current.CancellationToken));

public static TestStep GetCart(Guid cartId) =>
    Request(client => client.GetAsync($"/carts/{cartId}",
        TestContext.Current.CancellationToken));

public static TestStep CheckOut(Guid cartId) =>
    Request(client => client.PostAsync($"/carts/{cartId}/checkout", null,
        TestContext.Current.CancellationToken));
```
<sup><a href='/src/dotnet/Ogooreck.Wolverine.Tests/Fixtures/ShopRequests.cs#L10-L24' title='Snippet source file'>snippet source</a> | <a href='#snippet-WolverineShopRequests' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

The specification starts the app in the test process. The shop uses Wolverine, so it adds the Wolverine plugin, which tells Ogooreck what the app publishes and when its handlers are done. The shop's specification also brings a fake clock, stopped at `Now`, so the tests know the time the app records and can move it:

<!-- snippet: WolverinePlugin -->
<a id='snippet-WolverinePlugin'></a>
```cs
public static class Messaging
{
    public static readonly WolverinePlugin Wolverine = new WolverinePlugin()
        .MessageTypes(type => type.Namespace == typeof(OrderPlaced).Namespace);
}
```
<sup><a href='/src/dotnet/Ogooreck.Wolverine.Tests/Fixtures/Messaging.cs#L6-L14' title='Snippet source file'>snippet source</a> | <a href='#snippet-WolverinePlugin' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

<!-- snippet: WolverineShopApi -->
<a id='snippet-WolverineShopApi'></a>
```cs
public class ShopApi: ApiSpecification<Program>
{
    public static readonly DateTimeOffset Now =
        new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);

    public ShopApi()
        : base(spec => spec
            .Use(Messaging.Wolverine)
            .Use(((ShopApi)spec).AppClock))
    { }

    public FakeClock AppClock { get; } = new(Now);
}
```
<sup><a href='/src/dotnet/Ogooreck.Wolverine.Tests/Fixtures/ShopApi.cs#L5-L21' title='Snippet source file'>snippet source</a> | <a href='#snippet-WolverineShopApi' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

Here's a test that reads the cart after adding two products:

<!-- snippet: WolverineCartsApiTests -->
<a id='snippet-WolverineCartsApiTests'></a>
```cs
public class CartsApiTests(ShopApi api): IClassFixture<ShopApi>
{
    private readonly Guid cartId = Guid.NewGuid();
    private readonly CancellationToken ct =
        TestContext.Current.CancellationToken;

    [Fact]
    public Task ViewingACart_ShowsItsProducts() =>
        api.Given(AddProduct(cartId, "socks"), AddProduct(cartId, "shoes"))
            .When(GetCart(cartId))
            .Then([
                ExpectResponse(OK,
                    Body(new { products = new[] { "socks", "shoes" } }))
            ], ct);
}
```
<sup><a href='/src/dotnet/Ogooreck.Wolverine.Tests/Carts/CartsApiTests.cs#L10-L28' title='Snippet source file'>snippet source</a> | <a href='#snippet-WolverineCartsApiTests' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

It has the same Given / When / Then shape as the business rule, with requests as its steps. Each test uses a new `cartId`, so all tests of the class share one running app.

### Let Ogooreck wait for the app

The cart view isn't ready when `POST /carts/{id}/products` returns: a Wolverine handler builds it from the `ProductAdded` event afterwards. Ogooreck waits for that handler after each step, so the `GET` sees both products. The test has no `Task.Delay`, no polling loop and no retries, and it waits only as long as the handler takes.

The plugins do the same for Marten async projections and subscriptions, Kafka consumers and RabbitMQ consumers, and `CatchUp(...)` adds a consumer of your own. One deadline, 30 seconds by default, bounds every wait. When the app doesn't catch up in time, the step fails and names each consumer that is still behind and how far it got, so a stuck handler shows up as a stuck handler. [Testing messaging and event stores](docs/messaging.md) shows each plugin.

### Check what the app published

Checking out runs the `ConfirmCart` command through the same decider and answers `202 Accepted`. A Wolverine handler then places the order from the `CartConfirmed` event. Then checks the response and both messages:

<!-- snippet: WolverineExpectPublished -->
<a id='snippet-WolverineExpectPublished'></a>
```cs
[Fact]
public Task CheckingOut_ConfirmsTheCartAndPlacesTheOrder() =>
    api.Given(AddProduct(cartId, "socks"))
        .When(CheckOut(cartId))
        .Then([
            ExpectResponse(Accepted),
            ExpectPublished(
                new CartConfirmed(cartId, now),
                new OrderPlaced(cartId) { Total = 7.5m, Products = ["socks"] })
        ], ct);

[Fact]
public Task ViewingACart_PublishesNothing() =>
    api.Given(AddProduct(cartId, "socks"))
        .When(GetCart(cartId))
        .Then([ExpectResponse(OK), ExpectNothingPublished()], ct);
```
<sup><a href='/src/dotnet/Ogooreck.Wolverine.Tests/Orders/OrdersApiTests.cs#L18-L37' title='Snippet source file'>snippet source</a> | <a href='#snippet-WolverineExpectPublished' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

`ExpectPublished` lists exactly the messages the When step caused, in order. That includes `OrderPlaced`, which the handler published after the response, because Ogooreck waited for it. `ExpectNothingPublished` states that viewing a cart publishes nothing. The `ProductAdded` events of the Given step don't show up, because Ogooreck ties each message to the step that caused it.

### Read a failure

Say a test of checking out expected only the order:

<!-- snippet: WolverineFailingExpectPublished -->
<a id='snippet-WolverineFailingExpectPublished'></a>
```cs
api.Given(AddProduct(cartId, "socks"))
    .When(CheckOut(cartId))
    .Then([
        ExpectPublished(
            new OrderPlaced(cartId) { Total = 7.5m, Products = ["socks"] })
    ], TestContext.Current.CancellationToken)
```
<sup><a href='/src/dotnet/Ogooreck.Wolverine.Tests/API/Messages/PublishedMessagesTests.cs#L41-L48' title='Snippet source file'>snippet source</a> | <a href='#snippet-WolverineFailingExpectPublished' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

It fails with:

```text
Given:
  1. request POST /carts/ab4d5373-9c13-4672-a127-0ab402de1578/products
When request POST /carts/ab4d5373-9c13-4672-a127-0ab402de1578/checkout: ExpectPublished(...): expected 1 message, but the When step published 2.
  Expected:
    1. OrderPlaced {"cartId":"ab4d5373-9c13-4672-a127-0ab402de1578","total":7.5,"products":["socks"]}
  Published by the When step:
    1. CartConfirmed {"cartId":"ab4d5373-9c13-4672-a127-0ab402de1578","confirmedAt":"2026-11-30T10:00:00+00:00"}
    2. OrderPlaced {"cartId":"ab4d5373-9c13-4672-a127-0ab402de1578","total":7.5,"products":["socks"]}
```

The message starts with the scenario, the Given steps and then the When step, names the expectation, and lists both sides. You see that checking out also confirmed the cart, and decide whether the app or the test is wrong.

### See each test as a trace

Set `OTEL_EXPORTER_OTLP_ENDPOINT` when you run the tests, and Ogooreck sends their spans there, with no code and no extra package:

```shell
OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4317 dotnet test
```

Each test becomes one trace in the Aspire dashboard, Jaeger or any OpenTelemetry backend. Under the test's name come the app start, each step with the app's own spans under it, such as the request, the handlers and the published messages, the time the step waited for the app to catch up, and each expectation. A slow test shows where its time went, and a failing one shows what the app did before the check failed.

The app's spans and metrics can be checked too: `ExpectTrace` and `ExpectMetric` test what your dashboards and alerts rely on. [Testing telemetry](docs/telemetry.md) shows both.

### Let coding agents run and debug the tests

Ogooreck has an MCP server for coding agents such as Claude Code, Codex and OpenCode. Install it, then register `ogooreck-mcp` with your agent:

```shell
dotnet tool install --global Ogooreck.Mcp
```

The agent runs the tests with `ogooreck_test_run` and gets each failed test with its message, the file and line of its When step, and the spans of its run. Other tools show a test's span tree, what ran at the same time as a failing step, the slowest steps, and where the time of a slow run went. For a flaky test, the agent repeats the run until the failure shows up. For a hanging test, it stops the run and names the test and the spans that never ended. The agent reads what happened instead of guessing from the code.

The Ogooreck package also ships an agent skill that teaches agents to write Ogooreck tests the way this README does. [Ogooreck for coding agents](docs/coding-agents.md) shows the setup for each agent.

## Where to go next

- [Testing business logic](docs/business-logic.md): deciders, command handlers and aggregates, in C# and F#.
- [Testing the API](docs/api-testing.md): requests, scenarios, responses, errors, and setting up the state.
- [Testing messaging and event stores](docs/messaging.md): Wolverine, Marten, Kafka, RabbitMQ, or a tool of your own.
- [Testing telemetry and apps out of process](docs/telemetry.md): spans, metrics, Aspire, and test runs as traces.
- [How to test with Given / When / Then](docs/given-when-then.md): what goes into each part, and why.
- [Ogooreck for coding agents](docs/coding-agents.md): the MCP server, the agent skill, and finding why a test fails.
- [Migrating from 0.x](docs/migration.md): request steps, scenarios, JSON assertions and runner setup.
- [Reference](docs/reference.md): setup options, expectations and plugins at a glance.

Check also my articles: 
- [Ogooreck introduction](https://event-driven.io/en/ogooreck_sneaky_bdd_testing_framework/),
- [Testing business logic in Event Sourcing, and beyond!](https://event-driven.io/en/testing_event_sourcing/),
- [Writing and testing business logic in F#](https://event-driven.io/en/writing_and_testing_business_logic_in_fsharp/).

## Support

Feel free to [create an issue](https://github.com/oskardudycz/Ogooreck/issues/new) if you have any questions or request for more explanation or samples. I also take **Pull Requests**! See [how to contribute](./CONTRIBUTING.md).

💖 If this tool helped you - I'd be more than happy if you **join** the group of **my official supporters** at:

👉 [Github Sponsors](https://github.com/sponsors/event-driven-io)

⭐ Star on GitHub or sharing with your friends will also help!

## Credits

Special thanks go to:
- Simon Cropp for [MarkdownSnippets](https://github.com/SimonCropp/MarkdownSnippets) that I'm using for plugging snippets to markdown,
- Adam Ralph for [BullsEye](https://github.com/adamralph/bullseye), which I'm using to make the build process seamless,
- [Babu Annamalai](https://mysticmind.dev/) that did a similar build setup in [Marten](https://martendb.io/) which I inspired a lot.

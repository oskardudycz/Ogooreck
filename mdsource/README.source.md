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

- **Tests that read as business scenarios.** A step is a plain `HttpClient` call that you name after what it does, such as `AddProduct` or `PlaceOrder`, write once and reuse in other tests.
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

We'll test a small shop. Customers add products to a cart and place an order. The shop is an ASP.NET Core app that publishes its events with Wolverine.

### Test a business rule

The cart's rules live in a decider: a function that takes a command and the current state of the cart, and returns an event. The [endpoint](/src/dotnet/Ogooreck.Sample.Wolverine/Carts/Configuration.cs) resolves the current time and the product's price before it calls the decider, so they come in with the command. The decider is in [ShoppingCartDecider.cs](/src/dotnet/Ogooreck.Sample.Wolverine/Carts/ShoppingCartDecider.cs), its commands and states in [ShoppingCart.cs](/src/dotnet/Ogooreck.Sample.Wolverine/Carts/ShoppingCart.cs), and the events it returns, which the shop also publishes, in [ShopEvents.cs](/src/dotnet/Ogooreck.Sample.Wolverine/Events/ShopEvents.cs).

snippet: ShoppingCartDeciderTests

Given lists the events the cart already has. When runs the command. Then lists the event the decider returned, or the exception it threw. Because the time and the price come in with the command, each test states the exact event it expects. These tests run in memory, so they can cover every rule.

### Test the API

Now let's test the shop the way a client uses it. Write each request once, named after what it does:

snippet: WolverineShopRequests

The specification starts the app in the test process. The shop uses Wolverine, so it adds the Wolverine plugin, which tells Ogooreck what the app publishes and when its handlers are done. The shop's specification also brings a fake clock, for the tests that move time:

snippet: WolverinePlugin

snippet: WolverineShopApi

Here's a test that reads the cart after adding two products:

snippet: WolverineCartsApiTests

It has the same Given / When / Then shape as the business rule, with requests as its steps. The cart view isn't ready when `POST /carts/{id}/products` returns: a Wolverine handler builds it from the `ProductAdded` event afterwards. Ogooreck waits for that handler after each Given step, so the `GET` sees both products. Each test uses a new `cartId`, so all tests of the class share one running app.

### Check what the app published

Placing an order publishes `OrderPlaced`. Then checks it next to the response:

snippet: WolverineExpectPublished

`ExpectPublished` lists exactly the messages the When step published, in order, and checking out publishes two. `ExpectNothingPublished` states that viewing a cart publishes nothing. The `ProductAdded` events of the Given steps don't show up here, because Ogooreck ties each message to the step that caused it.

### Read a failure

Say a test of checking out expected only the order. It fails with:

```text
When request POST /carts/88451be2-c381-471c-b832-c1464fb9fa6e/checkout: ExpectPublished(...): expected 1 message, but the When step published 2.
Expected:
  1. OrderPlaced {"cartId":"88451be2-c381-471c-b832-c1464fb9fa6e","total":7.5,"products":["socks"]}
Published by the When step:
  1. OrderPlaced {"cartId":"88451be2-c381-471c-b832-c1464fb9fa6e","total":7.5,"products":["socks"]}
  2. CartClosed {"cartId":"88451be2-c381-471c-b832-c1464fb9fa6e"}
```

The message names the step and the expectation, and lists both sides. You see that the app also closed the cart, and decide whether that's a bug or a behaviour the test should include.

## Where to go next

- [Testing business logic](docs/business-logic.md): deciders, command handlers and aggregates, in C# and F#.
- [Testing the API](docs/api-testing.md): requests, scenarios, responses, errors, and setting up the state.
- [Testing messaging and event stores](docs/messaging.md): Wolverine, Marten, Kafka, RabbitMQ, or a tool of your own.
- [Testing telemetry and apps out of process](docs/telemetry.md): spans, metrics, Aspire, and test runs as traces.
- [How to test with Given / When / Then](docs/given-when-then.md): what goes into each part, and why.
- [Ogooreck for coding agents](docs/coding-agents.md): the MCP server, the agent skill, and finding why a test fails.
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

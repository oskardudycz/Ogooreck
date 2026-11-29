[<img src="https://img.shields.io/badge/LinkedIn-0077B5?style=for-the-badge&logo=linkedin&logoColor=white" height="20px" />](https://www.linkedin.com/in/oskardudycz/) [![Github Sponsors](https://img.shields.io/static/v1?label=Sponsor&message=%E2%9D%A4&logo=GitHub&link=https://github.com/sponsors/event-driven-io)](https://github.com/sponsors/event-driven-io) [![blog](https://img.shields.io/badge/blog-event--driven.io-brightgreen)](https://event-driven.io/?utm_source=event_sourcing_nodejs) [![blog](https://img.shields.io/badge/%F0%9F%9A%80-Architecture%20Weekly-important)](https://www.architecture-weekly.com/?utm_source=event_sourcing_nodejs)
![Github Actions](https://github.com/oskardudycz/Ogooreck/actions/workflows/dotnet-ci.yml/badge.svg?branch=main) [![blog](https://img.shields.io/badge/blog-event--driven.io-brightgreen)](https://event-driven.io/?utm_source=event_sourcing_net) [![blog](https://img.shields.io/badge/%F0%9F%9A%80-Architecture%20Weekly-important)](https://www.architecture-weekly.com/?utm_source=event_sourcing_net)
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
- [Business Logic](#business-logic-testing),
- [API](#api-testing), with messages, events, traces and metrics,
- [exporting the traces of tests](#exporting-the-traces-of-tests) and the [MCP server](#mcp-server) for coding agents.

Check also my articles: 
- [Ogooreck introduction](https://event-driven.io/en/ogooreck_sneaky_bdd_testing_framework/),
- [Testing business logic in Event Sourcing, and beyond!](https://event-driven.io/en/testing_event_sourcing/),
- [Writing and testing business logic in F#](https://event-driven.io/en/writing_and_testing_business_logic_in_fsharp/).

## Getting started

### Packages

| Package | What it adds |
|---|---|
| [Ogooreck](https://www.nuget.org/packages/Ogooreck/) | `ApiSpecification`: steps, response expectations, traces and metrics, in process or over OTLP. Also the business logic specifications, and the [export of the test process's spans](#exporting-the-traces-of-tests) over OTLP. |
| [Ogooreck.Wolverine](https://www.nuget.org/packages/Ogooreck.Wolverine/) | `WolverinePlugin`: records what the app publishes through Wolverine and waits through Wolverine's tracked sessions. |
| [Ogooreck.Marten](https://www.nuget.org/packages/Ogooreck.Marten/) | `MartenPlugin`: records the events the app appends and waits for its async projections. |
| [Ogooreck.Kafka](https://www.nuget.org/packages/Ogooreck.Kafka/) | `KafkaPlugin.Decorating()`: records what the app produces and waits until its consumers have read it. `KafkaPlugin.Consuming(...)`: records the messages of an app running out of process. |
| [Ogooreck.RabbitMQ](https://www.nuget.org/packages/Ogooreck.RabbitMQ/) | `RabbitMQPlugin.Decorating()`: records what the app publishes and waits until its consumers have handled it. |
| [Ogooreck.Mcp](https://www.nuget.org/packages/Ogooreck.Mcp/) | A dotnet tool: the [MCP server](#mcp-server) that runs your tests for coding agents and explains failures with their spans. |

The packages target .NET 10 and .NET 11. The core package references no broker or database client, so you add only the plugins for the tools your app uses.

### The first test

Add these usings to your tests:

snippet: ApiUsings

Inject `ApiSpecification<Program>` as a class fixture. It starts your app once for the test class with `WebApplicationFactory<Program>`, takes the JSON options from the app's services, and listens to the app's traces and metrics in process.

snippet: ApiGetSample

A request step is a plain function of `HttpClient`, so there is no request DSL to learn:

snippet: ApiPostSample

Pass a cancellation token to `Then`. xUnit v3 asks for it with analyzer xUnit1051, so the samples pass `TestContext.Current.CancellationToken`.

## Contents

| Section | What you'll find |
|---|---|
| [Business logic testing](#business-logic-testing) | [Deciders](#decider-and-command-handling-tests), [event-sourced](#event-sourced-command-handlers) and [state-based](#state-based-command-handlers) command handlers, [aggregates](#event-driven-aggregate-tests) |
| [API testing](#api-testing) | [Setting up the app](#setting-up-the-app), [requests as steps](#requests-as-steps), [scenarios](#scenarios), [errors](#errors), [messages and catching up](#messages-and-catching-up) with [Wolverine](#wolverine), [Marten](#marten), [Kafka](#kafka) and [RabbitMQ](#rabbitmq), [traces and metrics](#traces-and-metrics), [apps out of process](#apps-out-of-process-aspire), [writing a plugin](#writing-a-plugin) |
| [How to test with Given / When / Then](#how-to-test-with-given--when--then) | [Behaviour-driven practices](#behaviour-driven-practices), [where each check belongs](#where-each-check-belongs), [choosing the Given](#choosing-the-given), [deterministic test data](#deterministic-test-data), [what Then checks](#what-then-checks) and the [rules for Then](#rules-for-then) |
| [Exporting the traces of tests](#exporting-the-traces-of-tests) | Sending the spans of a test run to any OTLP backend, [locally](#tests-with-the-app-in-process) and [in CI](#in-ci) |
| [MCP server](#mcp-server) | Running tests for coding agents and explaining them with their spans |
| [Troubleshooting tests](#troubleshooting-tests) | Failing, slow, flaky and hanging tests |
| [Agent skill](#agent-skill) | Teaching coding agents to write Ogooreck tests |
| [Support](#support) | Questions, pull requests and sponsoring |

## Business Logic Testing

Ogooreck provides a set of helpers to set up business logic tests. It's recommended to add such using to your tests:

snippet: BusinessLogicUsings

Each test states the [Given / When / Then](#how-to-test-with-given--when--then) of one business rule: Given the events recorded for the entity (or its state), When a command runs, Then the new events (or state), or the exception. Read more in the [Testing business logic in Event Sourcing, and beyond!](https://event-driven.io/en/testing_event_sourcing/) article.

### Decider and Command Handling tests

You can use `DeciderSpecification` to run decider and command handling tests. See the example:

**C#**
snippet: BankAccountDeciderTests

See full sample in [tests](/src/dotnet/Ogooreck.BusinessLogic.Tests/Deciders/BankAccountTests.cs).

**F#**
snippet: FSharpBankAccountDeciderTests

See full sample in [tests](/src/dotnet/Ogooreck.BusinessLogic.FSharp.Tests/Deciders/BankAccountTests.fs).

### Event-Sourced command handlers

You can use `HandlerSpecification` to run event-sourced command handling tests for pure functions and entities. See the example:

snippet: EventSourcedIncidentTests

See full sample in [tests](/src/dotnet/Ogooreck.BusinessLogic.Tests/Functions/EventSourced/IncidentTests.cs).

### State-based command handlers

You can use `HandlerSpecification` to run state-based command handling tests for pure functions and entities. See the example:

snippet: StateBasedIncidentTests

See full sample in [tests](/src/dotnet/Ogooreck.BusinessLogic.Tests/Functions/StateBased/IncidentTests.cs).

### Event-Driven Aggregate tests

You can use `HandlerSpecification` to run event-driven aggregate tests. See the example:

snippet: EventSourcedShoppingCartTests

See full sample in [tests](/src/dotnet/Ogooreck.BusinessLogic.Tests/Aggregates/EventSourced/ShoppingCartTests.cs).

### State-based Aggregate tests

You can use `HandlerSpecification` to run state-based aggregate tests. See the example:

snippet: StateBasedShoppingCartTests

See full sample in [tests](/src/dotnet/Ogooreck.BusinessLogic.Tests/Aggregates/StateBased/ShoppingCartTests.cs).

## API Testing

Ogooreck tests your ASP.NET Core app from the outside, the way [Emmett's `ApiSpecification` and `ApiE2ESpecification`](https://event-driven.io/en/testing_event_driven_application/) do. Given steps describe what happened before, a single When step is the action under test, and Then expectations check everything the app does in response: the HTTP response, the messages it publishes, the events it appends, which message caused which, the traces it produces and the metrics it changes. [How to test with Given / When / Then](#how-to-test-with-given--when--then) says what to put in each part.

A test never sleeps. After each step, Ogooreck waits until the app has caught up: its consumers have handled what the step published, and its projections have processed what the step appended. So the next step sees the result, and the expectations check exactly what happened.

### Setting up the app

Each configuration call replaces its default, before the first step:

| Setup | What it does |
|---|---|
| `IClassFixture<ApiSpecification<Program>>`, `ApiSpecification.For<Program>()` | Starts `WebApplicationFactory<Program>` on the first step. Telemetry in process, deadline 30 seconds. |
| `For<Program>(factory => factory.WithWebHostBuilder(...))`, or a subclass passing it to the base constructor | Changes the host, for example its settings or services. |
| `.Use(plugin)` | Adds a messaging tool or event store. Repeatable. |
| `.Deadline(TimeSpan)` | How long an expectation or catch-up may wait before it fails. It only bounds failures. |
| `.Clock(TimeProvider)`, `.Json(JsonSerializerOptions)`, `.Telemetry(source)` | The clock of the deadline, the JSON options of `Body` and built-in JSON publishing, and where traces and metrics come from (`TelemetrySources.Off` turns them off). |
| `api.With(spec => ...)` | Another test setup on the same running app. |
| `api.WithNewApp(spec => ...)` | A separate app, for a plugin that changes the app's services. |
| `ApiSpecification.For(async () => address)` | An app that runs out of process, for example in Aspire. |
| `ApiSpecification.For(host)` | A host you built yourself with `UseTestServer()`. |

When a project uses one setup everywhere, write it once in a subclass, such as `ShopApi: ApiSpecification<Program>`, and share it through your test framework's fixtures: `IClassFixture`, a collection or assembly fixture, NUnit's `SetUpFixture` or MSTest's `AssemblyInitialize`.

### Requests as steps

Write the requests of a module once, as step functions in one class, and reuse them in Given and When. Each test then reads as the scenario it checks:

snippet: ApiRequests

The tests below share one app through the class fixture, and each test uses its own new ids, so they can run in parallel:

snippet: ApiClassFixture

### Scenarios

Group several Given steps into an array named after the state they establish, and reuse it across tests. Here `cartWithTwoProducts` adds both products. `confirmedCart` extends that setup with confirmation. `Given(scenario, more...)` adds steps for one test; `Scenario(scenario, more...)` creates another reusable array:

snippet: ApiScenario

Each test gets its own ids and step arrays. The shared fixture reuses the running app; each test runs its own Given steps before its When step. A scenario can combine requests, `Publish(...)`, `AppendToStream(...)` and `Action(...)` steps.

### Setting up with publish and append

A Given step can call the API, publish messages, or append events directly to a stream; [Choosing the Given](#choosing-the-given) says when to use which. After each step, the configured plugins catch up before the next step runs. Messages and events from Given establish the setup, and the When expectations check only what the When step caused.

`WolverinePlugin` configures `Publish(...)` automatically. Kafka and RabbitMQ configure publishing with `PublishingTo(...)`, using the app's producer or connection and the plugin's header names and JSON options. `MartenPlugin` configures `AppendToStream(streamId, events...)` automatically. The [integration examples below](#messages-and-catching-up) show each plugin's setup.

For Wolverine, publishing the setup events builds the view before the request reads it:

snippet: WolverinePublishSetup

For Marten, appending the setup events builds the projection before the request reads it:

snippet: MartenAppendSetup

Kafka and RabbitMQ can start a scenario by publishing an event from another system. In Given, it sets up what the next request reads. In When, the test checks the app's reaction: that the event caused the `ShipOrder` command, not that the test published its own input:

snippet: KafkaPublishSetup

snippet: RabbitMQPublishSetup

### GET

`Body` matches the fields you give and allows extra ones. Array order and length matter at every level. `ETag`, `Location` and `Headers` check the response headers:

snippet: ApiGetCart

### POST

snippet: ApiPostCreated

### PUT

Set request headers on an `HttpRequestMessage`, for example `If-Match` for an optimistic concurrency check, as `ConfirmCart` in the requests above does:

snippet: ApiPutWithIfMatch

### DELETE

A DELETE is a step like any other, so it can be one of the Given steps:

snippet: ApiDelete

### Using data from results of the previous steps

A step that needs an id the server generated takes a second argument, the step context. `ctx.CreatedId()` reads the id from the `Location` of the first `201 Created` response, and `ctx.CreatedId<T>()` converts it. `ctx.Responses` holds all earlier responses:

snippet: ApiCreatedId

### Errors

`ExpectError` checks an error status, and optionally the problem details, field by field:

snippet: ApiErrors

A failing Given request fails the test, saying which step failed, with its status and body. Wrap a Given request that may fail in `Attempt(...)`.

### Redirects and pages

Ogooreck doesn't follow redirects and keeps no cookies, so a test sees what the app answered:

snippet: ApiRedirectsAndHtml

`Satisfying(response => ...)` runs your own check on the response.

### Messages and catching up

Ogooreck records what the app publishes and appends through decorators on the app's own services, and after each step it asks each tool whether the app has caught up. You add a tool with one `Use(plugin)` call in the specification's configuration. Keep the plugin in one place, so tests can name its recorder.

`ExpectPublished` checks exactly the messages the When step published, in order, and `ExpectNothingPublished` checks that it published none. `ExpectAppended` and `ExpectNothingAppended` do the same for the events the When step appended. `ExpectCausation` checks which message caused which, through their correlation and causation ids, with `Published`, `Sent` and `Appended` as its nodes.

After each step, Ogooreck runs the plugins' catch-up until a round finds nothing new. So the When step's messages are all there when the expectations run, and the next step sees what the app's consumers did, with no waiting in the test. The catch-ups of a round run at the same time, and each reports how far its consumers got. When the deadline passes first, the step fails with "the app didn't catch up within <deadline>" and the last progress of each consumer that hadn't caught up, for example `When action: the app didn't catch up within 00:00:01. OrderStatus projection: processed up to event 118 of 120.`

What you set up is small, and the same for each plugin:

- **You add** one plugin field, listing your message types so the recorder can turn the type header into your types, and `spec.Use(plugin)` in the specification.
- **Ogooreck does the rest**: it decorates the producers, consumers or connections the app registers in DI, records what the app publishes, reads the [recommended headers](#message-headers) and waits for the consumers after each step. The app needs no change.
- **The specifications below are examples**: the settings they pass, such as `Kafka:Topic` or `RabbitMQ:ShippingQueue`, are the sample app's own configuration keys, and the broker comes from this repository's Testcontainers fixture. Point your app at your broker the way your app reads its settings.

#### Wolverine

snippet: WolverinePlugin

The specification uses the plugin, and a [fake clock plugin](#writing-a-plugin) for the tests that move time:

snippet: WolverineShopApi

snippet: WolverineExpectPublished

The Wolverine plugin also configures `Publish(...)`, so setup can publish events directly. Catch-up waits for the handlers before the next step reads their result, as the [setup example](#setting-up-with-publish-and-append) shows, and the messages from Given don't count in the When expectations.

#### Marten

snippet: MartenPlugin

The specification points the app at the test database. Each copy of the app gets its own schema, so copies don't see each other's data:

snippet: MartenShopApi

snippet: MartenExpectAppended

Catch-up waits for the async projections, so a read right after a write sees it:

snippet: MartenProjectionCatchUp

A projection that fails while Marten's skipping is off fails the step at once with "Marten projection <shard> failed on <event>: <Marten's message>"; check it with `Events.Marten.ExpectProjectionFailure<TView>(event)`. An event Marten skips, as it does by default, is listed on the step's `catch-up` span; check it with `Events.Marten.ExpectProjectionSkipped<TView>(event)`.

Use `AppendToStream(streamId, events...)` to set up a stream directly. `MartenPlugin` configures the append function: it opens a lightweight session on the app's store, writes the step's `traceparent` header, appends the events in order and saves them. It supports Guid and string stream ids, matching the app's Marten stream identity configuration. Projection catch-up runs after the append, so the next request sees the updated view, as the [setup example](#setting-up-with-publish-and-append) shows.

`AppendToStream(...)` also works as a When step, where `ExpectAppended(...)` checks the events it saved. Events appended in Given establish the setup and don't count as events appended by When.

#### Kafka

You add the plugin. `Decorating()` wraps the app's `IProducer` and `IConsumer` registrations, so nothing else is needed:

snippet: KafkaPlugin

The specification points the sample app at the test broker through the app's own settings. One of them is worth copying into your tests: a low `fetch.wait.max.ms` on the app's consumers. Catch-up waits until each consumer is back in `Consume`, and a poll can wait that long for new data, so a low value makes each step end sooner:

snippet: KafkaShopApi

The When HTTP request places an order; the app publishes `OrderPlaced`, and its shipping consumer handles that event and publishes `ShipOrder`. Catch-up waits until that consumer is back in `Consume` at the end offsets, so the exact check sees both messages, and the next step sees the order shipped:

snippet: KafkaCatchUp

Catch-up names each consumer group in its progress, for example `Kafka consumer group shop-shipping: the broker did not answer the end offsets request.` A record the app's consumers read more than `ConsumerFailsAfter(attempts)` times, 3 by default, fails the step at once with "Kafka consumer group <group> failed on <message>: read 4 times"; check it with `Messaging.Kafka.ExpectConsumerGroupFailure(group, message)`. `WaitingOnlyFor(groups...)` waits only for the consumers of those groups.

The specification above also calls `PublishingTo(topic)`, so `Publish(...)` produces through the app's registered producer. It sends JSON without a key; use `PublishingTo(topic, key)` when your app needs a Kafka key. Each message carries the step's `traceparent`, a new message id and its correlation id under the plugin's header names, and its body uses the plugin's JSON options, so the plugin reads back what it publishes. Change them with `Headers(...)` and `Json(...)`. Values can be strings or UTF-8 bytes. For other key or value types, use `PublishingTo(topic, key, value)` on `KafkaPlugin<TKey, TValue>`. The topic must already exist.

#### RabbitMQ

You add the plugin. `Decorating()` wraps the app's `IConnection`, so nothing else is needed:

snippet: RabbitMQPlugin

The specification points the sample app at the test broker, its exchange and its queue through the app's own settings. Your app needs only its usual connection settings:

snippet: RabbitMQShopApi

Catch-up sends a probe through each queue the app consumes and waits until it comes back with no handler running:

snippet: RabbitMQCatchUp

Catch-up names each queue in its progress, for example `RabbitMQ queue shipping: not caught up. Handlers running: 1. Requeues pending: 0.` A message RabbitMQ delivers more than `ConsumerFailsAfter(attempts)` times, 3 by default, fails the step at once with the handler's last exception, or "delivered 4 times"; check it with `Messaging.RabbitMQ.ExpectQueueConsumerFailure(queue, message)`. A message a consumer rejects or nacks without requeue is a skip, listed on the step's `catch-up` span; check it with `Messaging.RabbitMQ.ExpectQueueConsumerRejected(queue, message)`. `WaitingOnlyFor(queues...)` waits only for the consumers of those queues.

The specification above calls `PublishingTo("shop")`, so `Publish(...)` publishes JSON through the app's registered connection to that exchange, with publisher confirms. The routing key is the message type's name unless you pass `routingKey`. As with Kafka, each message carries the step's trace context, a new message id and its correlation id under the plugin's header names, with the plugin's JSON options. The exchange and queue bindings must already exist.

#### What each plugin waits for

| Plugin | Catches up when |
|---|---|
| `WolverinePlugin` | Wolverine's tracked session for the step has finished: every message the step caused is handled, dead-lettered or sent to another transport. Messages that earlier steps caused and that keep running don't hold it, and it ends at Ogooreck's deadline. A message moved to the dead letter queue is a skip (`ExpectDeadLettered(message)`); a message delivered more than `ConsumerFailsAfter(attempts)` times, 3 by default, fails the step at once with the handler's exception (`ExpectHandlerFailure(message)`). Run those tests serially, as Wolverine's docs keep tracked-session tests in one collection. |
| `MartenPlugin` | Each async projection the daemon runs has processed the highest event the app appended, woken by Marten's shard state tracker. With no async projections, or no daemon, it returns at once. `WaitingOnlyFor<TView>()` waits only for the projections of that view. |
| `KafkaPlugin.Decorating()` | Every consumer the app gets from DI is back in `Consume` with its positions at the end offsets, woken by its `Consume` calls. A record read more than `ConsumerFailsAfter(attempts)` times fails the step at once (`ExpectConsumerGroupFailure(group, message)`). `WaitingOnlyFor(groups...)` waits only for those groups. |
| `RabbitMQPlugin.Decorating()` | A probe message sent to each queue the app consumes has come back, and no handler is running or requeued, woken by the deliveries and acknowledgements it sees. A message delivered more than `ConsumerFailsAfter(attempts)` times fails the step at once (`ExpectQueueConsumerFailure(queue, message)`); one rejected without requeue is a skip (`ExpectQueueConsumerRejected(queue, message)`). `WaitingOnlyFor(queues...)` waits only for those queues. |
| `KafkaPlugin.Consuming(...)` | Never: it reads the topics from the test, for an app out of process. `ExpectPublished` then passes as soon as the expected messages arrive, in that order with others between them, and `ExpectNothingPublished` fails at once, saying it needs a catch-up. |

The plugins wait only for the consumers that the app gets from DI. Ogooreck creates no topics, queues or exchanges: the app or its AppHost creates them, or, as in these tests, the broker fixture.

**When the tests start the app more than once.** If your app consumes no messages, or a test run starts it once, skip this. Each specification starts its own copy of the app, so a class fixture used by three test classes starts three copies. Each copy runs its own consumers. When two copies read the same Kafka consumer group or the same RabbitMQ queue, the broker gives each message to only one of them, so a test can wait for a message the other copy handled. Give each copy its own group or queue name through the app's settings, for example `.UseSetting("Kafka:ShippingGroupId", $"shop-shipping-{Guid.NewGuid():N}")`, and make sure whatever creates your queues creates that name too. The Marten specification above does the same for data, with a new schema for each copy. The Kafka and RabbitMQ samples start the app once, so they keep fixed names.

A consumer the plugin can't wait for, such as a loop that hands messages to other tasks, needs your own catch-up: `CatchUp(ct => ...)` runs after each step, and `CatchUp((step, ct) => ...)` wraps it. Give it to one test with `api.With(spec => spec.CatchUp(...))`, which runs on the same app with the test setup changed. To report what it waits on, write it as a class: an `ICatchUp` runs after each step, and an `IStepTracker` wraps it. Each gets a `CatchUpContext` with the `Token` that stops it at the deadline, the `TimeLeft` until then, and `NotCaughtUp(consumer, progress)` and `CaughtUp(consumer)` for the deadline message. It also reports each message a consumer failed on: `Skipped(consumer, message, error)` when the tool moved past it, so the step goes on and lists the skip on its `catch-up` span, and `Failed(consumer, message, error)` when the tool stays on it, so the step fails at once with "<consumer> failed on <message>: <error>", unless Then expects it with `ExpectConsumerFailure(message)`.

#### Messages from other systems, actions and time

`Publish(...)` puts messages on the app's bus, as another module or system would. Wolverine configures publishing automatically; Kafka and RabbitMQ configure it with `PublishingTo(...)` as shown above. Use it in Given to establish state or in When to test how the app reacts. `Action(ctx => ...)` runs any code, such as advancing a fake clock:

snippet: WolverinePublish

snippet: WolverineAction

#### Custom publishers and appenders

Publishing and appending are core specification hooks, independent of the recording and catch-up plugins. `Publishing(...)` and `AppendingToStream(...)` take a function you already have. For a service registered in the app's DI container, `PublishingWith<TPublisher>(...)` and `AppendingToStreamWith<TAppender>(...)` resolve it in a new async scope per step and await its disposal after the step. `api.With(...)` overrides the existing function on the same running app.

The callback receives the whole `PublishRequest` or `AppendToStreamRequest`, including the step's `Traceparent`, and the cancellation token. It controls batching, native message options, routing and append transactions. The plugins still record the results and catch up after the step.

Core Ogooreck also defines two contracts: `IMessagePublisher`, with `Publish`, and `IStreamAppender`, with `AppendToStream`. `PublishingWith<IMessagePublisher>()` and `AppendingToStreamWith<IStreamAppender>()` use them without a callback. The plugins build on them. Wolverine registers its `IMessagePublisher` and Marten its `IStreamAppender`, each only when the app hasn't registered its own. The Kafka and RabbitMQ `Publish(...)` steps use the app's `IMessagePublisher` when it has one, and their own publisher otherwise. So to publish your app's way and keep the plugin, register your adapter in the app's services, for example `services.AddScoped<IMessagePublisher, ShopPublisher>()`.

The Kafka and RabbitMQ plugins also register `IKafkaPublisher` and `IRabbitMQPublisher`, for a test that publishes to another topic or exchange than the one given to `PublishingTo(...)`. They use the settings of the plugin in the app's setup:

snippet: KafkaPublishToTopic

Here `EventPublisher` is the sample app's own DI service. It takes the exchange and routing rules from the app's configuration, so the test doesn't repeat them:

snippet: RabbitMQPublisherOverride

The same hook works with the Kafka sample's publisher:

snippet: KafkaPublisherOverride

An appender override can use Marten's native session API while retaining the plugin's event recording and projection catch-up:

snippet: MartenAppenderOverride

#### Message headers

The Kafka and RabbitMQ plugins read the recommended headers without any setup: `messageType`, `messageId`, `correlationId`, `causationId` and `traceparent`. An app with other header names passes its own `MessageHeaders` to `Headers(...)`.

#### Eventually

Use `Eventually(request)` only for an app with no idle signal, for example a read model that a background job updates. It re-sends the When request while its response expectations fail, until they pass or the deadline passes:

snippet: WolverineEventually

### Trace context ties everything to the test

Each step gets a new W3C `traceparent`. Ogooreck sends it with every request and passes it to actions (`ctx.Traceparent`) and publish functions. The app must carry it into the messages and events it writes, as a `traceparent` header. ASP.NET Core already starts the request's `Activity` from it, so the app reads `Activity.Current.Id` when it publishes, as the Kafka, RabbitMQ and Marten samples do.

Ogooreck counts a message or an event as the When step's only when it carries the When step's trace id. Messages of the Given steps, of other tests on the same broker, and late arrivals don't count. That makes parallel tests against a shared broker and database safe. When `ExpectPublished` finds no message that the app did publish, check that the message carries the `traceparent` header.

### Traces and metrics

`ExpectTrace` checks that the spans of the test's steps contain a span tree. `ExpectCorrelatedTrace` checks that all spans of a trace carry the same correlation id:

snippet: ApiTrace

`ExpectMetric` checks how much a counter grew since the baseline that Ogooreck takes after the Given steps:

snippet: ApiMetric

For an app in process, `ExpectTrace` and `ExpectMetric` make the When step wait until no span of the test's steps is open, then check once, so a wrong expectation fails at once. When a span never ends, the step fails at the deadline naming it, for example `spans of the When action: 1 open: handle OrderPlaced.` A background worker that records a metric outside any request needs a catch-up that waits for it.

Measurements without a trace id can't be tied to a test: observable instruments, counters recorded outside any request's activity, and anything that arrives over OTLP. Filter them by a tag unique to the test, as the `cart.id` tag above, or run those tests serially.

### Writing a plugin

A plugin implements `ISpecificationPlugin`. Its `Register` method adds services to the test host, recorders (`Recording`, `Appending`), catch-up, a publish function (`Publishing`) and an append function (`AppendingToStream`):

A recorder's catch-up can be an `ICatchUp` or an `IStepTracker`, so it reports per consumer how far it got. `Starting(ICatchUp)` adds a start that reports its progress the same way; a plugin start runs under the specification's deadline, from the start of the plugin start, and fails the first step with "plugin <name> didn't start within <deadline>" and that progress.

snippet: FakeClockPlugin

For another messaging tool, decorate the app's own service with `services.Decorate<TService>(...)`, record its calls with `CallRecorder.Wrap(...)`, and read the recommended headers with `MessageReader`. A plugin that publishes or appends can register its `IMessagePublisher` or `IStreamAppender` with `TryAdd`, as the Wolverine and Marten plugins do, so an app can replace it with its own.

### Apps out of process (Aspire)

An app that runs in another process exports its telemetry over OTLP. `OtlpReceiver` is an OTLP/HTTP endpoint in the test: start it first and pass its `Endpoint` to the app. It passes everything it receives on to the endpoint the tests export to, so the app's spans also show up next to the test's:

snippet: AspireSpecification

snippet: AspireTest

Over OTLP, data arrives in periodic exports, so an increase from a Given step can arrive after the When step's baseline. Tag such metrics with something only the When step touches, or start the receiver with `WaitForMetricsExport = true`, which waits for the next export before the baseline and, when Then has `ExpectMetric`, after the When step, naming each process it still waits for; `ExpectMetric` then checks once. Other processes may export to the receiver too: when Aspire starts the app with `dotnet run`, the .NET 11 SDK's `dotnet` CLI reads the same `OTEL_*` variables and sends its own metrics. The receiver waits for each process that is exporting, so they don't hide the app's export; set `ServiceName` to the app's `service.name` to wait only for the app.

### Other test frameworks and F#

Ogooreck throws its own `AssertionException`, so it works with any test framework, for example NUnit:

snippet: NUnitTest

From F#, open `Ogooreck.API.ApiSpecification` as a type:

snippet: FSharpApiTest

## How to test with Given / When / Then

Ogooreck follows Behaviour-Driven Design (BDD). [Dan North introduced it](https://dannorth.net/introducing-bdd/) with a few ideas: test names should be sentences, "behaviour" is a more useful word than "test", requirements are behaviour too, and acceptance criteria should be executable. A test describes one behaviour of the system, in the words of the business, and checks it. BDD is [more than tests](https://event-driven.io/en/behaviour_driven_design_is_not_about_tests/): the same behaviour should show in the design and the code, and the tests are where you can run it.

Ogooreck isn't a BDD framework with its own language. Steps and expectations are plain C# and F#, and they keep the terms of what they do, such as an HTTP request or a published message, so you don't translate between a test and what it checks.

Each behaviour has the same shape:

- **Given** what already happened: the facts that make up the state before the action.
- **When** one action: the behaviour you describe.
- **Then** what that action caused, as someone outside the code sees it.


The facts and the results change with what you test:

| Test | Given | When | Then |
|---|---|---|---|
| Business logic, with `DeciderSpecification` or `HandlerSpecification` | the events recorded for the entity, or its state | a command | the new events or state, or the exception |
| API, with `ApiSpecification` | requests that clients sent, events in the app's streams, messages from other systems | one request, message or action | the response, the messages the app published, the events it appended, which caused which, its traces and metrics |
| Read model, with `ApiSpecification` | events in the app's streams | a request that reads the view | the response |

### Behaviour-driven practices

Dan North's [Introducing BDD](https://dannorth.net/blog/introducing-bdd/) and [What's in a Story?](https://dannorth.net/blog/whats-in-a-story/) give the practices that make a Given / When / Then test describe behaviour, not only run code:

- **Start from the next most important behaviour the system doesn't have**, write it down as a sentence, and write the test before the code. That answers where to start and how much to test: one behaviour, as much as one sentence can say.
- **Name the test after the behaviour, in the words of the business**: `PlacingAnOrder_ShipsIt` or `ConfirmingACart_WithAnOutdatedVersion_IsRejected`, not `PostOrders_Returns201`. Use the same words as the code and the domain experts, so nobody translates between them.
- **Group the scenarios of one activity** in one test class, such as `ShippingApiTests` for shipping, and let the names say what's different between them: lined up, `PlacingAnOrder_ShipsIt` and `PlacingAnOrder_ForAnEmptyCart_IsRejected` differ only by the context and the outcome. When a class has more than about five or six scenarios, split it along business lines, not technical ones.
- **Give all of the context the behaviour needs, and no more.** An extra Given distracts the reader; a missing one is an assumption, and the test can then pass or fail for a reason it doesn't show.
- **Let the When step describe the feature**, usually with one request, message or action. The scenarios of a feature share their When and differ in their Givens and Thens.
- **Check every outcome that matters**, the negative ones included, such as "nothing was shipped" or "the order wasn't charged". A forgotten outcome is a behaviour nobody checks.
- **Reuse the fragments.** Write each request, message and scenario once, as steps and [scenarios](#scenarios) named in business terms, so a new test reads as a new sentence made of known words.
- **When a name doesn't fit one sentence, the behaviour probably belongs elsewhere**, for example in a smaller piece of business logic with its own tests.
- **When a test fails, ask what changed.** You introduced a bug: fix the code. The behaviour moved: move the test. The behaviour is no longer wanted: delete the test. A name that says what the system should do makes that choice easy.

### Where each check belongs

Business rules belong in business logic tests. They run in memory without the app, so they're fast enough to cover every rule and edge case, such as a cart that's already confirmed or a quantity that's too big.

Test at the connection points, where the parts of a system meet and where production behaviour shows: the API, the messages and the events. That's Martin Thwaites' [outside-in approach](https://www.infoq.com/news/2024/04/qcon-london-outsidein-testing/): start from the requirement, write the test against those connection points first, then the code. Replace only what you don't own, such as a third-party service.

API tests check what business logic tests can't. A lot can go wrong between the request and the business logic: the request mapping or validation may fail, and middleware such as authorization can say no. API tests also check the HTTP contract (status, headers, problem details) and the wiring to the event store and the bus. Write them for the important scenarios of each endpoint and for each message flow, not for every business rule again.

Tests of an app out of process, such as one Aspire starts, check a few journeys with the real infrastructure, through the API only. How you split your tests between the levels is your call; the shape stays the same.

### Choosing the Given

Set up the state the way it comes about in production. The setup is what makes a test believable, and each way has a cost:

- **Requests**, when clients create the state through the [app's API](#requests-as-steps). The setup goes through the same validation and handlers as in production, and it survives changes to how the app stores its data. It costs a full flow per step, and it can only reach the states the API allows. A test of an app out of process sets up with requests only.
- **Events**, with [`AppendToStream(...)`](#marten), when the app is event-sourced. Its history is its state, so state the history. It's short and exact, and it reaches states the API can't create any more, such as events of an older version. The test then depends on the event schema, and the events must be ones the app really writes. The business logic tests prove which events a command produces.
- **Messages**, with [`Publish(...)`](#messages-from-other-systems-actions-and-time), when the state comes from another module or system that the app listens to.
- **Actions**, with [`Action(...)`](#messages-from-other-systems-actions-and-time), for what's outside the app, such as the time.

Never write into the app's database or call its services from a test. That's a state production can't reach, and it skips the code the test should prove.

An empty Given, `Given()`, is for the initial state only: the first request on nothing, such as adding the first product to a new cart or reading a cart that doesn't exist. Most behaviour happens in a state, such as confirming a cart that has products or shipping a paid order, so most tests start from Given steps that build that state. When a test with an empty Given checks a rule about an existing state, it builds that state in When, where it doesn't belong, or it doesn't test the rule at all.

### Deterministic test data

A test can only state exact results when it controls every input that could change between runs. That starts in the code, not in the test: structure commands so the business logic decides from nothing but the command and the state.

- **Resolve the inputs at the edge.** The endpoint or the command handler reads the time, generates or receives the ids and looks up values from other systems, such as a price. It passes them into the command, or into the decider as a dependency, as the [BankAccount decider](#decider-and-command-handling-tests) takes `now` and Emmett's commands carry `metadata.now`. The business logic stays a function of the command and the state, so its tests pass a known `now` and expect the exact events, such as `BankAccountOpened(..., now, 1)`.
- **Let the client name what it creates**, where the API allows it, as `OpenBankAccount` carries the account id. The test then knows the stream id, the event and the response it checks, without reading them back.
- **Keep the edge replaceable.** Register the clock and the clients of other systems in the app's services, so the test host can swap them, and the API test controls the same inputs the business logic test passes in.

Then control those inputs in each test:

- **Ids.** Give each test new ids, kept in its fields, so tests don't share data and the test knows every id it checks. For an id the server generates, read it from the earlier response with [`ctx.CreatedId()`](#using-data-from-results-of-the-previous-steps) instead of guessing it.
- **Time.** Let the app read the time from an injected `TimeProvider`, replace it in the test with a `FakeTimeProvider`, and move it with `Action(...)`, as the [fake clock plugin](#writing-a-plugin) does. Then check the exact timestamp, never the current time with a tolerance.
- **What you don't own.** Replace a price list, an exchange rate or another third-party service with a fixed answer in the test host, through [`WithWebHostBuilder(...)`](#setting-up-the-app), so the test states the result it causes.
- **Random values.** Generate them in the test, so it knows them, or keep them out of the checks: `Body` checks only the fields you give.

A test with these inputs gives the same result on every run, alone or beside others, and its Then can say exactly what the behaviour produces.

### What Then checks

Then lists the expectations of the When step. They run in order, and the first one that fails fails the test with a message that names the step, what it expected and what it found. Pick the expectation by the outcome the behaviour promises:

| Outcome | Expectation |
|---|---|
| The status and body of the response | [`ExpectResponse(OK, Body(new { ... }))`](#get). `Body` matches the fields you give and allows others; array order and length matter. |
| The response headers | [`Location(...)`, `ETag(WeakETag(version))` and `Headers(...)`](#get) inside `ExpectResponse`. |
| A redirect or an HTML page | [`RedirectsTo(...)` and `HtmlContaining(...)`](#redirects-and-pages) inside `ExpectResponse`. Ogooreck doesn't follow redirects, so the test sees what the app answered. |
| Something no check above covers | `Satisfying(response => ...)` inside `ExpectResponse`, with your own assertion. |
| A rejected request | [`ExpectError(status, ...)`](#errors), with the problem details the client gets, field by field. |
| The messages the app published | [`ExpectPublished(...)`](#messages-and-catching-up): exactly these, in this order. `ExpectNothingPublished()` when the behaviour publishes nothing. |
| The events the app appended | [`ExpectAppended(...)`](#marten) and `ExpectNothingAppended()`, the same way. |
| Which message or event caused which | [`ExpectCausation(Published(message, Sent(command)))`](#kafka), with `Published`, `Sent` and `Appended` as its nodes. |
| A consumer that failed on a message | [`ExpectConsumerFailure(message)`](#messages-and-catching-up): the consumer failed on it and its tool stays on it. The When step then accepts that failure instead of failing at once. |
| A consumer that skipped a message | [`ExpectConsumerSkip(message)`](#messages-and-catching-up): the consumer failed on it and its tool moved past it, for example to a dead letter queue. |
| The spans the app produced | [`ExpectTrace(...)`](#traces-and-metrics), and `ExpectCorrelatedTrace()` for one correlation id across a trace. |
| A metric the app changed | [`ExpectMetric(...)`](#traces-and-metrics): how much a counter grew since the Given steps. |
| The new events, state or failure of business logic | [`Then(events...)`](#business-logic-testing), `Then(state)`, `Then(assertions...)` or `ThenThrows<TException>(...)`. |

Telemetry is an output of the app too: alerts, dashboards and whoever investigates a problem in production rely on it. When they need a span or an attribute, such as the strategy the app picked, check it with `ExpectTrace`, so a change that drops it fails a test, and the code is observable by design.

When the app has several recorders, such as Kafka and Marten, name one with `ExpectPublishedIn(...)` or `ExpectAppendedIn(...)`. For a read model that a background job updates with no idle signal, wrap the When request in [`Eventually(...)`](#eventually), so Ogooreck sends it again until the expectations pass.

### Rules for Then

- **Check what the When step caused, never what Given did.** Given is the setup, not the behaviour, so Ogooreck leaves the messages and events of Given steps out of `ExpectPublished` and `ExpectAppended`. Don't publish or append in Given and then look for those messages in Then, or check that they're absent: that checks Ogooreck, not your app, and Ogooreck's own tests already cover it. If the app's reaction to a message is the behaviour, publish the message in When.
- **Check the app's reaction, not your input.** When the When step publishes `OrderPlaced`, the result is what the app did with it: the `ShipOrder` it sent, checked with `ExpectPublished(...)` or with `ExpectCausation(Published(new OrderPlaced(...), Sent(new ShipOrder(...))))`. A check that `OrderPlaced` was published only tests the test.
- **One When per test.** If a scenario needs two actions, the first one is part of Given.
- **Check through the doors a client uses**: the response, the messages and events that leave the app, or a read through the API. Not the app's tables or services, so the test survives a change of how the app stores its data.
- **List the whole reaction.** `ExpectPublished` and `ExpectAppended` are exact. So the test shows everything the action caused, and when the app starts publishing something new, the test fails and you decide whether that's intended.
- **Check errors as the client gets them**, with `ExpectError` and the problem details, not with an exception type.
- **Check what the behaviour promises, and only that.** A test that also checks every header and field breaks on unrelated changes, and its name no longer says what it checks.

### Independent and fast tests

- Give each test new ids, so tests share one app and one database and run in parallel. Never rely on data from another test.
- Don't add sleeps, polling or retries. Ogooreck [catches up](#what-each-plugin-waits-for) after each step. Use `Eventually` only for an app with no idle signal.

The [Testing Event Sourcing, Emmett edition](https://event-driven.io/en/testing_event_sourcing_emmett_edition/) article explains the same approach in TypeScript.

## Exporting the traces of tests

Ogooreck traces each test with the `Ogooreck` `ActivitySource`: a `Ogooreck Given/When/Then` span with the test's method, file and line, and below it `Before` (starting the app and its plugins), each step with its catch-up, and `Then` with each expectation. Every one of these spans names its test in `test.case.name`, the OpenTelemetry attribute for a test case, so a span still names its test when its run never ended, for example in a test that hangs. Each step's span carries the trace id of the requests it sent, so you can follow the step into the app's spans. The `Ogooreck` meter records how long runs, app starts, steps, catch-ups and expectations take.

### Tests with the app in process

Set `OTEL_EXPORTER_OTLP_ENDPOINT` when you run the tests, and Ogooreck sends the spans of the test process there: the steps, the requests they send, and the spans of an app started with `For<Program>()`, along with the `Ogooreck` meter. Any OTLP backend works, such as the Aspire dashboard, Jaeger or an OpenTelemetry Collector. You add no code and no package:

```shell
OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4317 dotnet test
```

The service is named after the test project unless `OTEL_SERVICE_NAME` is set. Ogooreck reads the other standard variables too, such as `OTEL_EXPORTER_OTLP_PROTOCOL`, `OTEL_EXPORTER_OTLP_HEADERS`, and the separate `OTEL_EXPORTER_OTLP_TRACES_ENDPOINT` and `OTEL_EXPORTER_OTLP_METRICS_ENDPOINT`. The [MCP server](#mcp-server) sets the endpoint for you.

What Ogooreck does behind that:

- It starts sending when the test process starts, before the first test, so a test that doesn't use Ogooreck has its spans sent too. The package adds a [startup hook](https://github.com/dotnet/runtime/blob/main/docs/design/features/host-startup-hook.md) to the test project's runtime settings for that.
- It sends spans every 50 ms and metrics every second, so a test that hangs still leaves its spans behind. `OTEL_BSP_SCHEDULE_DELAY` and `OTEL_METRIC_EXPORT_INTERVAL` change that.
- An app started with `For<Program>()` runs in the test process, so Ogooreck already sends its spans. If the app also exports them through its own OpenTelemetry setup, each span would arrive twice, so Ogooreck starts the app with `OTEL_SDK_DISABLED=true`. That turns off all of the app's own OpenTelemetry setup during the tests. If a test checks what that setup collects, set `OGOORECK_OTLP_EXPORT=false`: Ogooreck then sends nothing, and the app's setup stays on.
- While it sends, Ogooreck listens to every `ActivitySource`. Code that behaves differently when its `ActivitySource` has a listener can pass with the export on and fail without it.

### Apps in their own process

When Aspire starts the app, the app runs in its own process and sends its own spans. They still belong to the test: Ogooreck sends a `traceparent` header with each request, so the app's spans carry the step's trace id and sit under the step that sent the request. They only need to reach the same place as the test's spans:

1. Start an `OtlpReceiver` in the test, as in [Apps out of process](#apps-out-of-process-aspire). `ExpectTrace` and `ExpectMetric` read the app's spans from it, and it passes them on to the endpoint the tests export to, when that endpoint takes OTLP over HTTP (`OTEL_EXPORTER_OTLP_PROTOCOL=http/protobuf`), as the MCP server's does.
2. In the AppHost, give the app the receiver's `Endpoint` as `OTEL_EXPORTER_OTLP_ENDPOINT`, and `http/protobuf` as `OTEL_EXPORTER_OTLP_PROTOCOL`. Without it, Aspire sends the app's spans to its dashboard, and neither the tests nor the MCP server see them.
3. Give the app its own OpenTelemetry export, such as the one in Aspire's ServiceDefaults.

### In CI

In CI, run an OpenTelemetry Collector that writes the spans to a file, and upload the file when a run fails. This repository's .NET workflow does that with this config:

snippet: .github/otel-collector.yaml

This repository's build runs the tests through the [MCP server](#mcp-server), which forwards the spans it receives to the endpoint it was started with. It uploads one artifact per target framework. Download the file of a failed run with `gh run download <run id> --name spans-net11.0`, and read it with the MCP server's `ogooreck_import_spans` tool.

## MCP server

`Ogooreck.Mcp` is an [MCP](https://modelcontextprotocol.io) server that runs .NET tests for coding agents and explains each failure with the spans of the test, Ogooreck and the tested app. Install it as a dotnet tool:

```shell
dotnet tool install --global Ogooreck.Mcp
```

Then add it to your agent's config, for example `.mcp.json` for Claude Code:

```json
{
  "mcpServers": {
    "ogooreck": { "command": "ogooreck-mcp" }
  }
}
```

The same for Codex in `.codex/config.toml`:

```toml
[mcp_servers.ogooreck]
command = "ogooreck-mcp"
```

And for OpenCode in `opencode.json`:

```json
{
  "$schema": "https://opencode.ai/config.json",
  "mcp": {
    "ogooreck": { "type": "local", "command": ["ogooreck-mcp"], "enabled": true }
  }
}
```

The server sets `OTEL_EXPORTER_OTLP_ENDPOINT` for the test run and receives the spans, which Ogooreck [exports by itself](#tests-with-the-app-in-process), so a test project with the app in process needs no setup. An app in its own process needs its export pointed at the tests, as [described above](#apps-in-their-own-process). Its tools:

| Tool | What it does |
|---|---|
| `ogooreck_test_run` | Runs a test project, VSTest or Microsoft.Testing.Platform, or a whole solution in one `dotnet test --solution`, with extra arguments such as a filter or `--framework`. Returns the status, the counts, the frameworks the tests ran on, the slowest tests, build errors, errors the runner reported outside the tests, such as a fixture whose cleanup failed, and each failed test with its message, the file and line of its When step and the span id of its run. `repeat` and `repeatFor` run it until the first failure, at most that many times or for that many seconds, for a flaky test, and `repeatUntil` stops only at a failure that matches; `hangTimeout` stops a run once its tests have sent no span for that many seconds after their first Ogooreck span, on VSTest and Microsoft.Testing.Platform alike, and names the hung test and the spans that never ended; each of the slowest tests says in `SpanSeconds` how much of its time its spans cover; `coverage` names a library and returns its uncovered lines and partly covered branches per file, collected with coverlet, in Release the same as the build counts, and `--coverlet` in the arguments returns instead the coverage of every library that the test projects' own coverlet settings collect; `coverageFiles`, `coverageTop` and `coverageSort` pick which files it lists and in what order. Every run saves its spans to a JSON file of its own, named in `SpansFile`. |
| `ogooreck_test_spans` | The span tree of a test: Before, Given, When and Then with their catch-ups and expectations, and the app's spans under them. |
| `ogooreck_scenario_diagram` | A Mermaid sequence diagram of a test's steps and the messages they caused, one per test process, so a test run on two frameworks gets two. |
| `ogooreck_find_spans` | Searches the spans by name, error or attribute, and returns each with its span id. |
| `ogooreck_concurrent_spans` | What else ran during a span, also in other tests, for races. The span is picked by name or by its span id. |
| `ogooreck_slowest_steps` | The slowest steps, catch-ups, app starts and expectations. |
| `ogooreck_critical_path` | What the time of the run, or of one test, went on: the chain of spans that ended last, one after another, as the critical path in Jaeger, Grafana Tempo and Uber's CRISP, and the time that no span covers, such as a build, a process start or a wait for a lock. |
| `ogooreck_export_spans` | Writes all spans to a JSON file, to keep the run. |
| `ogooreck_import_spans` | Reads back the spans of an earlier run, such as a CI run's `spans.json`, the `SpansFile` of a test run, a file of `ogooreck_export_spans` or a Collector's file, for the other tools. |

## Troubleshooting tests

Start from the failure message and the spans, not from the code. The [MCP server](#mcp-server) runs the tests with the export on and answers the questions below; without it, [export the spans](#exporting-the-traces-of-tests) to any OTLP backend and look for the same things.

**A failing test.** The message names the step, such as `When request POST /carts/{id}/orders`, what it expected, what it found, and the response body or the numbered list of messages. The span tree of the test (`ogooreck_test_spans`) shows each step with the app's spans under it, so you see which request, handler or catch-up went wrong. When `ExpectPublished` doesn't see a message the app did publish, the message usually lacks the `traceparent` header.

**A slow test or run.** Ask what Martin Thwaites [asks of tests](https://www.honeycomb.io/blog/monitoring-unit-tests-opentelemetry): which test takes longest, does it always take that long, what makes it long, and did the tests run in parallel?

- `ogooreck_test_run` lists the slowest tests, each with `SpanSeconds`, the part of its time its spans cover.
- `ogooreck_critical_path` shows the chain of spans that set the time of the run, or of one test, and the time no span covers, such as a build, an app start or a wait for a lock. Work off that path doesn't make the run shorter.
- `ogooreck_slowest_steps` lists the slowest steps, catch-ups, app starts and expectations, and `repeat` with a filter shows whether the time is stable.
- The usual causes are an app started for each test class instead of one shared fixture, a catch-up waiting for a consumer's next poll, such as Kafka's `fetch.wait.max.ms`, and work without spans. Add a span for time nothing explains before you guess.

**A flaky test.** Run it with `repeat`, or `repeatFor` in seconds, until it fails, and with `repeatUntil` to stop only at the failure you're after. `ogooreck_concurrent_spans` with the span id of the failed run lists what ran at the same time, in other tests too. The usual causes are data shared between tests, the real clock instead of a fake one, two copies of the app on one consumer group or queue, a message without `traceparent`, and a sleep where a catch-up belongs. [Deterministic test data](#deterministic-test-data) avoids most of them.

**A hanging test.** Run it with `hangTimeout`, for example 0.5. The run stops once the tests have sent no span for that long after their first Ogooreck span, on VSTest and Microsoft.Testing.Platform alike, and the result names the hung test and the spans whose parent never ended. A test without any Ogooreck span hung before its first step: use the runner's own hang dump for it.

**A test that passes here and fails elsewhere.** While Ogooreck exports spans, it listens to every `ActivitySource`, and code that behaves differently with a listener can pass with the export on and fail without it, so run it with plain `dotnet test` too. For a CI run, read the spans its Collector wrote with `ogooreck_import_spans`, as [In CI](#in-ci) describes.

## Agent skill

The Ogooreck package ships an [agent skill](https://agentskills.io), `skills/ogooreck-api-tests/SKILL.md`, that teaches coding agents how to write and debug Ogooreck tests, with the examples from this README. `dotnet restore` puts it in the NuGet cache next to the package, matching the version you use. NuGet's [`dotnet-package-skills`](https://github.com/NuGet/Client.Tools/tree/main/dotnet-package-skills) tool copies the skills of your project's packages to where agents read them:

```shell
dotnet tool install --global dotnet-package-skills --prerelease
dotnet-package-skills install --destination .claude/skills
dotnet-package-skills install
```

The first `install` is for Claude Code, which reads `.claude/skills`; the second copies to `.agents/skills`, which Codex and OpenCode read. After you upgrade Ogooreck, run `install` again to replace the copies with the new version's skill, and `dotnet-package-skills uninstall --stale` removes the skills of packages the project no longer references. The tool reads the project's direct package references, so run it in the test project that references Ogooreck.

## Support

Feel free to [create an issue](https://github.com/oskardudycz/Ogooreck/issues/new) if you have any questions or request for more explanation or samples. I also take **Pull Requests**! See [how to contribute](./CONTRIBUTING.md).

💖 If this tool helped you - I'd be more than happy if you **join** the group of **my official supporters** at:

👉 [Github Sponsors](https://github.com/sponsors/oskardudycz)

⭐ Star on GitHub or sharing with your friends will also help!

## Credits

Special thanks go to:
- Simon Cropp for [MarkdownSnippets](https://github.com/SimonCropp/MarkdownSnippets) that I'm using for plugging snippets to markdown,
- Adam Ralph for [BullsEye](https://github.com/adamralph/bullseye), which I'm using to make the build process seamless,
- [Babu Annamalai](https://mysticmind.dev/) that did a similar build setup in [Marten](https://martendb.io/) which I inspired a lot,

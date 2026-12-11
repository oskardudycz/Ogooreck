# Testing messaging and event stores

[Ogooreck](../README.md) · [Business logic](business-logic.md) · [API](api-testing.md) · **Messaging** · [Telemetry](telemetry.md) · [Given / When / Then](given-when-then.md) · [Agents](coding-agents.md) · [Reference](reference.md)

Much of what an app does happens after the request returns: a handler reacts to an event, a projection updates a view, a consumer reads from a topic. A plugin lets Ogooreck see that work. It records what the app publishes or appends, and after each step it waits until the app's consumers have processed what the step caused. Then the next step starts, and the expectations check the complete result.

You add a plugin with `Use(plugin)` in the specification. It wraps the services the app already registers, such as its Kafka producer or its Marten store, so the app itself doesn't change. Each plugin comes in its own package, so you add only the ones for the tools your app uses.

## Wolverine

```shell
dotnet add package Ogooreck.Wolverine
```

The plugin needs to know which types are your messages:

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

The specification uses it, with a [fake clock plugin](#write-a-plugin) for the tests that move time:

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

A message from another system is a step too. Here the payment provider confirms a payment, and the test checks the app's reaction:

<!-- snippet: WolverinePublish -->
<a id='snippet-WolverinePublish'></a>
```cs
[Fact]
public Task ConfirmingThePaymentOfAnOrder_MarksItPaid() =>
    api.Given(AddProduct(cartId, "socks"), CheckOut(cartId))
        .When(Publish(new PaymentConfirmed(cartId)))
        .Then([ExpectPublished(new OrderPaid(cartId))], ct);
```
<sup><a href='/src/dotnet/Ogooreck.Wolverine.Tests/Orders/OrdersApiTests.cs#L60-L68' title='Snippet source file'>snippet source</a> | <a href='#snippet-WolverinePublish' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

After each step, the plugin waits until Wolverine has handled, dead-lettered or forwarded every message the step caused. The [getting started](../README.md#getting-started) shows more Wolverine tests.

## Marten

```shell
dotnet add package Ogooreck.Marten
```

<!-- snippet: MartenPlugin -->
<a id='snippet-MartenPlugin'></a>
```cs
public static class EventStore
{
    public static readonly MartenPlugin Marten = new();
}
```
<sup><a href='/src/dotnet/Ogooreck.Marten.Tests/Fixtures/EventStore.cs#L5-L12' title='Snippet source file'>snippet source</a> | <a href='#snippet-MartenPlugin' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

The specification points the app at the test database. Each copy of the app gets its own schema, so copies don't see each other's data:

<!-- snippet: MartenShopApi -->
<a id='snippet-MartenShopApi'></a>
```cs
public class ShopApi(PostgresDatabase database): ApiSpecification<Program>(
    factory => factory.WithWebHostBuilder(builder => builder
        .UseSetting("ConnectionStrings:Marten", database.ConnectionString)
        .UseSetting("Marten:Schema", $"shop_{Guid.NewGuid():N}")),
    spec => spec.Use(EventStore.Marten));
```
<sup><a href='/src/dotnet/Ogooreck.Marten.Tests/Fixtures/ShopApi.cs#L5-L13' title='Snippet source file'>snippet source</a> | <a href='#snippet-MartenShopApi' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

`ExpectAppended` checks the events the When step appended, and `ExpectCausation` which event caused which:

<!-- snippet: MartenExpectAppended -->
<a id='snippet-MartenExpectAppended'></a>
```cs
[Fact]
public Task CheckingOut_ConfirmsTheCartAndPlacesTheOrder() =>
    shop.Given(AddProduct(cartId, "socks"))
        .When(CheckOut(cartId))
        .Then([
            ExpectAppended(new CartConfirmed(cartId), new OrderPlaced(cartId))
        ], ct);

[Fact]
public Task CheckingOutAndShipping_AppendsOrderShippedCausedByOrderPlaced() =>
    shop.Given()
        .When(CheckOutAndShip(cartId))
        .Then([
            ExpectCausation(Appended(new OrderPlaced(cartId),
                Appended(new OrderShipped(cartId))))
        ], ct);
```
<sup><a href='/src/dotnet/Ogooreck.Marten.Tests/Orders/OrdersApiTests.cs#L15-L34' title='Snippet source file'>snippet source</a> | <a href='#snippet-MartenExpectAppended' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

After each step, the plugin waits until the async projections and subscriptions have processed the events the step appended, so a read right after a write sees it:

<!-- snippet: MartenProjectionCatchUp -->
<a id='snippet-MartenProjectionCatchUp'></a>
```cs
[Fact]
public Task AddingAProduct_ShowsItInTheCartProjection() =>
    shop.Given(AddProduct(cartId, "socks"))
        .When(GetCart(cartId))
        .Then([ExpectResponse(OK, Body(new { products = new[] { "socks" } }))],
            ct);
```
<sup><a href='/src/dotnet/Ogooreck.Marten.Tests/Orders/OrdersApiTests.cs#L46-L55' title='Snippet source file'>snippet source</a> | <a href='#snippet-MartenProjectionCatchUp' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

`AppendToStream(streamId, events...)` appends events directly, as a Given step or as the When step; the [API page](api-testing.md#set-up-the-state-with-events-messages-and-time) shows it. It supports Guid and string stream ids, as the app's Marten configuration sets them.

## Kafka

```shell
dotnet add package Ogooreck.Kafka
```

`Decorating()` wraps the app's `IProducer` and `IConsumer` registrations:

<!-- snippet: KafkaPlugin -->
<a id='snippet-KafkaPlugin'></a>
```cs
public static class Messaging
{
    public static readonly KafkaPlugin<string, string> Kafka =
        KafkaPlugin.Decorating().MessageTypes(typeof(OrderPlaced),
            typeof(CartConfirmed), typeof(ShipOrder), typeof(OrderPaid),
            typeof(StockChecked));
}
```
<sup><a href='/src/dotnet/Ogooreck.Kafka.Tests/Fixtures/Messaging.cs#L6-L16' title='Snippet source file'>snippet source</a> | <a href='#snippet-KafkaPlugin' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

The specification points the sample app at the test broker through the app's own settings. Point yours at the broker the way your app reads its settings. A low `fetch.wait.max.ms` on the app's consumers is worth copying: after each step, Ogooreck waits until each consumer polls again, and a poll can wait that long for new data.

<!-- snippet: KafkaShopApi -->
<a id='snippet-KafkaShopApi'></a>
```cs
public class ShopApi(KafkaBroker broker): ApiSpecification<Program>(
    factory => factory.WithWebHostBuilder(builder => builder
        .UseSetting("Kafka:BootstrapServers", broker.BootstrapServers)
        .UseSetting("Kafka:Topic", Topic)
        .UseSetting("Kafka:ShippingGroupId", "shop-shipping")
        .UseSetting("Kafka:Consumer:fetch.wait.max.ms", "10")),
    spec => spec.Use(Messaging.Kafka.PublishingTo(Topic)))
{
    public const string Topic = "shop";
}
```
<sup><a href='/src/dotnet/Ogooreck.Kafka.Tests/Fixtures/ShopApi.cs#L6-L19' title='Snippet source file'>snippet source</a> | <a href='#snippet-KafkaShopApi' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

Checking out publishes `CartConfirmed` and `OrderPlaced`. The app's shipping consumer reads `OrderPlaced` and publishes `ShipOrder`. The plugin waits until that consumer has read up to the end of the topic, so the test sees both messages, and the next step sees the order shipped:

<!-- snippet: KafkaCatchUp -->
<a id='snippet-KafkaCatchUp'></a>
```cs
[Fact]
public Task CheckingOut_ShipsTheOrder() =>
    shop.Given()
        .When(CheckOut(cartId))
        .Then([
            ExpectPublished(new CartConfirmed(cartId), new OrderPlaced(cartId),
                new ShipOrder(cartId)),
            ExpectCausation(Published(new OrderPlaced(cartId),
                Sent(new ShipOrder(cartId))))
        ], ct);

[Fact]
public Task ViewingACheckedOutCart_ShowsItShipped() =>
    shop.Given(CheckOut(cartId))
        .When(GetCart(cartId))
        .Then([ExpectResponse(OK, Body(new { cartId, shipped = true }))], ct);
```
<sup><a href='/src/dotnet/Ogooreck.Kafka.Tests/Shipping/ShippingApiTests.cs#L15-L34' title='Snippet source file'>snippet source</a> | <a href='#snippet-KafkaCatchUp' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

`PublishingTo(topic)` in the specification lets a step publish a message as another system would. In Given it builds the state that the next request reads; in When the test checks how the app reacts:

<!-- snippet: KafkaPublishSetup -->
<a id='snippet-KafkaPublishSetup'></a>
```cs
[Fact]
public Task ViewingACartAfterItsOrderWasPublished_ShowsItShipped() =>
    shop.Given(Publish(new OrderPlaced(cartId)))
        .When(GetCart(cartId))
        .Then([
            ExpectResponse(OK, Body(new { cartId, shipped = true }))
        ], ct);

[Fact]
public Task PublishingAnOrderPlaced_SendsShipOrder() =>
    shop.Given()
        .When(Publish(new OrderPlaced(cartId)))
        .Then([
            ExpectCausation(Published(new OrderPlaced(cartId),
                Sent(new ShipOrder(cartId))))
        ], ct);
```
<sup><a href='/src/dotnet/Ogooreck.Kafka.Tests/Shipping/ShippingApiTests.cs#L36-L55' title='Snippet source file'>snippet source</a> | <a href='#snippet-KafkaPublishSetup' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

`Publish(...)` produces through the app's own producer, as JSON, with the step's trace context and the [recommended headers](#message-headers). Use `PublishingTo(topic, key)` when your app needs a Kafka key. The topic must exist: Ogooreck creates no topics.

For an app running in another process (for example under Aspire), use `KafkaPlugin.Consuming(async () => bootstrapServers, ["orders"])` to record messages directly from the broker. Because it can't see the app's consumers, it has no catch-up: `ExpectPublishedIn(kafka.Published, ...)` passes once the expected messages arrive in order (allowing other messages between them), and `ExpectNothingPublished` cannot determine when the app is idle.

## RabbitMQ

```shell
dotnet add package Ogooreck.RabbitMQ
```

`Decorating()` wraps the app's `IConnection`:

<!-- snippet: RabbitMQPlugin -->
<a id='snippet-RabbitMQPlugin'></a>
```cs
public static class Messaging
{
    public static readonly RabbitMQPlugin RabbitMQ = RabbitMQPlugin.Decorating()
        .MessageTypes(
            typeof(CartConfirmed), typeof(OrderPlaced), typeof(ShipOrder));
}
```
<sup><a href='/src/dotnet/Ogooreck.RabbitMQ.Tests/Fixtures/Messaging.cs#L6-L15' title='Snippet source file'>snippet source</a> | <a href='#snippet-RabbitMQPlugin' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

<!-- snippet: RabbitMQShopApi -->
<a id='snippet-RabbitMQShopApi'></a>
```cs
public class ShopApi(RabbitMQBroker broker): ApiSpecification<Program>(
    factory => factory.WithWebHostBuilder(builder => builder
        .UseSetting("RabbitMQ:ConnectionString", broker.ConnectionString)
        .UseSetting("RabbitMQ:Exchange", "shop")
        .UseSetting("RabbitMQ:ShippingQueue", "shop-shipping")),
    spec => spec.Use(Messaging.RabbitMQ.PublishingTo("shop")));
```
<sup><a href='/src/dotnet/Ogooreck.RabbitMQ.Tests/Fixtures/ShopApi.cs#L5-L14' title='Snippet source file'>snippet source</a> | <a href='#snippet-RabbitMQShopApi' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

After each step, the plugin sends a probe through each queue the app consumes, and waits until the probe comes back and no handler is running:

<!-- snippet: RabbitMQCatchUp -->
<a id='snippet-RabbitMQCatchUp'></a>
```cs
[Fact]
public Task CheckingOut_ShipsTheOrder() =>
    shop.Given()
        .When(CheckOut(cartId))
        .Then([
            ExpectPublished(new CartConfirmed(cartId), new OrderPlaced(cartId),
                new ShipOrder(cartId)),
            ExpectCausation(Published(new OrderPlaced(cartId),
                Sent(new ShipOrder(cartId))))
        ], ct);

[Fact]
public Task ViewingACheckedOutOrder_ShowsItShipped() =>
    shop.Given(CheckOut(cartId))
        .When(GetOrder(cartId))
        .Then([ExpectResponse(OK, Body(new { status = "Shipped" }))], ct);
```
<sup><a href='/src/dotnet/Ogooreck.RabbitMQ.Tests/Shipping/ShippingApiTests.cs#L15-L34' title='Snippet source file'>snippet source</a> | <a href='#snippet-RabbitMQCatchUp' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

`PublishingTo(exchange)` lets a step publish to that exchange, with publisher confirms. The routing key is the message type's name unless you pass one:

<!-- snippet: RabbitMQPublishSetup -->
<a id='snippet-RabbitMQPublishSetup'></a>
```cs
[Fact]
public Task ViewingAnOrderAfterItWasPublished_ShowsItShipped() =>
    shop.Given(Publish(new OrderPlaced(cartId)))
        .When(GetOrder(cartId))
        .Then([
            ExpectResponse(OK, Body(new { status = "Shipped" }))
        ], ct);

[Fact]
public Task PublishingAnOrderPlaced_SendsShipOrder() =>
    shop.Given()
        .When(Publish(new OrderPlaced(cartId)))
        .Then([
            ExpectCausation(Published(new OrderPlaced(cartId),
                Sent(new ShipOrder(cartId))))
        ], ct);
```
<sup><a href='/src/dotnet/Ogooreck.RabbitMQ.Tests/Shipping/ShippingApiTests.cs#L36-L55' title='Snippet source file'>snippet source</a> | <a href='#snippet-RabbitMQPublishSetup' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

The exchange, the queues and their bindings must exist: Ogooreck creates none.

For an app that runs out of process (such as Aspire), use `RabbitMQPlugin.Consuming(connectionString, exchanges)` — it binds a temporary exclusive queue to those exchanges and records every routed message. Add `.QuietFor(...)` (and `.WaitingForQueues(...)` when the app consumes queues) to wait until the broker is quiet after each step, just as `KafkaPlugin.Consuming(...)` does with `.QuietFor(...)` and `.WaitingForGroups(...)`. When a flow spans several topics or exchanges whose arrival order varies, use `ExpectPublishedInAnyOrder(...)`.

## When a consumer fails on a message

What happens next depends on what the tool does with the message:

- **It tries the message again**, as Kafka does when it reads the record again, or RabbitMQ when it redelivers the message. After `ConsumerFailsAfter(attempts)` tries, 3 by default, the step fails at once with the consumer, the message and the error, instead of waiting for the deadline.
- **It moves past the message**, as Wolverine does when it moves the message to its dead letter queue. The step goes on, and its `catch-up` span lists the skipped message.

When the failure is the behaviour you test, check it in Then with your plugin. Each check names the consumer, so it passes only when that consumer failed:

- Wolverine: `Messaging.Wolverine.ExpectDeadLettered(message)` when Wolverine moved the message to its dead letter queue, and `Messaging.Wolverine.ExpectHandlerFailure(message)` when its error policy keeps retrying the message.
- Marten: `EventStore.Marten.ExpectProjectionSkipped<TView>(event)` when Marten skipped the event, as it does by default, and `EventStore.Marten.ExpectProjectionFailure<TView>(event)` when skipping is turned off and the projection stopped. A subscription that reports a critical failure, such as one that can't reach its broker, fails the step without an event, because Marten blames no event for it; to name the event, it reports `new ApplyEventException(@event, error)`.
- Kafka: `Messaging.Kafka.ExpectConsumerGroupFailure(group, message)`. Kafka consumers read a failed record again, so there is no skip to check.
- RabbitMQ: `Messaging.RabbitMQ.ExpectQueueConsumerRejected(queue, message)` when the consumer rejected the message without requeue, and `Messaging.RabbitMQ.ExpectQueueConsumerFailure(queue, message)` when RabbitMQ kept redelivering it.

A catch-up of [your own](#your-own-consumer) reports failed and skipped messages too. Check them with `ExpectConsumerFailure(message)` and `ExpectConsumerSkip(message)`, which pass whichever consumer failed on the message. `ExpectConsumerFailure()` passes for any consumer failure, also one that names no message.

When the deadline passes before the app catches up, the step fails with how far each consumer got, for example:

```text
When action: the app didn't catch up within 00:00:01. OrderStatus projection: processed up to event 118 of 120.
```

## When the tests start the app more than once

Each specification starts its own copy of the app, so a class fixture used by three test classes starts three copies, each with its own consumers. If two copies read the same Kafka consumer group or the same RabbitMQ queue, the broker gives each message to one of them, and a test can wait for a message that the other copy handled. Give each copy its own group or queue name through the app's settings, for example `.UseSetting("Kafka:ShippingGroupId", $"shop-shipping-{Guid.NewGuid():N}")`, as the Marten specification above does with the schema.

## Your own consumer

A consumer that no plugin knows, such as a background loop that hands work to other tasks, needs a catch-up of your own: `CatchUp(ct => ...)` runs after each step, and the next step waits for it. For one test, add it with `api.With(spec => spec.CatchUp(...))`, which keeps the same running app.

To report progress in the deadline message, write the catch-up as a class: an `ICatchUp` runs after each step, and an `IStepTracker` runs around it. Each gets a `CatchUpContext` with the `Token` that stops at the deadline, the `TimeLeft`, and `NotCaughtUp(consumer, progress)` and `CaughtUp(consumer)` for the message. It reports a failed message with `Failed(consumer, message, error)` or a skipped one with `Skipped(consumer, message, error)`, as [above](#when-a-consumer-fails-on-a-message), and a failure that is about no single message, such as a broker it can't reach, with `Failed(consumer, error)`.

## Your own publisher or appender

`Publish(...)` and `AppendToStream(...)` steps go through a function that the plugin configures. To publish or append the way your app does, register your adapter as the core contract, `IMessagePublisher` or `IStreamAppender`, in the app's services; the plugins use it when the app has one. Or set the function for a specification: `PublishingWith<TService>(...)` and `AppendingToStreamWith<TService>(...)` resolve a service of the app for each step, and the plugins still record the result and catch up:

<!-- snippet: RabbitMQPublisherOverride -->
<a id='snippet-RabbitMQPublisherOverride'></a>
```cs
[Fact]
public async Task ViewingAnOrderPublishedByTheAppsPublisher_ShowsItShipped()
{
    var id = Guid.NewGuid();
    await using var api = broker.App.With(spec => spec
        .PublishingWith<EventPublisher>(async (publisher, request, _) =>
        {
            foreach (var message in request.Messages)
                await publisher.Publish(message, request.Traceparent);
        }));

    await api.Given(Publish(new OrderPlaced(id)))
        .When(Fixtures.ShopRequests.GetOrder(id))
        .Then([
            ExpectResponse(System.Net.HttpStatusCode.OK,
                Body(new { status = "Shipped" }))
        ], ct);
}
```
<sup><a href='/src/dotnet/Ogooreck.RabbitMQ.Tests/Publishing/PublishingTests.cs#L16-L37' title='Snippet source file'>snippet source</a> | <a href='#snippet-RabbitMQPublisherOverride' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

`EventPublisher` is the sample app's own service, so the test reuses the app's exchange and routing rules.

## Write a plugin

A plugin implements `ISpecificationPlugin`. Its `Register` method can add services to the test host, a recorder of published or appended messages, a catch-up, a publish function and an append function. The fake clock of the shop needs only a service:

<!-- snippet: FakeClockPlugin -->
<a id='snippet-FakeClockPlugin'></a>
```cs
public sealed class FakeClock(DateTimeOffset now): ISpecificationPlugin
{
    private readonly FakeTimeProvider time = new(now);

    public void Advance(TimeSpan by) => time.Advance(by);

    public void Register(SpecificationPluginRegistration registration) =>
        registration.Services(services =>
            services.AddSingleton<TimeProvider>(time));
}
```
<sup><a href='/src/dotnet/Ogooreck.Wolverine.Tests/Fixtures/FakeClock.cs#L7-L20' title='Snippet source file'>snippet source</a> | <a href='#snippet-FakeClockPlugin' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

For another messaging tool, decorate the app's own service with `services.Decorate<TService>(...)`, record its calls with `CallRecorder.Wrap(...)`, read the recommended headers with `MessageReader`, wake waiting catch-ups without polling using `ChangeSignal`, and reuse `QuietCatchUp<T>` for out-of-process broker idle waits. Register an `IMessagePublisher` or `IStreamAppender` with `TryAdd`, as the Wolverine and Marten plugins do, so an app can still use its own.

## Message headers

The Kafka and RabbitMQ plugins read the recommended headers with no setup: `messageType`, `messageId`, `correlationId`, `causationId` and `traceparent`. An app with other header names passes its own `MessageHeaders` to `Headers(...)`.

## How messages are tied to a test

Each step gets a new W3C trace context. Ogooreck sends it as the `traceparent` header of each request, and passes it to actions and publish functions. ASP.NET Core starts the request's `Activity` from it, so the app carries it on when it reads `Activity.Current.Id` and writes it as the `traceparent` header of the messages and events it publishes.

Ogooreck counts a message or an event as the When step's when it carries the When step's trace id. That's why the messages of Given steps, of other tests on the same broker, and late arrivals from earlier tests stay out of `ExpectPublished` and `ExpectAppended`, and why tests can share a broker and a database in parallel. When `ExpectPublished` misses a message the app did publish, check that the message carries the `traceparent` header.

### Work that continues an earlier trace

Some work has no request of its own: a scheduler expires unpaid orders, a timer times out a payment. Apps often run it in the trace of the stream it changes, so that the stream's whole history reads as one trace. The shop's endpoint for expiring an order, called by a scheduler, starts its span under the `traceparent` stored with the order's last event:

<!-- snippet: ContinuingAnEarlierTrace -->
<a id='snippet-ContinuingAnEarlierTrace'></a>
```cs
app.MapPost("/orders/{cartId:guid}/expire", async (
    Guid cartId, IDocumentSession session, CancellationToken ct) =>
{
    var stream = await session.Events.FetchStreamAsync(cartId, token: ct);
    var lastEvent = stream[^1].GetHeader("traceparent")!.ToString()!;
    using var expiring = Jobs.StartActivity("expire order",
        ActivityKind.Internal, ActivityContext.Parse(lastEvent, null),
        links: [new ActivityLink(Activity.Current!.Context)]);

    session.SetHeader("traceparent", CurrentTraceparent());
    session.Events.Append(cartId, new OrderExpired(cartId));
    await session.SaveChangesAsync(ct);
    return Results.NoContent();
});
```
<sup><a href='/src/dotnet/Ogooreck.Sample.Marten/Orders/Configuration.cs#L42-L59' title='Snippet source file'>snippet source</a> | <a href='#snippet-ContinuingAnEarlierTrace' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

The test checks out a cart in the Given step and expires the order in the When step:

<!-- snippet: MartenContinuedWork -->
<a id='snippet-MartenContinuedWork'></a>
```cs
[Fact]
public Task ExpiringAnUnpaidOrder_AppendsOrderExpired() =>
    shop.Given(CheckOut(cartId))
        .When(ExpireOrder(cartId))
        .Then([ExpectAppended(new OrderExpired(cartId))], ct);
```
<sup><a href='/src/dotnet/Ogooreck.Marten.Tests/Orders/OrdersApiTests.cs#L36-L44' title='Snippet source file'>snippet source</a> | <a href='#snippet-MartenContinuedWork' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

Without the `links:` argument this test fails, because `ExpectAppended` finds no event. `OrderExpired` carries the trace of the Given step, which wrote the order's last event, so Ogooreck doesn't count it for the When step. The link points from the work's span to the current activity, which is the request the When step sent. Ogooreck counts for a step also the events and messages written under a span that links to the step's trace, or under a span below it. The rest of the earlier trace still doesn't count, so the Given step's `OrderPlaced` stays out of the When step's events.

The links can form a chain. A background worker that the step runs may start a new trace for each due order, linked to the step, and send a command from it. The command's handler may then continue the order's earlier trace, with a link to its own span. Ogooreck follows such links span by span: a span that links to a span already counted for the step counts too, with the spans below it. Only the spans the chain reaches count, so the earlier trace's own spans stay out.

The same holds for `ExpectPublished`, `ExpectTrace` and `ExpectMetric`, both in process and over OTLP.

## An app with no idle signal

Some apps give no way to know they're done, such as a read model that a scheduled job updates. For those, wrap the When request in `Eventually(...)`: Ogooreck sends it again while its response expectations fail, until they pass or the deadline passes.

<!-- snippet: WolverineEventually -->
<a id='snippet-WolverineEventually'></a>
```cs
[Fact]
public Task ReadingACheckedOutOrder_EventuallyShowsItPlaced() =>
    api.Given(AddProduct(cartId, "socks"), CheckOut(cartId))
        .When(Eventually(GetOrder(cartId)))
        .Then([ExpectResponse(OK, Body(new { status = "Placed" }))], ct);
```
<sup><a href='/src/dotnet/Ogooreck.Wolverine.Tests/Orders/OrdersApiTests.cs#L88-L96' title='Snippet source file'>snippet source</a> | <a href='#snippet-WolverineEventually' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

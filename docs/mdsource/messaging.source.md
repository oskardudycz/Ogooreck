# Testing messaging and event stores

[Ogooreck](../README.md) · [Business logic](business-logic.md) · [API](api-testing.md) · **Messaging** · [Telemetry](telemetry.md) · [Given / When / Then](given-when-then.md) · [Agents](coding-agents.md) · [Reference](reference.md)

Much of what an app does happens after the request returns: a handler reacts to an event, a projection updates a view, a consumer reads from a topic. A plugin lets Ogooreck see that work. It records what the app publishes or appends, and after each step it waits until the app's consumers have processed what the step caused. Then the next step starts, and the expectations check the complete result.

You add a plugin with `Use(plugin)` in the specification. It wraps the services the app already registers, such as its Kafka producer or its Marten store, so the app itself doesn't change. Each plugin comes in its own package, so you add only the ones for the tools your app uses.

## Wolverine

```shell
dotnet add package Ogooreck.Wolverine
```

The plugin needs to know which types are your messages:

snippet: WolverinePlugin

The specification uses it, with a [fake clock plugin](#write-a-plugin) for the tests that move time:

snippet: WolverineShopApi

A message from another system is a step too. Here the payment provider confirms a payment, and the test checks the app's reaction:

snippet: WolverinePublish

After each step, the plugin waits until Wolverine has handled, dead-lettered or forwarded every message the step caused. The [getting started](../README.md#getting-started) shows more Wolverine tests.

## Marten

```shell
dotnet add package Ogooreck.Marten
```

snippet: MartenPlugin

The specification points the app at the test database. Each copy of the app gets its own schema, so copies don't see each other's data:

snippet: MartenShopApi

`ExpectAppended` checks the events the When step appended, and `ExpectCausation` which event caused which:

snippet: MartenExpectAppended

After each step, the plugin waits until the async projections and subscriptions have processed the events the step appended, so a read right after a write sees it:

snippet: MartenProjectionCatchUp

`AppendToStream(streamId, events...)` appends events directly, as a Given step or as the When step; the [API page](api-testing.md#set-up-the-state-with-events-messages-and-time) shows it. It supports Guid and string stream ids, as the app's Marten configuration sets them.

## Kafka

```shell
dotnet add package Ogooreck.Kafka
```

`Decorating()` wraps the app's `IProducer` and `IConsumer` registrations:

snippet: KafkaPlugin

The specification points the sample app at the test broker through the app's own settings. Point yours at the broker the way your app reads its settings. A low `fetch.wait.max.ms` on the app's consumers is worth copying: after each step, Ogooreck waits until each consumer polls again, and a poll can wait that long for new data.

snippet: KafkaShopApi

Checking out publishes `CartConfirmed` and `OrderPlaced`. The app's shipping consumer reads `OrderPlaced` and publishes `ShipOrder`. The plugin waits until that consumer has read up to the end of the topic, so the test sees both messages, and the next step sees the order shipped:

snippet: KafkaCatchUp

`PublishingTo(topic)` in the specification lets a step publish a message as another system would. In Given it builds the state that the next request reads; in When the test checks how the app reacts:

snippet: KafkaPublishSetup

`Publish(...)` produces through the app's own producer, as JSON, with the step's trace context and the [recommended headers](#message-headers). Use `PublishingTo(topic, key)` when your app needs a Kafka key. The topic must exist: Ogooreck creates no topics.

For an app running in another process (for example under Aspire), use `KafkaPlugin.Consuming(async () => bootstrapServers, ["orders"])` to record messages directly from the broker. Because it can't see the app's consumers, it has no catch-up: `ExpectPublishedIn(kafka.Published, ...)` passes once the expected messages arrive in order (allowing other messages between them), and `ExpectNothingPublished` cannot determine when the app is idle.

## RabbitMQ

```shell
dotnet add package Ogooreck.RabbitMQ
```

`Decorating()` wraps the app's `IConnection`:

snippet: RabbitMQPlugin

snippet: RabbitMQShopApi

After each step, the plugin sends a probe through each queue the app consumes, and waits until the probe comes back and no handler is running:

snippet: RabbitMQCatchUp

`PublishingTo(exchange)` lets a step publish to that exchange, with publisher confirms. The routing key is the message type's name unless you pass one:

snippet: RabbitMQPublishSetup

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

snippet: RabbitMQPublisherOverride

`EventPublisher` is the sample app's own service, so the test reuses the app's exchange and routing rules.

## Write a plugin

A plugin implements `ISpecificationPlugin`. Its `Register` method can add services to the test host, a recorder of published or appended messages, a catch-up, a publish function and an append function. The fake clock of the shop needs only a service:

snippet: FakeClockPlugin

For another messaging tool, decorate the app's own service with `services.Decorate<TService>(...)`, record its calls with `CallRecorder.Wrap(...)`, read the recommended headers with `MessageReader`, wake waiting catch-ups without polling using `ChangeSignal`, and reuse `QuietCatchUp<T>` for out-of-process broker idle waits. Register an `IMessagePublisher` or `IStreamAppender` with `TryAdd`, as the Wolverine and Marten plugins do, so an app can still use its own.

## Message headers

The Kafka and RabbitMQ plugins read the recommended headers with no setup: `messageType`, `messageId`, `correlationId`, `causationId` and `traceparent`. An app with other header names passes its own `MessageHeaders` to `Headers(...)`.

## How messages are tied to a test

Each step gets a new W3C trace context. Ogooreck sends it as the `traceparent` header of each request, and passes it to actions and publish functions. ASP.NET Core starts the request's `Activity` from it, so the app carries it on when it reads `Activity.Current.Id` and writes it as the `traceparent` header of the messages and events it publishes.

Ogooreck counts a message or an event as the When step's when it carries the When step's trace id. That's why the messages of Given steps, of other tests on the same broker, and late arrivals from earlier tests stay out of `ExpectPublished` and `ExpectAppended`, and why tests can share a broker and a database in parallel. When `ExpectPublished` misses a message the app did publish, check that the message carries the `traceparent` header.

### Work that continues an earlier trace

Some work has no request of its own: a scheduler expires unpaid orders, a timer times out a payment. Apps often run it in the trace of the stream it changes, so that the stream's whole history reads as one trace. The shop's endpoint for expiring an order, called by a scheduler, starts its span under the `traceparent` stored with the order's last event:

snippet: ContinuingAnEarlierTrace

The test checks out a cart in the Given step and expires the order in the When step:

snippet: MartenContinuedWork

Without the `links:` argument this test fails, because `ExpectAppended` finds no event. `OrderExpired` carries the trace of the Given step, which wrote the order's last event, so Ogooreck doesn't count it for the When step. The link points from the work's span to the current activity, which is the request the When step sent. Ogooreck counts for a step also the events and messages written under a span that links to the step's trace, or under a span below it. The rest of the earlier trace still doesn't count, so the Given step's `OrderPlaced` stays out of the When step's events.

The links can form a chain. A background worker that the step runs may start a new trace for each due order, linked to the step, and send a command from it. The command's handler may then continue the order's earlier trace, with a link to its own span. Ogooreck follows such links span by span: a span that links to a span already counted for the step counts too, with the spans below it. Only the spans the chain reaches count, so the earlier trace's own spans stay out.

The same holds for `ExpectPublished`, `ExpectTrace` and `ExpectMetric`, both in process and over OTLP.

## An app with no idle signal

Some apps give no way to know they're done, such as a read model that a scheduled job updates. For those, wrap the When request in `Eventually(...)`: Ogooreck sends it again while its response expectations fail, until they pass or the deadline passes.

snippet: WolverineEventually

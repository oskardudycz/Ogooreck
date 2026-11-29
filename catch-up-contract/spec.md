# Catch-up contract: one deadline, consumers, failures

Revision: 4

Parent spec: `../spec.md` (r16). Q&A: `../qa.md`, entries 117, 118 and 119.

## Problem Statement

After each step, Ogooreck waits until the app has caught up: its consumers have processed what the step caused. Today that wait has five problems a test author or plugin author runs into.

- A deadline failure loses its reason. Under load, `ProjectionsStaleUntilTheDeadline_FailTheCatchUpWithMartensTimeout` failed with "The catch-up reported: A task was canceled." `StepCatchUp.Within` (`src/dotnet/Ogooreck/API/Running/StepCatchUp.cs:155-162`) races the deadline against the catch-up, so a reason the catch-up throws in reply to the deadline is dropped (`:105-106`) or replaced by the cancellation (`:112-115`).
- Each plugin runs a second clock to get its reason in first: 90% of the deadline in `src/dotnet/Ogooreck.Marten/MartenPlugin.cs:110`, `src/dotnet/Ogooreck.Kafka/Decorating/KafkaPlugin.Decorating.cs:221` and `src/dotnet/Ogooreck.RabbitMQ/RabbitMQCatchUp.cs:9,62`; the full deadline from its own start in `KafkaPlugin.Decorating.cs:202`; a 10 s admin timeout in `src/dotnet/Ogooreck.Kafka/Decorating/KafkaGroups.cs:8`; the real clock in `src/dotnet/Ogooreck.Kafka/Consuming/KafkaConsumption.cs:47`; `TrackActivity(Deadline * 2)` in `src/dotnet/Ogooreck.Wolverine/WolverinePlugin.cs:95`. Each clock starts at a different point, so which message a test gets depends on thread scheduling.
- Waits poll: 50 ms in Marten (`MartenPlugin.cs:35`), 20 ms in Kafka (`KafkaPlugin.Decorating.cs:39`), 10 ms in RabbitMQ (`RabbitMQCatchUp.cs:10`), and 10 ms in `ExpectTrace`, `ExpectMetric` and the checks of recorders without catch-up (`src/dotnet/Ogooreck/API/Running/Waiting.cs:7`). The tools already give signals.
- A consumer that failed is noticed only at the deadline: a stopped projection, a message the broker delivers again and again, a record the app reads again and again. The message then says "The application kept producing messages", the same words as for rounds that keep finding new messages (`StepCatchUp.cs:125`).
- A catch-up is a bare delegate (`src/dotnet/Ogooreck/API/Running/SpecificationSettings.cs:24-26`). It can't say what it waits on, how far it got or that a consumer failed. A test can't expect a consumer to fail, and spans and metrics wait in a separate way (`ITelemetrySource.Collect` and polling).

## Solution

One contract for everything a step waits on, used by the plugins, by telemetry and by users. Ogooreck owns the only clock.

A **consumer** is the code in the app that processes what a step caused:

| Tool | Consumer | Its name in messages |
|---|---|---|
| Marten | an async projection (shard) | `Marten projection <shard name>` |
| Wolverine | a message handler | `Wolverine handler of <message type>` |
| Kafka | a consumer group | `Kafka consumer group <group id>` |
| RabbitMQ | the consumers of a queue | `RabbitMQ queue <queue>` |
| Spans in process | the spans of the traces of the test's steps | `spans of the <step>` |
| OTLP metrics | an exporting service | `metrics export of <service or instance>` |

For each message, the tool itself decides what happens when its consumer fails on it, and Ogooreck follows the tool (qa 118):

| Outcome | What the tool did | What the step does |
|---|---|---|
| Caught up | the consumer processed the message | goes on |
| Skipped | the consumer failed on it, and the tool moved past it: Marten skipped the event, Wolverine moved it to its dead letter queue, the RabbitMQ consumer rejected it | goes on, and records the skip on its catch-up span |
| Failed | the consumer failed on it, and the tool stays on it: Marten stopped the shard, the broker delivers it again and again, the app reads the record again and again | stops at once, unless Then expects the failure |

A catch-up reports each consumer as caught up, not caught up yet (with its progress), skipped a message, or failed (with the message and the error), and returns when each consumer has caught up or failed. After each step Ogooreck runs the catch-ups. If every consumer caught up, the next step runs. If a consumer failed and no Then expectation names that failure, the step fails at once. When the deadline passes, Ogooreck stops waiting and lists the last progress of each consumer that hadn't caught up. That progress was reported before the deadline, so no thread timing can lose it.

```
step ends ──► deadline starts ──► catch-ups run, report per consumer
                                      │
          ┌───────────────────────────┼──────────────────────────────┐
   all caught up or skipped   a consumer failed                 deadline passed
   next step                  expected? record for Then         stop waiting; list the last
                              else fail the step at once        progress of each consumer
```

A test writes nothing for this by default. Each plugin knows from the app's setup which consumers exist and run, and waits only for those. A test can wait for only some consumers of a plugin, and it can expect a consumer to skip a message or to fail on it.

## Acceptance criteria

### 1. One deadline, with the reason

1. A test author gets the reason the app didn't catch up, so they don't have to rerun the test to find it.
    1.1. GIVEN a catch-up that reports `NotCaughtUp("OrderStatus projection", "processed up to event 118 of 120")` and never returns WHEN the deadline of 1 s passes after the When action THEN Then fails with "When action: the app didn't catch up within 00:00:01. OrderStatus projection: processed up to event 118 of 120."
    1.2. GIVEN a catch-up that reports `NotCaughtUp` for consumers A and B, then `CaughtUp(A)`, and never returns WHEN the deadline passes THEN the message names only B, with its last progress.
    1.3. GIVEN a catch-up that reports `NotCaughtUp` for a consumer and ends with an `OperationCanceledException` when its `context.Token` is cancelled WHEN the deadline passes THEN the message is the one of 1.1, with no "A task was canceled".
    1.4. GIVEN a catch-up that reports nothing and never returns WHEN the deadline of 1 s passes after the When action THEN Then fails with "When action: the app didn't catch up within 00:00:01."
    1.5. GIVEN catch-up rounds that keep recording new messages WHEN the deadline passes THEN Then fails with "The application kept producing messages for longer than <deadline> after the <step>.", as today.
    1.6. GIVEN a catch-up that throws before the deadline WHEN the step ends THEN Then fails with "<step>: catch-up function <n> of <count> failed: <message>", as today.
2. A plugin start is bounded by the same deadline, so a start that never ends fails with its progress.
    2.1. GIVEN a plugin whose start reports `NotCaughtUp("Kafka consumer group shop-shipping", "has no partitions assigned")` and never ends WHEN the deadline passes after the first step starts THEN Then fails with "<first step>: plugin <name> didn't start within <deadline>. Kafka consumer group shop-shipping: has no partitions assigned."

### 2. The contract plugins and users implement

3. A user or plugin author writes a catch-up as a class, so it can report what it waits on.
    3.1. GIVEN `spec.CatchUp(new OrdersCatchUp())`, where `OrdersCatchUp: ICatchUp` WHEN a step ends THEN Ogooreck calls `CatchUp(context)` once per round, after the step.
    3.2. GIVEN `spec.CatchUp(new SessionTracker())`, where `SessionTracker: IStepTracker` WHEN a step runs THEN the step runs inside `Track(step, context)`, and the existing rules hold: a tracker that doesn't call the step, or calls it twice, fails the step as today.
    3.3. GIVEN a plugin that registers `registration.Recording(recorded, read, catchUp)` or `registration.Appending(recorded, read, catchUp)` with an `ICatchUp`, or with an `IStepTracker` WHEN a step runs THEN Ogooreck runs it as in 3.1 or 3.2, and `ExpectNothingPublished` and `ExpectNothingAppended` on that recorder pass or fail at once, as with a catch-up function today.
4. Existing catch-up functions keep working, so no user code changes.
    4.1. GIVEN `CatchUp(ct => ...)`, `CatchUp((step, ct) => ...)`, or `Recording` and `Appending` with a function WHEN steps run THEN they behave as today, except the messages that criteria 1.1 and 1.4 change.

### 3. Consumer failures

5. A test author learns at once that a consumer failed, so the test doesn't wait for the deadline.
    5.1. GIVEN a catch-up that reports `Failed("RabbitMQ queue shipping", observed, error)` for `ShipOrder {cartId}` and returns WHEN the When step's catch-up ends THEN Then fails before the deadline with "When request POST /orders: RabbitMQ queue shipping failed on ShipOrder {"cartId":"…"}: <error message>", and its inner exception is `error`.
    5.2. GIVEN the same report after a Given step WHEN that step's catch-up ends THEN that Given step fails the same way, even when Then expects the failure.
6. A test author can expect a consumer failure without knowing the tool, so a test of an error path reads the same for every plugin.
    6.1. GIVEN a consumer failure reported for `OrderPlaced {cartId}` after the When step WHEN Then has `ExpectConsumerFailure(new OrderPlaced(cartId))` THEN the step doesn't fail and the expectation passes.
    6.2. GIVEN no consumer failure WHEN Then has `ExpectConsumerFailure(new OrderPlaced(cartId))` THEN the expectation fails with "When <step>: ExpectConsumerFailure(...): expected a consumer to fail on OrderPlaced {…}, but no consumer failed."
    6.3. GIVEN a consumer failure on another message WHEN Then has `ExpectConsumerFailure(new OrderPlaced(cartId))` THEN the step fails at once on that other failure, as in 5.1.
    6.4. GIVEN failures on `OrderPlaced {cartId}` and on `ShipOrder {cartId}` WHEN Then expects only the first THEN the step fails at once on `ShipOrder`.
    6.5. GIVEN a plugin's own form, for example `Messaging.RabbitMQ.ExpectQueueConsumerFailure("shipping", new ShipOrder(cartId))` WHEN the failure was reported by another consumer THEN it doesn't count, and the step fails at once on it.
21. A consumer that skips a message doesn't stop the test, and a test can expect the skip.
    21.1. GIVEN a catch-up that reports `Skipped("RabbitMQ queue shipping", observed, error)` for `ShipOrder {cartId}` and returns WHEN the step's catch-up ends THEN the next step runs, and the `catch-up` span has the attribute `ogooreck.catch_up.skipped` with the item "RabbitMQ queue shipping skipped ShipOrder {"cartId":"…"}: <error message>".
    21.2. GIVEN that skip after the When step WHEN Then has `ExpectConsumerSkip(new ShipOrder(cartId))` THEN the expectation passes.
    21.3. GIVEN no skip WHEN Then has `ExpectConsumerSkip(new ShipOrder(cartId))` THEN the expectation fails with "When <step>: ExpectConsumerSkip(...): expected a consumer to skip ShipOrder {…}, but no consumer skipped it."
    21.4. GIVEN a skip after a Given step only WHEN Then has `ExpectConsumerSkip(new ShipOrder(cartId))` THEN the expectation fails as in 21.3, because expectations check only the When step.

### 4. RabbitMQ

7. RabbitMQ waits on its own events, with no clock and no polling.
    7.1. GIVEN the app consumes a queue WHEN a step publishes a message the consumer handles THEN the next step runs once the probe came back and no handler is running or requeue pending, as today, woken by those events.
    7.2. GIVEN a handler blocked past the deadline WHEN the deadline passes THEN the message lists "RabbitMQ queue <queue>: not caught up. Handlers running: 1. Requeues pending: 0." (`OwnAppTests.cs:80` changes its `Contains` to this text; `RequeueTrackingTests.cs:32` keeps its `Contains`).
8. A message RabbitMQ delivers again and again is a consumer failure.
    8.1. GIVEN a consumer that nacks every delivery of `ShipOrder {cartId}` with requeue, and `ConsumerFailsAfter(attempts: 3)` WHEN the message is delivered the fourth time THEN the step fails at once with "RabbitMQ queue <queue> failed on ShipOrder {…}: delivered 4 times", or the handler's last exception when it threw.
    8.2. GIVEN no `ConsumerFailsAfter` WHEN the same message is delivered the fourth time THEN the same happens: the default is 3 attempts.
    8.3. GIVEN a consumer that rejects or nacks a message without requeue WHEN the step's catch-up runs THEN the queue counts as caught up, and the message counts as skipped, as in 21.1.
    8.4. GIVEN `Messaging.RabbitMQ.ExpectQueueConsumerFailure("shipping", new ShipOrder(cartId))` and the failure of 8.1 WHEN Then runs THEN it passes. `Messaging.RabbitMQ.ExpectConsumerFailure(new ShipOrder(cartId))` passes the same way for any of its queues.
9. A test waits only for the queues it names.
    9.1. GIVEN `Messaging.RabbitMQ.WaitingOnlyFor("shipping")` and a second consumed queue with a blocked handler WHEN a step ends THEN the next step runs without waiting for the second queue.
    9.2. GIVEN `WaitingOnlyFor("billing")` for a queue the app doesn't consume WHEN the first step starts THEN it fails with "<first step>: plugin <name> failed to start: RabbitMQ plugin: WaitingOnlyFor names queue billing, but the app consumes only: shipping."
22. A test can expect a RabbitMQ consumer to reject a message, in RabbitMQ's words.
    22.1. GIVEN the consumer of `shipping` rejects `ShipOrder {cartId}` without requeue WHEN Then has `Messaging.RabbitMQ.ExpectQueueConsumerRejected("shipping", new ShipOrder(cartId))` THEN it passes, and `Messaging.RabbitMQ.ExpectConsumerSkip(new ShipOrder(cartId))` passes the same way.

### 5. Kafka

10. Kafka waits on its own consumers, bounded only by Ogooreck's deadline.
    10.1. GIVEN the app's consumers WHEN a step produces a record they consume THEN the next step runs once each consumer is back in `Consume` at the end offsets, as today, woken by the `Consume` calls the plugin sees.
    10.2. GIVEN the broker stops answering WHEN the deadline passes THEN the message lists "Kafka consumer group <group>: the broker did not answer the end offsets request." (`UnresponsiveBrokerTests.cs:27` changes from "did not answer within 1.8 seconds").
    10.3. GIVEN consumers that never get partitions WHEN the deadline passes after the plugin starts THEN the message is the one of 2.1.
11. A record the app reads again and again is a consumer failure.
    11.1. GIVEN a consumer that seeks back to the same record after each read, and `ConsumerFailsAfter(attempts: 3)` WHEN `Consume` returns that record the fourth time THEN the step fails at once with "Kafka consumer group <group> failed on <type> {…}: read 4 times".
    11.2. GIVEN `Messaging.Kafka.ExpectConsumerGroupFailure("shop-shipping", message)` and the failure of 11.1 WHEN Then runs THEN it passes.
12. A test waits only for the groups it names.
    12.1. GIVEN `Messaging.Kafka.WaitingOnlyFor("shop-shipping")` and a second group behind WHEN a step ends THEN the next step runs without waiting for the second group.
    12.2. GIVEN `WaitingOnlyFor` names a group none of the app's consumers is in WHEN the plugin starts THEN it fails with "<first step>: plugin <name> failed to start: Kafka plugin: WaitingOnlyFor names group <group>, but the app's consumers are in: <groups>."

### 6. Telemetry

13. `ExpectTrace` on an app in process waits for the step's spans, not for a match.
    13.1. GIVEN Then has `ExpectTrace(...)` and a span of the test's steps ends after the When step WHEN Then runs THEN the When step's catch-up waits until no span is open in the traces of the test's steps (the Given steps, the When step and each `Eventually` attempt), and `ExpectTrace` checks the spans once.
    13.2. GIVEN a span of the When step's trace that never ends WHEN the deadline passes THEN the message lists "spans of the When <step>: 1 open: <span name>."
    13.3. GIVEN Then has no `ExpectTrace` WHEN a span of the step never ends THEN no step waits for it.
    13.4. GIVEN Then has `ExpectTrace(Span("never"))` on an app in process WHEN the spans of the When step have all ended without it THEN `ExpectTrace` fails at once with "<step>: ExpectTrace(Span(never)): No span 'never'." and the finished spans of the test, without "when the deadline of … passed".
14. Checks without a catch-up wake when something arrives, not on a timer.
    14.1. GIVEN a recorder without catch-up, such as `KafkaPlugin.Consuming(...)`, or spans and metrics from a telemetry source that isn't a catch-up, such as an `OtlpReceiver` or a user's own `ITelemetrySource` WHEN the expected message, span or measurement arrives THEN the expectation passes without a 10 ms poll, and at the deadline fails as today.
15. `OtlpReceiver` with `WaitForMetricsExport` is a catch-up.
    15.1. GIVEN an `OtlpReceiver` with `WaitForMetricsExport = true` and Then has `ExpectMetric` WHEN the When step ends THEN the step waits for two exports of each exporting process as today, and at the deadline the message lists "metrics export of <service>: waiting for the next export.", where <service> is the process's `service.instance.id`, or its `service.name` without one, or "metrics export: no export arrived." when none came.
23. `ExpectMetric` checks once, after the app caught up, so a wrong expectation fails at once.
    23.1. GIVEN Then has `ExpectMetric(...)` on an app in process WHEN the When step's catch-ups and the wait for its spans (as in 13.1) end THEN `ExpectMetric` reads the measurements and the observable instruments once: an equal increase passes, any other fails at once with "<step>: ExpectMetric(<name>, <tags>, <increase>): expected an increase of <increase> since the baseline, but found <found>."
    23.2. GIVEN the sample app's `CartExpiryWorker`, a background service that records `carts.expired` after `ExpireCart` has answered WHEN a test registers an `ICatchUp` that waits until the worker has handled every expiry it was given THEN `ExpectMetric("carts.expired", ...)` passes.
    23.3. GIVEN an `OtlpReceiver` with `WaitForMetricsExport = true` WHEN its export catch-up of 15.1 ends THEN `ExpectMetric` checks once, as in 23.1; without `WaitForMetricsExport` it waits for a match as in 14.1.

### 7. Marten

16. Marten waits on its projections' progress, with no clock and no polling.
    16.1. GIVEN an async projection WHEN a step appends an event THEN the next step sees the projection (`ProjectionCatchUp_MakesAReadOfAnAsyncProjectionSeeTheGivenStepsEvent` keeps passing), woken by the shard state tracker.
    16.2. GIVEN a projection behind past the deadline WHEN the deadline passes THEN the message lists "Marten projection <shard>: processed up to event <n> of <m>."
17. A projection that fails is a consumer failure.
    17.1. GIVEN a projection that throws on `OrderPlaced`, in an app that turned Marten's skipping off WHEN Marten stops the shard THEN the step fails at once with "Marten projection <shard> failed on OrderPlaced {…}: <Marten's message>".
    17.2. GIVEN `Events.Marten.ExpectProjectionFailure<OrderStatus>(new OrderPlaced(cartId))` and the failure of 17.1 WHEN Then runs THEN it passes.
18. A test waits only for the projections it names.
    18.1. GIVEN `Events.Marten.WaitingOnlyFor<CartView>()` and a second projection behind WHEN a step ends THEN the next step runs without waiting for the second projection.
24. A projection event Marten skips doesn't stop the test, and a test can expect the skip in Marten's words.
    24.1. GIVEN a projection that throws on `OrderPlaced` and Marten's default `SkipApplyErrors = true` WHEN Marten skips the event THEN the next step runs, and the skip is recorded as in 21.1.
    24.2. GIVEN that skip WHEN Then has `Events.Marten.ExpectProjectionSkipped<OrderStatus>(new OrderPlaced(cartId))` THEN it passes.
25. Marten waits only for what its setup runs, with no switch.
    25.1. GIVEN an app with no async projections WHEN a step appends an event THEN the step's catch-up returns at once (`EventSetupTests.AppendingToAStringStream_RecordsTheEvents` passes with `.Use(EventStore.Marten)`).
    25.2. GIVEN an app with async projections and no daemon WHEN a step appends an event THEN the step's catch-up returns at once, and the span `Marten wait for the async projections` has the attribute `ogooreck.marten.daemon_running` = `false`.

### 8. Wolverine

19. A message Wolverine dead-letters doesn't stop the test, and a test can expect it in Wolverine's words.
    19.1. GIVEN a handler that throws on `ShipOrder` until Wolverine moves it to its dead letter queue WHEN the step's tracked session ends THEN the next step runs, and the skip is recorded as in 21.1 with the consumer "Wolverine handler of ShipOrder".
    19.2. GIVEN that skip WHEN Then has `Messaging.Wolverine.ExpectDeadLettered(new ShipOrder(cartId))` THEN it passes.
20. Wolverine's tracked session ends when Ogooreck stops waiting.
    20.1. GIVEN a handler that keeps sending messages WHEN the deadline passes THEN the session ends then, not at twice the deadline, and the next Wolverine step doesn't wait for it.
26. A message Wolverine requeues again and again is a consumer failure.
    26.1. GIVEN a handler whose error policy requeues `ShipOrder` on every failure, and `ConsumerFailsAfter(attempts: 3)` WHEN the message is delivered the fourth time THEN the step fails at once with "Wolverine handler of ShipOrder failed on ShipOrder {…}: <exception>".
    26.2. GIVEN that failure WHEN Then has `Messaging.Wolverine.ExpectHandlerFailure(new ShipOrder(cartId))` THEN it passes.

## Implementation Decisions

- **Contract** (qa 117), in a new folder `src/dotnet/Ogooreck/API/CatchingUp/`, namespace `Ogooreck.API`:
  ```csharp
  public interface ICatchUp { Task CatchUp(CatchUpContext context); }
  public interface IStepTracker { Task Track(Func<CancellationToken, Task> step, CatchUpContext context); }
  public sealed class CatchUpContext
  {
      public CancellationToken Token { get; }
      public TimeSpan TimeLeft { get; }
      public void CaughtUp(string consumer);
      public void NotCaughtUp(string consumer, string progress);
      public void Skipped(string consumer, Observed message, Exception? error);
      public void Failed(string consumer, Observed message, Exception error);
  }
  ```
  A catch-up returns when each of its consumers has caught up or failed. A skipped message doesn't keep its consumer from catching up. `Skipped` takes no error for a deliberate reject, such as a RabbitMQ nack without requeue. Ogooreck makes one context per catch-up and step. `Token` is cancelled at the deadline or when Then is cancelled. `TimeLeft` is the time until Ogooreck's deadline on the specification's clock, for tool calls that take a `TimeSpan` and no token; it's read from Ogooreck's one deadline, not a second clock. Ogooreck runs the catch-ups of a round at the same time, so a catch-up that never returns doesn't keep another from reporting. A `Failed` report stops the step at once, even while other consumers are still not caught up, and cancels the other catch-ups' token. A catch-up that returns counts each consumer it left not caught up as caught up. Skips and failures an `IStepTracker` reports go on the step's `catch-up` span and stop the step the same way as a catch-up's (qa 119).
- **Registration**: `ICatchUp` and `IStepTracker` overloads next to the existing ones: `SpecificationPluginRegistration.CatchUp`, `Recording`, `Appending`, and `Starting(ICatchUp)` for a plugin start that reports its progress (`SpecificationPluginRegistration.cs:189`); `ApiSpecification.CatchUp`, `Recording`, `Appending` (`src/dotnet/Ogooreck/API/Hosts/ApiSpecification.Host.cs:174-282`); `ApiSpecification<TProgram>` the same (`src/dotnet/Ogooreck/API/ApiSpecification.Generic.cs:169-277`); `CatchingUpWith(ICatchUp)` on the Kafka and RabbitMQ plugins. The function overloads wrap the function as a catch-up that reports nothing.
- **One clock**: `StepCatchUp` keeps one deadline, started where `StartDeadline` starts it today, and stops waiting at it (`Within`), because Wolverine's `ExecuteAndWaitAsync` takes no token. No catch-up computes a share of the deadline. Plugin starts (`SpecificationSettings.EnsureStarted`, `SpecificationSettings.cs:145-178`) run under the same deadline, which starts when the plugin start starts, after the app host started. A start that reaches the deadline fails like a start that throws: it's kept and rethrown by later steps (`SpecificationSettings.cs:152-168`). A check a plugin makes at start, such as `WaitingOnlyFor` naming a queue or group the app doesn't consume, fails as a start failure, so its message is wrapped as "<first step>: plugin <name> failed to start: …". The Kafka plugin's start moves onto this deadline with the contract itself, so no second start clock races it (qa 119).
- **Messages**: "the app didn't catch up within <deadline>." followed by " <consumer>: <progress>." for each consumer not caught up, in the order of their first report. "kept producing messages" only when a round recorded new items (`StepCatchUp.cs:122-126`). An exception other than a cancellation that a catch-up throws after the deadline is added as " The catch-up reported: <message>", as today (`StepCatchUp.cs:168-170`, guarded by `CatchUpFailureTests.cs:92-102` and `:210-224`). A failure: "<step>: <consumer> failed on <Type> <json>: <error message>", the message rendered as `Transcript` renders it (`src/dotnet/Ogooreck/API/Messages/ApiSpecification.Messages.cs:219`).
- **Skips**: each skip is an item of the string array attribute `ogooreck.catch_up.skipped` on the step's `catch-up` span: "<consumer> skipped <Type> <json>: <error message>", or without ": <error message>" when there's no error. A skip the test doesn't expect doesn't fail anything. Kafka has no skip: Ogooreck can't see an app commit past a record, and a record the app writes to its own dead-letter topic is a produced message, which `ExpectPublished` checks.
- **Expectations**: core `ExpectConsumerFailure(object message)`, and for plugin authors `ExpectConsumerFailure(object message, string consumer)`, which matches only that consumer name. The message is compared as `ExpectPublished` compares it. Each plugin offers `ExpectConsumerFailure(message)` for any of its consumers and one form in its tool's words: Marten `ExpectProjectionFailure<TView>(event)`, Wolverine `ExpectHandlerFailure(message)`, Kafka `ExpectConsumerGroupFailure(group, message)`, RabbitMQ `ExpectQueueConsumerFailure(queue, message)`. Skips the same way: core `ExpectConsumerSkip(object message)` and `ExpectConsumerSkip(object message, string consumer)`; each plugin that can see skips offers `ExpectConsumerSkip(message)` and one form in its tool's words: Marten `ExpectProjectionSkipped<TView>(event)`, Wolverine `ExpectDeadLettered(message)` (Wolverine's transports name it the dead letter queue; its policy API says `MoveToErrorQueue()`), RabbitMQ `ExpectQueueConsumerRejected(queue, message)`. The When step reads the expected failures from Then's expectations before it runs, the way `Eventually` reads `ChecksResponse` (`WhenApiSpecificationBuilder.cs:91-92`, `src/dotnet/Ogooreck/API/Responses/Expectation.cs:22`). Expectations never apply to Given steps.
- **Repeated delivery**: Kafka, RabbitMQ and Wolverine get `ConsumerFailsAfter(int attempts)`, default 3. A consumer has failed on a message when the same message is delivered `attempts + 1` times. RabbitMQ identifies the message by `MessageKey` and sees redeliveries in `HostState.HandlerStarted(message, redelivered)` (`src/dotnet/Ogooreck.RabbitMQ/Tracking/HostState.cs:71`). Kafka identifies the record by topic, partition and offset, from what `Consume` returns in the proxy (`src/dotnet/Ogooreck.Kafka/Decorating/TrackedConsumer.cs:77-87`), counted across the plugin's consumers.
- **RabbitMQ per queue**: `HostState` counts running handlers and pending requeues per queue (today across the host, `HostState.cs:102-106`), so a queue's catch-up and its progress message count only its own handlers and requeues.
- **Selection**: `WaitingOnlyFor(params string[] queues)` on RabbitMQ, `WaitingOnlyFor(params string[] groups)` on Kafka, `WaitingOnlyFor<TView>()` on Marten (repeatable). Not on Wolverine, which records through its tracked session (`WolverinePlugin.cs:97-99`). No `WithoutWaiting()` and no step wrapper.
- **Nothing to wait for**: a catch-up with no consumers returns at once, as Kafka (`KafkaPlugin.Decorating.cs:219`) and RabbitMQ (`RabbitMQCatchUp.cs:14-15`) do today. Marten waits only when the app has async projections and a daemon runs them. `MartenPlugin.WithoutCatchUp()` (`src/dotnet/Ogooreck.Marten/MartenPlugin.cs:70`) is removed (qa 118), with its fixture `MartenApi.WithoutCatchUp` and the README row (`mdsource/README.source.md:315`).
- **Telemetry**: `InProcessTelemetry` adds `ActivityStarted` (`src/dotnet/Ogooreck/API/Telemetry/InProcessTelemetry.cs:18-24`) and a spans catch-up that runs with the registered catch-ups, only for the When step and only when Then has `ExpectTrace` or `ExpectMetric`. It waits for every open span in the traces of the test's steps: the Given steps, the When step and each `Eventually` attempt, because `ExpectTrace` counts them all (`TraceTests.cs:193-198`). A telemetry source that is a catch-up is checked once after it: `InProcessTelemetry` for `ExpectTrace` and `ExpectMetric`, and `OtlpReceiver` with `WaitForMetricsExport` for `ExpectMetric` (qa 118). Every other source, an `OtlpReceiver` without `WaitForMetricsExport` and a user's own `ITelemetrySource`, including one that wraps `InProcess()`, is waited on for a match as in 14.1, woken when its recorders get a span or measurement; `Collect` still runs before each check. The export catch-up of `OtlpReceiver` runs only after the When step and only when Then has `ExpectMetric`; the baseline before the When step keeps its own export wait (`TestTelemetry.cs:18-22`), and `ExpectMetric` reads once after the catch-up without waiting again (qa 119). The sample app's `CartExpiryWorker` (`src/dotnet/Ogooreck.Sample.Api/Program.cs:276-286`) signals each expiry it has handled, so a test can register a catch-up for it. `OtlpReceiver` implements `ICatchUp` for `WaitForMetricsExport` (`src/dotnet/Ogooreck/API/Telemetry/OtlpReceiver.cs:118-150`). `Waiting.Until` wakes on the `Recorded` channel (`src/dotnet/Ogooreck/API/Messages/Recorded.cs:16`) instead of `PollInterval`. `Eventually` keeps re-sending on `PollInterval`, because it exists for apps with no idle signal.
- **Kafka timeouts**: the admin requests (`KafkaGroups.cs:8`) and `KafkaConsumption` (`KafkaConsumption.cs:47`) use the specification's clock and `context.TimeLeft`.
- **Docs**: each step updates the README (`mdsource/README.source.md`), the skill (`src/dotnet/Ogooreck/skills/ogooreck-api-tests/SKILL.source.md`) and the XML docs of what it adds.

## Testing Decisions

- Tests follow `../spec.md` "Testing Decisions": public API only, real sample apps and infrastructure, no mocking library, test-first, run through the MCP server's `ogooreck_test_run` with `--framework net11.0`.
- The deadline is driven by a `FakeTimeProvider` or `PassingClock`, as `CatchUpFailureTests` and `CatchUpTests` do, never by waiting real time. A test that must pass uses a clock that never moves, so passing can't depend on the deadline. A test that redelivers or re-reads a message stops its consumer once it has its failure, so the shared broker doesn't keep delivering it.
- Agreed tests whose expected message changes, each named in its step. Single waits that end at the deadline, not rounds, now say "didn't catch up": `Ogooreck.Tests/API/Running/CatchUpFailureTests.cs:128` and `:240`, `Ogooreck.Wolverine.Tests/API/Running/CatchUpTests.cs:83`, `:234` and `:293`, `Ogooreck.Api.Tests/API/Running/ClockTests.cs:40`, `Ogooreck.Marten.Tests/MartenPluginTests.cs:121`. Progress wording: `Ogooreck.RabbitMQ.Tests/OwnAppTests.cs:80`, `Ogooreck.Kafka.Tests/Decorating/UnresponsiveBrokerTests.cs:27`, `Ogooreck.Kafka.Tests/Decorating/StuckRebalanceTests.cs:31` (from "consumer of topics [<topic>] has no partitions assigned" to "Kafka consumer group <group>: has no partitions assigned.", qa 119). `ExpectTrace` checked once in process, so its message has no deadline and the tests that only waited for the deadline drop `PassingClock`: `Ogooreck.Api.Tests/API/Telemetry/TraceTests.cs:29-40`, `:53`, `:70`, `:151`, `:164-173`; `:88-102` releases the held handler from a catch-up instead of from `ExpectResponse`, which now runs after the spans catch-up; `:177-190` (the cancellation) moves to a user's own source, which still waits. Tests that check a deadline with an expectation keep their point with something that still waits at the deadline: `ClockTests.cs:18-27` with `ExpectPublishedIn` on a recorder without catch-up, `Ogooreck.Api.Tests/API/Hosts/SharedAppTests.cs:46-57` and `ConfigurationTests.cs:18-24` with a catch-up that never ends (qa 119). Marten's reason: `MartenPluginTests.cs:105-108`, with the Marten step. `ExpectMetric` checked once: `Ogooreck.Api.Tests/API/Telemetry/MetricTests.cs:56` and `:93` (without ", which is more.", qa 119), `:97-103` (registers a catch-up for `CartExpiryWorker`), `:106-117` (fails at once, without "when the deadline of … passed"), `ObservableMetricTests.cs:25-33` (the same, without `PassingClock`); `MetricTests.cs:121-135` passes unchanged, because its own source still waits; `Ogooreck.Tests/API/Telemetry/OtlpReceiverTests.cs:400` (the message of 15.1), with `:355-369` (the baseline's export wait) unchanged.
- Marten with no switch: `MartenPluginTests.cs:57-65` (`ExpectNothingAppended_WithoutCatchUp_…`) is removed, as `RecordedMessageTests.cs:156` covers that rule in core; `EventSetupTests.cs:119` uses `.Use(EventStore.Marten)`; the stalled-projection tests (`MartenPluginTests.cs:97-123`, fixture `MartenApi.WithStalledProjections`) are rewritten with a daemon running and a projection that waits for the test to release it.

## Resolved questions

- Q3 (proof of concept in `poc/progress.md`, decisions by Oskar):
  - Marten: the catch-up subscribes to `store.Storage.Database.Tracker` and waits, without polling, until each async shard the daemon runs reaches the highest sequence the app appended (taken from the plugin's own session listener). Skips come from `DeadLetterEvent` documents the same store-level listener sees (`commit.Inserted` and `commit.Updated`); Marten writes them before the shard publishes progress past the event. Failures come from a shard state with `Failure` (skipping off). `WaitingOnlyFor<TView>()` maps to `AsyncShardsPublishingType`. No async projections, or `AsyncMode == Disabled`, returns at once.
  - Wolverine: the tracked session stays (Oskar's choice), as an `IStepTracker`. Its timeout is `context.TimeLeft`, and it uses `DoNotAssertOnExceptionsDetected()`, `DoNotAssertOnTimeout()` and an `ITrackedCondition` that decides completion from the record types under its own lock (a non-scheduled local `Sent`, `Received` or `ExecutionStarted` opens an envelope; `MessageSucceeded`, `MessageFailed`, `MovedToErrorQueue`, `Discarded`, `NoHandlers` and `NoRoutes` close it), never from `EnvelopeRecord.IsComplete`. When Ogooreck's token is cancelled, the condition ends the session on its next record. Correlation ids seen by earlier sessions are ignored with `IgnoreEnvelopes` (20.1). `MovedToErrorQueue` is a skip. Delivery `attempts + 1` (counted from `ExecutionStarted`) is a failure, reported once Wolverine's handler span of an earlier failed delivery has stopped, with its `exception.message`; no logs are read.

# Plan: Catch-up contract, one deadline, consumer failures

Revision: 4. Built from spec r4.

Spec: `spec.md`. Q&A: `../qa.md`, entries 117, 118 and 119.

## Terms

- **Catch-up**: Ogooreck's wait after a step, until the app's consumers have processed what the step caused.
- **Consumer**: the code in the app that processes what a step caused: a Marten async projection, a Wolverine message handler, a Kafka consumer group, the consumers of a RabbitMQ queue, the spans of a step's trace, an OTLP metrics exporter. Named in messages as the spec's Solution table says.
- **Progress**: the text a catch-up reports with `NotCaughtUp`, such as "processed up to event 118 of 120".
- **Consumer failure**: a consumer that failed on a message while its tool stays on it; a catch-up reports it with `Failed(consumer, message, error)`.
- **Skip**: a message a consumer failed on and its tool moved past; a catch-up reports it with `Skipped(consumer, message, error)`.
- **Round**: one run of every catch-up after a step; Ogooreck runs rounds until a round records nothing new (`StepCatchUp.cs:96-127`).
- **Single wait**: a catch-up that doesn't return before the deadline, as opposed to rounds that keep recording new items.

Steps 1 to 7 are ready to build. Steps 6 and 7 build on the findings of the proof of concept of spec Q3 (`poc/progress.md`).

---

## Step 1. One deadline with the reason, and the catch-up contract

```text
Use the `implement-step` skill.

What to build
A catch-up can be a class that reports, per consumer, whether it caught up and how far it got. When the deadline passes, Then fails with "the app didn't catch up within <deadline>" and the last progress of each consumer that hadn't caught up, instead of "kept producing messages" or a cancellation. "Kept producing messages" stays for rounds that keep recording new items. The catch-ups of a round run at the same time, so one that never returns doesn't keep another from reporting. Plugin starts run under the same deadline, from the start of the plugin start, and report progress the same way; the Kafka plugin's start moves onto it, so no second start clock races it. Every existing catch-up function keeps working.

Context
- `src/dotnet/Ogooreck/API/Running/StepCatchUp.cs`: `RunStep` (16-88) wraps the step in the around-step functions; `AfterStep` (90-128) runs the catch-up functions in rounds; `Within` (155-162) stops waiting at the deadline; `KeptProducing` (164-170) builds today's deadline message; `StartDeadline` (137-141) starts the deadline when the step ends.
- `src/dotnet/Ogooreck/API/Running/SpecificationSettings.cs:24-26`: `CatchUps` and `AroundSteps` hold delegates in `OwnedItems`; `EnsureStarted` (145-178) runs plugin starts with only the test's token (`Within(() => start(ct))` at 162).
- `src/dotnet/Ogooreck/API/Plugins/SpecificationPluginRegistration.cs`: `Recording` (76-111), `Appending` (119-153), `CatchUp` (162-166), `Starting` (189).
- `src/dotnet/Ogooreck/API/Hosts/ApiSpecification.Host.cs:174-282` and `src/dotnet/Ogooreck/API/ApiSpecification.Generic.cs:169-277`: the specification's `Recording`, `Appending` and `CatchUp`.
- `src/dotnet/Ogooreck/API/Steps/WhenApiSpecificationBuilder.cs:217-226`: the `catch-up` span that records a failure.
- New folder `src/dotnet/Ogooreck/API/CatchingUp/` for `ICatchUp`, `IStepTracker` and `CatchUpContext`, with the signatures in spec "Implementation Decisions". This step adds `Token`, `TimeLeft`, `CaughtUp` and `NotCaughtUp`; step 2 adds `Skipped` and `Failed`, which only its tests run.
- `src/dotnet/Ogooreck.Kafka/Decorating/KafkaPlugin.Decorating.cs`: `Start` (189-212) waits for partitions with its own full-deadline clock (202); in this step it registers `Starting(ICatchUp)` and reports `NotCaughtUp("Kafka consumer group <group>", "has no partitions assigned")` instead, keeping its current wait for partitions until step 4. `NotAssigned` (280-283) builds today's text.

Similar code
- `src/dotnet/Ogooreck.Tests/API/Running/CatchUpFailureTests.cs`: `ApiWithAShortDeadline` and `PassingTheDeadline` (63-72) drive the deadline with a `FakeTimeProvider`.
- `src/dotnet/Ogooreck.Wolverine.Tests/API/Running/CatchUpTests.cs:214-235` and `:278-294`: deadline tests that advance a `FakeTimeProvider` from inside a catch-up.
- `src/dotnet/Ogooreck.Api.Tests/API/Running/ClockTests.cs:29-42`: a `PassingClock` deadline.
- `OwnedItems` (`src/dotnet/Ogooreck/API/Running/OwnedItems.cs`) for keeping a plugin's items in place when a derived plugin replaces them.

Blocked by
None

Acceptance criteria
- 1 A test author gets the reason the app didn't catch up, so they don't have to rerun the test to find it.
- 1.1 GIVEN a catch-up that reports `NotCaughtUp("OrderStatus projection", "processed up to event 118 of 120")` and never returns WHEN the deadline of 1 s passes after the When action THEN Then fails with "When action: the app didn't catch up within 00:00:01. OrderStatus projection: processed up to event 118 of 120."
- 1.2 GIVEN a catch-up that reports `NotCaughtUp` for consumers A and B, then `CaughtUp(A)`, and never returns WHEN the deadline passes THEN the message names only B, with its last progress.
- 1.3 GIVEN a catch-up that reports `NotCaughtUp` for a consumer and ends with an `OperationCanceledException` when its `context.Token` is cancelled WHEN the deadline passes THEN the message is the one of 1.1, with no "A task was canceled".
- 1.4 GIVEN a catch-up that reports nothing and never returns WHEN the deadline of 1 s passes after the When action THEN Then fails with "When action: the app didn't catch up within 00:00:01."
- 1.5 GIVEN catch-up rounds that keep recording new messages WHEN the deadline passes THEN Then fails with "The application kept producing messages for longer than <deadline> after the <step>.", as today.
- 1.6 GIVEN a catch-up that throws before the deadline WHEN the step ends THEN Then fails with "<step>: catch-up function <n> of <count> failed: <message>", as today.
- 2 A plugin start is bounded by the same deadline, so a start that never ends fails with its progress.
- 2.1 GIVEN a plugin whose start reports `NotCaughtUp("Kafka consumer group shop-shipping", "has no partitions assigned")` and never ends WHEN the deadline passes after the first step starts THEN Then fails with "<first step>: plugin <name> didn't start within <deadline>. Kafka consumer group shop-shipping: has no partitions assigned."
- 3 A user or plugin author writes a catch-up as a class, so it can report what it waits on.
- 3.1 GIVEN `spec.CatchUp(new OrdersCatchUp())`, where `OrdersCatchUp: ICatchUp` WHEN a step ends THEN Ogooreck calls `CatchUp(context)` once per round, after the step.
- 3.2 GIVEN `spec.CatchUp(new SessionTracker())`, where `SessionTracker: IStepTracker` WHEN a step runs THEN the step runs inside `Track(step, context)`, and the existing rules hold: a tracker that doesn't call the step, or calls it twice, fails the step as today.
- 3.3 GIVEN a plugin that registers `registration.Recording(recorded, read, catchUp)` or `registration.Appending(recorded, read, catchUp)` with an `ICatchUp`, or with an `IStepTracker` WHEN a step runs THEN Ogooreck runs it as in 3.1 or 3.2, and `ExpectNothingPublished` and `ExpectNothingAppended` on that recorder pass or fail at once, as with a catch-up function today.
- 4 Existing catch-up functions keep working, so no user code changes.
- 4.1 GIVEN `CatchUp(ct => ...)`, `CatchUp((step, ct) => ...)`, or `Recording` and `Appending` with a function WHEN steps run THEN they behave as today, except the messages that criteria 1.1 and 1.4 change.

Tests
Put the new tests in `src/dotnet/Ogooreck.Tests/API/Running/CatchUpProgressTests.cs`. Each passes a `FakeTimeProvider` to `.Clock(...)` with `.Deadline(TimeSpan.FromSeconds(1))`. A test that fails at the deadline has its catch-up advance the clock by 1 s after it reports, then wait as the test says. A test that must pass (3.1, 3.2, 3.3, the passing half of 1.6) never advances the clock, so it can't pass by reaching the deadline and would hang if Ogooreck waited for it. The When step is `Action(_ => Task.CompletedTask)`.
- 1.1: ACatchUpThatNeverCatchesUp_FailsAtTheDeadline_WithTheLastProgressItReported - the catch-up awaits a `TaskCompletionSource` that never completes; asserts the exact message of 1.1.
- 1.2: ACatchUpThatCaughtUpOnOneConsumer_FailsNamingOnlyTheConsumerStillBehind - reports A and B, then `CaughtUp("A")`; asserts the message contains "B: <progress>" and not "A:".
- 1.3: ACatchUpThatStopsWhenItsTokenIsCancelled_FailsWithItsLastProgress - awaits `Task.Delay(Timeout.Infinite, context.Token)`; asserts the exact message of 1.1 and `DoesNotContain("canceled")`.
- 1.4: ACatchUpThatReportsNothing_FailsAtTheDeadline_SayingTheAppDidNotCatchUp - asserts "When action: the app didn't catch up within 00:00:01."
- 1.5: protects existing behaviour: `CatchUpFailureTests.ACatchUpThatKeepsProducingMessages_FailsOnceTheDeadlineHasPassed` (75-89) and `CatchUpTests.PlainCatchUpThatKeepsAddingItems_FailsAtTheDeadlineSayingSo` (239-257) pass unchanged.
- 1.6: protects existing behaviour: `CatchUpFailureTests.ACatchUpThatFailsBeforeTheDeadline_NamesTheFailedCatchUp` (105-114) and the "catch-up function 2 of 2 failed" test in `CatchUpTests.cs:124` pass unchanged; add `ACatchUpClassThatThrows_NamesItAsTheFailedCatchUp` - an `ICatchUp` that throws `InvalidOperationException("broker is gone")`; asserts "catch-up function 1 of 1 failed: broker is gone".
- 2.1: APluginStartThatNeverEnds_FailsAtTheDeadline_WithItsProgress - in `src/dotnet/Ogooreck.Tests/API/Plugins/`, a plugin that registers `registration.Starting(start)` with an `ICatchUp` that reports `NotCaughtUp("Kafka consumer group shop-shipping", "has no partitions assigned")`, advances the clock past the deadline and never ends; asserts "Given step 1 action: plugin <the plugin's name> didn't start within 00:00:01. Kafka consumer group shop-shipping: has no partitions assigned." for a test with one Given step; APluginStartThatReachedTheDeadline_FailsTheNextStepTheSameWay - a second test on the same specification asserts the same message without running the start again; APluginStartFunctionThatNeverEnds_FailsAtTheDeadline - `Starting(ct => Task.Delay(Timeout.Infinite, ct))`; asserts "plugin <name> didn't start within 00:00:01."
- 3.1: ACatchUpClass_RunsAfterTheStep_OncePerRound - the step and the catch-up append to one list; asserts `["step", "catch-up"]` when nothing is recorded.
- 3.2: AStepTracker_RunsTheStepInsideTrack - asserts `["track started", "step", "track ended"]`; ATrackerThatNeverRunsTheStep_FailsSayingItMustCallTheStepOnce - asserts the message of `CatchUpFailureTests.cs:140-142`; ATrackerThatRunsTheStepTwice_FailsSayingItMustCallTheStepOnce - asserts the message of `CatchUpFailureTests.cs:175-177`.
- 3.3: APluginRecorderWithACatchUpClass_LetsExpectNothingPublishedPassAtOnce - a plugin registers `registration.Recording(recorded, read, catchUp)` with an `ICatchUp`; asserts `ExpectNothingPublishedIn(recorded)` passes on a clock that never moves; the same with `Appending` and `ExpectNothingAppendedIn`, and with an `IStepTracker`. APluginRecorderWithACatchUpClass_LetsExpectNothingPublishedFailAtOnce - the step records one message; asserts `ExpectNothingPublishedIn(recorded)` fails on a clock that never moves.
- 4.1: protects existing behaviour: the existing catch-up suites pass, with the message updates listed below.
- extra: ACatchUpThatReportsAConsumerAgainAfterItCaughtUp_ListsItAgain - `NotCaughtUp("A")`, `CaughtUp("A")`, `NotCaughtUp("A", "second")`; asserts "A: second".
- extra: TwoCatchUpsThatNeverCatchUp_AreListedInTheOrderOfTheirFirstReport - the second catch-up reports first, then completes a `TaskCompletionSource` the first awaits before it reports; asserts the order of the two consumers in the message.
- extra: ACatchUpThatNeverReturns_DoesNotKeepAnotherFromReporting - the first catch-up awaits forever without reporting; the second reports `NotCaughtUp("B", "behind")`; asserts the message contains "B: behind."
- extra: ACatchUpThatReturnsWithAConsumerNotCaughtUp_CountsItAsCaughtUp - reports `NotCaughtUp("A")` and returns; asserts the step passes on a clock that never moves.
- extra: TheCatchUpContext_GivesTheTimeLeftUntilTheDeadline - the catch-up advances the clock by 400 ms and reads `context.TimeLeft`; asserts 600 ms.
- extra: ACatchUpClassThatThrowsAfterTheDeadline_AddsWhatItReported - asserts the message ends with "The catch-up reported: broker is gone" (as `CatchUpFailureTests.cs:92-102`).
- extra: AGivenStepThatNeverCatchesUp_NamesTheGivenStep - asserts the message starts with "Given step 1 action: the app didn't catch up within 00:00:01."
- extra: CancellingThenWhileACatchUpClassWaits_EndsWithOperationCanceled - asserts "Then was cancelled while waiting for catch-up after the When action."
- extra: TheCatchUpSpan_RecordsTheDeadlineMessage - as `src/dotnet/Ogooreck.Api.Tests/API/Telemetry/DiagnosticsTests.cs:149`; asserts the span's status description ends with the consumer's progress.

Existing tests this step breaks, and their new expected message (single waits now say "didn't catch up"):
- `src/dotnet/Ogooreck.Tests/API/Running/CatchUpFailureTests.cs:128` and `:240`: "When request: the app didn't catch up within 00:00:00.0010000."
- `src/dotnet/Ogooreck.Wolverine.Tests/API/Running/CatchUpTests.cs:83`: "When request POST /heartbeats/{heartbeatId}: the app didn't catch up within 00:00:02."; rename the test `AppThatKeepsPublishing_FailsAtTheDeadlineSayingTheAppDidNotCatchUp`.
- `CatchUpTests.cs:234`: "When action: the app didn't catch up within 00:00:02."
- `CatchUpTests.cs:293`: "When action: the app didn't catch up within 00:00:01."
- `src/dotnet/Ogooreck.Api.Tests/API/Running/ClockTests.cs:40`: "When request GET /carts/{cartId}: the app didn't catch up within 00:01:00."
- `src/dotnet/Ogooreck.Marten.Tests/MartenPluginTests.cs:121`: starts with "When request POST /carts/{cartId}/products: the app didn't catch up within 00:00:02."
- `src/dotnet/Ogooreck.Kafka.Tests/Decorating/StuckRebalanceTests.cs:31`: `Contains($"Kafka consumer group {group}: has no partitions assigned.")` (qa 119).
- `CatchUpFailureTests.cs:92` and `:210` keep passing (their `EndsWith` on " The catch-up reported: …" still holds), but their names stop being true: rename them `ACatchUpThatFailsAfterTheDeadline_AddsWhatTheCatchUpReported` and `ACatchUpAroundTheStep_ThatFailsAfterTheDeadline_AddsWhatTheCatchUpReported`.

Docs: the README's catch-up sections (`mdsource/README.source.md` 234-240, "Writing a plugin" 386-392) and the skill describe `ICatchUp`, `IStepTracker`, `CatchUpContext` and the new deadline message; XML docs on every new public member.
```

---

## Step 2. Consumer failures and skips, and their expectations

```text
Use the `implement-step` skill.

What to build
When a catch-up reports that a consumer failed on a message, the step fails at once with the consumer, the message and the error, without waiting for the deadline. A test whose behaviour is that failure says so in Then with `ExpectConsumerFailure(message)`; the When step then accepts that failure, and the expectation checks it happened. When a catch-up reports that a consumer skipped a message, the step goes on and its catch-up span lists the skip; `ExpectConsumerSkip(message)` checks the When step's skips. Plugin authors get `ExpectConsumerFailure(message, consumer)` and `ExpectConsumerSkip(message, consumer)` to build their own forms.

Context
- `src/dotnet/Ogooreck/API/Running/StepCatchUp.cs` and the `CatchUpContext` from step 1: `Failed(consumer, message, error)` records the failure.
- `src/dotnet/Ogooreck/API/Steps/WhenApiSpecificationBuilder.cs:86-107`: `Then` has all expectations before it runs the When step, and already passes the response expectations to it for `Eventually` (91-92).
- `src/dotnet/Ogooreck/API/Responses/Expectation.cs`: `ChecksResponse` (22) marks expectations the When step reads; the expected failure is marked the same way.
- `src/dotnet/Ogooreck/API/Messages/ApiSpecification.Messages.cs`: `ExpectPublished` compares messages; `Transcript` (212-221) renders "<Type> <json>".
- `src/dotnet/Ogooreck/API/Messages/RecordingSource.cs`: `Observed` from a recorder.

Similar code
- `src/dotnet/Ogooreck.Tests/API/Running/CatchUpFailureTests.cs`: a `Recorded<Observed>` with `Recording(recorded, observed => observed, ...)` (20-25).
- `src/dotnet/Ogooreck.Api.Tests/API/Messages/RecordedMessageTests.cs`: expectations on a test recorder and their messages.

Blocked by
Step 1

Acceptance criteria
- 5 A test author learns at once that a consumer failed, so the test doesn't wait for the deadline.
- 5.1 GIVEN a catch-up that reports `Failed("RabbitMQ queue shipping", observed, error)` for `ShipOrder {cartId}` and returns WHEN the When step's catch-up ends THEN Then fails before the deadline with "When request POST /orders: RabbitMQ queue shipping failed on ShipOrder {"cartId":"…"}: <error message>", and its inner exception is `error`.
- 5.2 GIVEN the same report after a Given step WHEN that step's catch-up ends THEN that Given step fails the same way, even when Then expects the failure.
- 6 A test author can expect a consumer failure without knowing the tool, so a test of an error path reads the same for every plugin.
- 6.1 GIVEN a consumer failure reported for `OrderPlaced {cartId}` after the When step WHEN Then has `ExpectConsumerFailure(new OrderPlaced(cartId))` THEN the step doesn't fail and the expectation passes.
- 6.2 GIVEN no consumer failure WHEN Then has `ExpectConsumerFailure(new OrderPlaced(cartId))` THEN the expectation fails with "When <step>: ExpectConsumerFailure(...): expected a consumer to fail on OrderPlaced {…}, but no consumer failed."
- 6.3 GIVEN a consumer failure on another message WHEN Then has `ExpectConsumerFailure(new OrderPlaced(cartId))` THEN the step fails at once on that other failure, as in 5.1.
- 6.4 GIVEN failures on `OrderPlaced {cartId}` and on `ShipOrder {cartId}` WHEN Then expects only the first THEN the step fails at once on `ShipOrder`.
- 6.5 GIVEN a plugin's own form, for example `Messaging.RabbitMQ.ExpectQueueConsumerFailure("shipping", new ShipOrder(cartId))` WHEN the failure was reported by another consumer THEN it doesn't count, and the step fails at once on it.
- 21 A consumer that skips a message doesn't stop the test, and a test can expect the skip.
- 21.1 GIVEN a catch-up that reports `Skipped("RabbitMQ queue shipping", observed, error)` for `ShipOrder {cartId}` and returns WHEN the step's catch-up ends THEN the next step runs, and the `catch-up` span has the attribute `ogooreck.catch_up.skipped` with the item "RabbitMQ queue shipping skipped ShipOrder {"cartId":"…"}: <error message>".
- 21.2 GIVEN that skip after the When step WHEN Then has `ExpectConsumerSkip(new ShipOrder(cartId))` THEN the expectation passes.
- 21.3 GIVEN no skip WHEN Then has `ExpectConsumerSkip(new ShipOrder(cartId))` THEN the expectation fails with "When <step>: ExpectConsumerSkip(...): expected a consumer to skip ShipOrder {…}, but no consumer skipped it."
- 21.4 GIVEN a skip after a Given step only WHEN Then has `ExpectConsumerSkip(new ShipOrder(cartId))` THEN the expectation fails as in 21.3, because expectations check only the When step.

Tests
Put them in `src/dotnet/Ogooreck.Tests/API/Running/ConsumerFailureTests.cs`. A test `ICatchUp` registered with `Recording(recorded, observed => observed, catchUp)` reports `Failed` with an `Observed` of the message and returns. The deadline is 30 s on a `FakeTimeProvider` that is never advanced, so a test that waited for the deadline would never finish.
- 5.1: AConsumerFailure_FailsTheStepAtOnce_NamingTheConsumerTheMessageAndTheError - asserts the exact message, with a request When step to `/orders`, and `Assert.Same(error, exception.InnerException)`.
- 5.2: AConsumerFailureAfterAGivenStep_FailsThatStep_EvenWhenThenExpectsIt - asserts the message starts with "Given step 1".
- 6.1: ExpectConsumerFailure_OnTheReportedMessage_Passes.
- 6.2: ExpectConsumerFailure_WhenNoConsumerFailed_FailsSayingSo - asserts the exact message of 6.2.
- 6.3: ExpectConsumerFailure_OnAnotherMessage_LetsTheStepFailOnTheReportedOne - asserts the message of 5.1 for the other message.
- 6.4: ExpectConsumerFailure_ForOneOfTwoFailures_FailsTheStepOnTheOther - asserts the message names `ShipOrder`.
- 6.5: ExpectConsumerFailure_ForAnotherConsumer_DoesNotCount - uses the plugin-author overload `ExpectConsumerFailure(new ShipOrder(cartId), "RabbitMQ queue shipping")` while the catch-up reports "RabbitMQ queue billing"; asserts the step fails on the billing failure. The RabbitMQ form itself is tested in step 3.
- extra: ExpectConsumerFailure_ComparesTheMessageOnAllFields - a failure on `OrderPlaced` with another `cartId` doesn't count.
- extra: TwoExpectationsForTheSameFailure_BothPass.
- extra: AConsumerFailure_IsRecordedOnTheCatchUpSpan - the `catch-up` span's status description holds the failure message.
- 21.1: AConsumerSkip_LetsTheNextStepRun_AndIsListedOnTheCatchUpSpan - a Given step's catch-up reports the skip, the When step runs; asserts the `catch-up` span of the Given step (read from the in-process spans, as `DiagnosticsTests` reads them) has `ogooreck.catch_up.skipped` = `["RabbitMQ queue shipping skipped ShipOrder {\"cartId\":\"…\"}: <error message>"]`.
- 21.2: ExpectConsumerSkip_OnTheSkippedMessage_Passes.
- 21.3: ExpectConsumerSkip_WhenNoConsumerSkipped_FailsSayingSo - asserts the exact message of 21.3.
- 21.4: ExpectConsumerSkip_OnASkipOfAGivenStep_FailsAsIfNothingWasSkipped.
- extra: ASkipWithoutAnError_IsListedWithoutOne - `Skipped(consumer, observed, null)`; asserts the item ends with the message's JSON.
- extra: ExpectConsumerFailure_OnASkippedMessage_FailsSayingNoConsumerFailed - a skip isn't a failure.
- extra: AFailureWhileAnotherConsumerIsStillBehind_FailsTheStepAtOnce - one catch-up reports `NotCaughtUp("A")` and waits on its token; another reports `Failed`; asserts the message of 5.1 on a clock that never moves, and that the first catch-up's token was cancelled.
- extra: AStepTrackersFailure_FailsTheStepAtOnce - an `IStepTracker` reports `Failed` after it ran the step; asserts the message of 5.1.
- extra: AStepTrackersSkip_IsListedOnTheCatchUpSpan - an `IStepTracker` reports `Skipped`; asserts `ogooreck.catch_up.skipped` on the step's `catch-up` span, as in 21.1.

Existing tests this step breaks: none.

Docs: README "What Then checks" table (`mdsource/README.source.md` 493-505) gets rows for `ExpectConsumerFailure` and `ExpectConsumerSkip`; the catch-up section explains the three outcomes (caught up, skipped, failed); the skill the same; XML docs on the four overloads.
```

---

## Step 3. RabbitMQ on the contract

```text
Use the `implement-step` skill.

What to build
The RabbitMQ plugin's catch-up reports each consumed queue, waits on the events its proxies already see instead of polling, and has no clock of its own. A message delivered again and again is a consumer failure after a configurable number of attempts; a message the consumer rejects without requeue is a skip. A test can expect either in RabbitMQ's words, and can wait only for the queues it names.

Context
- `src/dotnet/Ogooreck.RabbitMQ/RabbitMQCatchUp.cs`: `DiagnosisShareOfDeadline` (9), `PollInterval` (10), `WaitFor` (60-73) polls and throws at 90% of the deadline.
- `src/dotnet/Ogooreck.RabbitMQ/Tracking/HostState.cs`: `HandlerStarted(message, redelivered)` (71-79), `HandlerDone`, `RequeuePending`, `RequeueFailed`, `ProbeArrived`, `ProbeCounts` (102-106). `Running` and `PendingRequeues` count across the host today; this step counts them per queue (spec "RabbitMQ per queue"), so 9.1 and the message of 7.2 see only their own queue.
- `src/dotnet/Ogooreck.RabbitMQ/Proxies/ConsumerProxy.cs:34-63` (deliveries, probes, the handler call) and `ChannelProxy.cs:27-65` (ack, nack, reject with the requeue flag).
- `src/dotnet/Ogooreck.RabbitMQ/RabbitMQPlugin.cs`: `CatchingUpWith` (115) and `Register` (from 118, no `Starting` today); `PluginSettings.cs`. The `WaitingOnlyFor` check of 9.2 runs in a `Starting` the plugin registers, so it fails as a start failure.

Similar code
- `src/dotnet/Ogooreck.RabbitMQ.Tests/OwnAppTests.cs:64-81` (a blocked handler and `PassingLaterClock`).
- `src/dotnet/Ogooreck.RabbitMQ.Tests/Tracking/RequeueTrackingTests.cs` (a consumer that nacks with requeue, `NackThreeTogetherThenBlockOnTheRedelivery`).
- `src/dotnet/Ogooreck.Kafka/Decorating/KafkaPlugin.Decorating.cs:129-135` for a plugin option that returns a derived plugin.

Blocked by
Step 2

Acceptance criteria
- 7 RabbitMQ waits on its own events, with no clock and no polling.
- 7.1 GIVEN the app consumes a queue WHEN a step publishes a message the consumer handles THEN the next step runs once the probe came back and no handler is running or requeue pending, as today, woken by those events.
- 7.2 GIVEN a handler blocked past the deadline WHEN the deadline passes THEN the message lists "RabbitMQ queue <queue>: not caught up. Handlers running: 1. Requeues pending: 0." (`OwnAppTests.cs:80` changes its `Contains` to this text; `RequeueTrackingTests.cs:32` keeps its `Contains`).
- 8 A message RabbitMQ delivers again and again is a consumer failure.
- 8.1 GIVEN a consumer that nacks every delivery of `ShipOrder {cartId}` with requeue, and `ConsumerFailsAfter(attempts: 3)` WHEN the message is delivered the fourth time THEN the step fails at once with "RabbitMQ queue <queue> failed on ShipOrder {…}: delivered 4 times", or the handler's last exception when it threw.
- 8.2 GIVEN no `ConsumerFailsAfter` WHEN the same message is delivered the fourth time THEN the same happens: the default is 3 attempts.
- 8.3 GIVEN a consumer that rejects or nacks a message without requeue WHEN the step's catch-up runs THEN the queue counts as caught up, and the message counts as skipped, as in 21.1.
- 8.4 GIVEN `Messaging.RabbitMQ.ExpectQueueConsumerFailure("shipping", new ShipOrder(cartId))` and the failure of 8.1 WHEN Then runs THEN it passes. `Messaging.RabbitMQ.ExpectConsumerFailure(new ShipOrder(cartId))` passes the same way for any of its queues.
- 9 A test waits only for the queues it names.
- 9.1 GIVEN `Messaging.RabbitMQ.WaitingOnlyFor("shipping")` and a second consumed queue with a blocked handler WHEN a step ends THEN the next step runs without waiting for the second queue.
- 9.2 GIVEN `WaitingOnlyFor("billing")` for a queue the app doesn't consume WHEN the first step starts THEN it fails with "<first step>: plugin <name> failed to start: RabbitMQ plugin: WaitingOnlyFor names queue billing, but the app consumes only: shipping."
- 22 A test can expect a RabbitMQ consumer to reject a message, in RabbitMQ's words.
- 22.1 GIVEN the consumer of `shipping` rejects `ShipOrder {cartId}` without requeue WHEN Then has `Messaging.RabbitMQ.ExpectQueueConsumerRejected("shipping", new ShipOrder(cartId))` THEN it passes, and `Messaging.RabbitMQ.ExpectConsumerSkip(new ShipOrder(cartId))` passes the same way.

Tests
In `src/dotnet/Ogooreck.RabbitMQ.Tests` (Testcontainers broker, as today).
- 7.1: CatchUp_WithAClockThatNeverMoves_EndsOnceTheConsumerHandledTheMessage - the specification's clock is a `FakeTimeProvider` that is never advanced, so today's `Task.Delay(PollInterval, clock, ct)` would never wake; asserts the step after `PlaceOrder` sees the order shipped.
- 7.2: update `OwnAppTests.BlockedHandler_FailsCatchUpAtTheDeadline_NamingTheQueue` (64-81) to `Contains($"RabbitMQ queue {app.Queues.ShippingQueue}: not caught up. Handlers running: 1. Requeues pending: 0.")`. It and `RequeueTrackingTests.cs:32` swap `PassingLaterClock` for a `FakeTimeProvider` that the test advances past the deadline once the blocked handler has started (the handler completes a `TaskCompletionSource` when it blocks), because Ogooreck's deadline timer is created before the step (`StepCatchUp.cs:8`) and `PassingLaterClock` would leave it a real 2 s timer once RabbitMQ's own clock is gone. `RequeueTrackingTests.cs:32` keeps its `Contains`.
- 8.1: AMessageNackedWithRequeueEveryTime_FailsTheStepOnItsFourthDelivery - a consumer from the app's `IConnection` nacks `ShipOrder` with requeue on every delivery until the test has its failure, then acks it, so the broker stops redelivering; `ConsumerFailsAfter(attempts: 3)`; deadline 30 s on a frozen `FakeTimeProvider`; asserts the exact message with "delivered 4 times". AHandlerThatThrowsOnEveryDelivery_FailsTheStepWithItsLastException - asserts the message ends with the exception's message.
- 8.2: TheDefault_FailsOnTheFourthDelivery - the same without `ConsumerFailsAfter`.
- 8.3: AMessageRejectedWithoutRequeue_CountsAsCaughtUpAndSkipped - asserts the next step runs, no failure, and the skip on the `catch-up` span. AMessageNackedWithoutRequeue_CountsAsCaughtUpAndSkipped - the same through `BasicNack(requeue: false)`, the other path in `ChannelProxy.cs:27-65`. The rejected message is read from the delivery the proxy saw (`ConsumerProxy.cs:35-63`), through the plugin's reader.
- 8.4: ExpectQueueConsumerFailure_OnTheRedeliveredMessage_Passes; ExpectConsumerFailure_OnTheRedeliveredMessage_Passes.
- 9.1: WaitingOnlyFor_RunsTheNextStepWithoutWaitingForAnotherQueue - a second queue consumed by a consumer from the app's `IConnection` whose handler blocks on a `TaskCompletionSource` released after the test; asserts the test finishes.
- 9.2: WaitingOnlyFor_AQueueTheAppDoesNotConsume_FailsTheFirstStep - asserts the exact message of 9.2, with the plugin's name as `SpecificationSettings.cs:166-167` writes it.
- extra: TwoQueues_CountTheirHandlersApart - a blocked handler on the second queue; at the deadline asserts "RabbitMQ queue <shipping>: …" is not listed and the second queue's line says "Handlers running: 1".
- 22.1: ExpectQueueConsumerRejected_OnTheRejectedMessage_Passes; ExpectConsumerSkip_OnTheRejectedMessage_Passes; ExpectQueueConsumerRejected_ForAnotherQueue_DoesNotCount.
- extra: AMessageDeliveredThreeTimesThenHandled_IsNotAFailure - nacks twice with requeue, then acks; asserts no failure.
- extra: CatchingUpWith_AnICatchUp_ReplacesTheQueueCatchUp - as `CatchingUpWith(Func)` does today.
- extra: ExpectQueueConsumerFailure_ForAnotherQueue_DoesNotCount.

Existing tests this step breaks: `OwnAppTests.cs:64-81` and `RequeueTrackingTests.cs:32` (the clock), updated as in 7.2.

Docs: README RabbitMQ section (`mdsource/README.source.md` 294-308) and "What each plugin waits for" (312-317): queue names as consumers, `ConsumerFailsAfter`, `WaitingOnlyFor`, the four expectations; the skill; XML docs.
```

---

## Step 4. Kafka on the contract

```text
Use the `implement-step` skill.

What to build
The Kafka plugin's catch-up reports each consumer group, is woken by the `Consume` calls its proxy already sees, and is bounded only by Ogooreck's deadline: no 90% clock, no own start clock, no 10 s admin timeout, no real clock. A record the app reads again and again is a consumer failure after a configurable number of attempts. A test can expect that failure in Kafka's words, and can wait only for the groups it names.

Context
- `src/dotnet/Ogooreck.Kafka/Decorating/KafkaPlugin.Decorating.cs`: `PollInterval` (39), `CatchingUpWith` (129-135), `Start` (189-212, its own full-deadline clock at 202), `CatchUp` (214-235, 90% at 221), `Report` (305-311), `Until` (319-331).
- `src/dotnet/Ogooreck.Kafka/Decorating/TrackedConsumer.cs:72-96`: the proxy sees `Consume` and `Dispose`.
- `src/dotnet/Ogooreck.Kafka/Decorating/KafkaGroups.cs:8`: `RequestTimeout` of 10 s.
- `src/dotnet/Ogooreck.Kafka/Consuming/KafkaConsumption.cs:47` and `KafkaConsumingPlugin.cs:93`: the consuming plugin's start on the real clock.
- Confluent's admin calls and `QueryWatermarkOffsets` take a `TimeSpan` and no token (`KafkaGroups.cs:14,21,35`); they get `context.TimeLeft` from step 1.
- Step 1 already moved `Start` onto `Starting(ICatchUp)`; this step replaces its wait for partitions with the `Consume` signals. The `WaitingOnlyFor` check of 12.2 runs in that start.

Similar code
- `src/dotnet/Ogooreck.Kafka.Tests/Decorating/UnresponsiveBrokerTests.cs`, `StuckRebalanceTests.cs`, `OwnAppTests.cs:177-210`.
- Step 3's RabbitMQ catch-up for reporting consumers, `ConsumerFailsAfter` and `WaitingOnlyFor`.

Blocked by
Step 2, Step 3

Acceptance criteria
- 10 Kafka waits on its own consumers, bounded only by Ogooreck's deadline.
- 10.1 GIVEN the app's consumers WHEN a step produces a record they consume THEN the next step runs once each consumer is back in `Consume` at the end offsets, as today, woken by the `Consume` calls the plugin sees.
- 10.2 GIVEN the broker stops answering WHEN the deadline passes THEN the message lists "Kafka consumer group <group>: the broker did not answer the end offsets request." (`UnresponsiveBrokerTests.cs:27` changes from "did not answer within 1.8 seconds").
- 10.3 GIVEN consumers that never get partitions WHEN the deadline passes after the plugin starts THEN the message is the one of 2.1.
- 11 A record the app reads again and again is a consumer failure.
- 11.1 GIVEN a consumer that seeks back to the same record after each read, and `ConsumerFailsAfter(attempts: 3)` WHEN `Consume` returns that record the fourth time THEN the step fails at once with "Kafka consumer group <group> failed on <type> {…}: read 4 times".
- 11.2 GIVEN `Messaging.Kafka.ExpectConsumerGroupFailure("shop-shipping", message)` and the failure of 11.1 WHEN Then runs THEN it passes.
- 12 A test waits only for the groups it names.
- 12.1 GIVEN `Messaging.Kafka.WaitingOnlyFor("shop-shipping")` and a second group behind WHEN a step ends THEN the next step runs without waiting for the second group.
- 12.2 GIVEN `WaitingOnlyFor` names a group none of the app's consumers is in WHEN the plugin starts THEN it fails with "<first step>: plugin <name> failed to start: Kafka plugin: WaitingOnlyFor names group <group>, but the app's consumers are in: <groups>."

Tests
In `src/dotnet/Ogooreck.Kafka.Tests` (Testcontainers broker, as today).
- 10.1: CatchUp_WithAClockThatNeverMoves_EndsOnceTheConsumersAreBackAtTheEndOffsets - frozen `FakeTimeProvider`, so today's 20 ms poll would never wake; asserts the next step sees the order shipped.
- 10.2: update `UnresponsiveBrokerTests.CatchUp_WhenTheBrokerStopsAnswering_FailsSayingTheBrokerDidNotAnswer` (15-34) to `Contains($"Kafka consumer group {group}: the broker did not answer the end offsets request.")`.
- 10.3: ConsumersWithoutPartitions_FailAtTheDeadline_WithTheirProgress - as `StuckRebalanceTests`; asserts "plugin <name> didn't start within <deadline>. Kafka consumer group <group>: has no partitions assigned."
- 11.1: ARecordReadAgainAndAgain_FailsTheStepOnItsFourthRead - a consumer resolved from DI (so the plugin wraps it) seeks back to the record after each read until the test has its failure, then commits past it; `ConsumerFailsAfter(attempts: 3)`; frozen clock and a 30 s deadline; asserts the exact message with "read 4 times".
- 11.2: ExpectConsumerGroupFailure_OnTheRecordReadAgainAndAgain_Passes; ExpectConsumerFailure_OnIt_Passes.
- 12.1: WaitingOnlyFor_RunsTheNextStepWithoutWaitingForAnotherGroup - a second group whose consumer blocks in its handler.
- 12.2: WaitingOnlyFor_AGroupNoConsumerIsIn_FailsWhenThePluginStarts - asserts the exact message of 12.2, with the plugin's name as `SpecificationSettings.cs:166-167` writes it.
- 10.3: `StuckRebalanceTests.cs:31`, updated in step 1, passes unchanged.
- extra: TheConsumingPluginsStart_IsBoundedByTheSpecificationsDeadlineAndClock - `KafkaPlugin.Consuming(...)` against topics never assigned, `PassingClock`; asserts "plugin <name> didn't start within <deadline>".
- extra: ARecordReadTwiceThenCommitted_IsNotAFailure.
- extra: CatchingUpWith_AnICatchUp_ReplacesTheConsumerCatchUp - as `OwnAppTests.cs:177-193`.

Existing tests this step breaks: `UnresponsiveBrokerTests.cs:27`, updated as in 10.2.

Docs: README Kafka section (`mdsource/README.source.md` 278-292) and "What each plugin waits for": groups as consumers, `ConsumerFailsAfter`, `WaitingOnlyFor`, the two expectations; the skill; XML docs.
```

---

## Step 5. Telemetry on the contract

```text
Use the `implement-step` skill.

What to build
For an app in process, `ExpectTrace` makes the When step wait until no span is open in the traces of the test's steps, then checks the spans once. Checks that wait for something to arrive (recorders without catch-up, spans and measurements over OTLP) wake when it arrives, not every 10 ms. `OtlpReceiver` with `WaitForMetricsExport` is a catch-up that reports which service it's waiting for. `ExpectMetric` checks once after the app caught up, so a wrong expectation fails at once; the sample app's background worker gets a signal a test can wait on. A source that isn't a catch-up (an `OtlpReceiver` without `WaitForMetricsExport`, a user's own `ITelemetrySource`) is still waited on for a match.

Context
- `src/dotnet/Ogooreck/API/Telemetry/InProcessTelemetry.cs:16-40`: the `ActivityListener` handles only `ActivityStopped` (23).
- `src/dotnet/Ogooreck/API/Telemetry/ApiSpecification.Telemetry.cs:24-37` (`ExpectTrace` with `Waiting.Until`) and `TestTelemetry.cs` (the step's trace ids, `Collect`).
- `src/dotnet/Ogooreck/API/Running/Waiting.cs`: `PollInterval` and `Until`.
- `src/dotnet/Ogooreck/API/Messages/Recorded.cs:16-26`: a `Channel` behind `Add`.
- `src/dotnet/Ogooreck/API/Telemetry/OtlpReceiver.cs:118-150` (`Collect` with `WaitForMetricsExport`) and its `Sender` (from 211).
- `src/dotnet/Ogooreck/API/Steps/WhenApiSpecificationBuilder.cs:86-107`: Then's expectations before the When step.
- `ApiSpecification.Telemetry.cs:105-122` (`ExpectMetric` with `Waiting.Until`) and `TestTelemetry.Increase` (`TestTelemetry.cs:24-48`).
- `src/dotnet/Ogooreck.Sample.Api/Program.cs:276-286`: `CartExpiryWorker` records `carts.expired` from a `Channel` after `ExpireCart` answered 202.

Similar code
- `src/dotnet/Ogooreck.Api.Tests/API/Telemetry/TraceTests.cs`, `MetricTests.cs`, `ClockTests.cs`, `src/dotnet/Ogooreck.Tests/API/Telemetry/OtlpReceiverTests.cs`, `src/dotnet/Ogooreck.Aspire.Tests/WaitingAspireApiTests.cs`.
- Step 1's `ICatchUp` and the step 3 frozen-clock tests.

Blocked by
Step 1, Step 3

Acceptance criteria
- 13 `ExpectTrace` on an app in process waits for the step's spans, not for a match.
- 13.1 GIVEN Then has `ExpectTrace(...)` and a span of the test's steps ends after the When step WHEN Then runs THEN the When step's catch-up waits until no span is open in the traces of the test's steps (the Given steps, the When step and each `Eventually` attempt), and `ExpectTrace` checks the spans once.
- 13.2 GIVEN a span of the When step's trace that never ends WHEN the deadline passes THEN the message lists "spans of the When <step>: 1 open: <span name>."
- 13.3 GIVEN Then has no `ExpectTrace` WHEN a span of the step never ends THEN no step waits for it.
- 13.4 GIVEN Then has `ExpectTrace(Span("never"))` on an app in process WHEN the spans of the When step have all ended without it THEN `ExpectTrace` fails at once with "<step>: ExpectTrace(Span(never)): No span 'never'." and the finished spans of the test, without "when the deadline of … passed".
- 14 Checks without a catch-up wake when something arrives, not on a timer.
- 14.1 GIVEN a recorder without catch-up, such as `KafkaPlugin.Consuming(...)`, or spans and metrics from a telemetry source that isn't a catch-up, such as an `OtlpReceiver` or a user's own `ITelemetrySource` WHEN the expected message, span or measurement arrives THEN the expectation passes without a 10 ms poll, and at the deadline fails as today.
- 15 `OtlpReceiver` with `WaitForMetricsExport` is a catch-up.
- 15.1 GIVEN an `OtlpReceiver` with `WaitForMetricsExport = true` and Then has `ExpectMetric` WHEN the When step ends THEN the step waits for two exports of each exporting process as today, and at the deadline the message lists "metrics export of <service>: waiting for the next export.", where <service> is the process's `service.instance.id`, or its `service.name` without one, or "metrics export: no export arrived." when none came.
- 23 `ExpectMetric` checks once, after the app caught up, so a wrong expectation fails at once.
- 23.1 GIVEN Then has `ExpectMetric(...)` on an app in process WHEN the When step's catch-ups and the wait for its spans (as in 13.1) end THEN `ExpectMetric` reads the measurements and the observable instruments once: an equal increase passes, any other fails at once with "<step>: ExpectMetric(<name>, <tags>, <increase>): expected an increase of <increase> since the baseline, but found <found>."
- 23.2 GIVEN the sample app's `CartExpiryWorker`, a background service that records `carts.expired` after `ExpireCart` has answered WHEN a test registers an `ICatchUp` that waits until the worker has handled every expiry it was given THEN `ExpectMetric("carts.expired", ...)` passes.
- 23.3 GIVEN an `OtlpReceiver` with `WaitForMetricsExport = true` WHEN its export catch-up of 15.1 ends THEN `ExpectMetric` checks once, as in 23.1; without `WaitForMetricsExport` it waits for a match as in 14.1.

Tests
- 13.1: SpansOfAGivenStepStillOpen_AreWaitedForBeforeExpectTrace - a Given `Action` starts an `Activity` under `ctx.Traceparent` that a registered catch-up of the When step ends; asserts `ExpectTrace` finds it.
- 13.1: ExpectTrace_OnASpanThatEndsAfterTheStep_PassesOnceItEnds - in `src/dotnet/Ogooreck.Api.Tests/API/Telemetry/TraceTests.cs`: an `Action` step starts an `Activity` under `ctx.Traceparent` and hands it to a task that stops it when a `TaskCompletionSource` completes; a test `ICatchUp` registered on the specification completes it; asserts `ExpectTrace` passes and the spans catch-up ran after the registered one.
- 13.2: ASpanOfTheStepThatNeverEnds_FailsAtTheDeadline_NamingIt - `FakeTimeProvider` advanced past the deadline by a registered catch-up; asserts "spans of the When action: 1 open: <name>."
- 13.3: ASpanThatNeverEnds_WithoutExpectTrace_DoesNotHoldTheStep - asserts the test passes.
- 13.4: update `TraceTests.ExpectTrace_WithNoSpansOfTheTest_FailsListingNone` (162-174) to drop `PassingClock` and assert "When action: ExpectTrace(Span(never)): No span 'never'.{NewLine}Finished spans of the test:…".
- Tests whose point is a deadline keep it with something that still waits at the deadline (qa 119): `ClockTests.ExpectationThatNeverHolds_FailsAtTheDeadlineOfTheClock` (18-27) uses `ExpectPublishedIn` on a recorder without catch-up that never gets the message, and asserts the message names the deadline 00:01:00; `SharedAppTests.With_ChangesTheDeadlineOfTheVariantOnly` (46-57) and `ConfigurationTests.cs:18-24` (`…FailsAtTheConfiguredDeadline_NotTheDefault`) use a catch-up that never ends, asserting "the app didn't catch up within <their deadline>."
- 14.1: ExpectPublished_WithoutCatchUp_WithAClockThatNeverMoves_PassesWhenTheMessageArrives - in `src/dotnet/Ogooreck.Api.Tests/API/Messages/RecordedMessageTests.cs`, a recorder without catch-up holding one unrelated message, a frozen `FakeTimeProvider`; the `read` function given to `Recording(recorded, read)` completes a `TaskCompletionSource` when the first check reads the unrelated message, and only then a task adds the expected one, so it arrives after a check failed; today's `Task.Delay(PollInterval, clock)` would never wake. ExpectMetric_OverOtlp_PassesWhenTheMeasurementArrivesAfterACheck - in `OtlpReceiverTests`, an `OtlpReceiver` without `WaitForMetricsExport`, wrapped in an `ITelemetrySource` whose `Collect` (called before each check) completes a `TaskCompletionSource`; the test posts the export only after it, on a frozen clock.
- 15.1: AMetricsExportThatNeverComes_FailsAtTheDeadline_NamingTheService - in `OtlpReceiverTests`, as `ExpectMetric_WithWaitForMetricsExport_FailsAtTheDeadlineWhenNoExportArrivesAfterTheBaseline` (373-401): exports with `service.instance.id` "shop-1" are posted until the When step ran, then the test advances the `FakeTimeProvider` past the deadline; asserts "metrics export of shop-1: waiting for the next export.". NoMetricsExportAfterTheWhenStep_FailsSayingNoneArrived - no export at all after the baseline; asserts "metrics export: no export arrived.".
- extra: AStepWithoutExpectMetric_DoesNotWaitForAMetricsExport - `WaitForMetricsExport = true`, a Given step and a When step, Then without `ExpectMetric`, a frozen clock and no export after the baseline; asserts the test passes. `OtlpReceiverTests.cs:355-369` (the baseline's export wait) passes unchanged.
- extra: ExpectTrace_OnAnOtlpReceiver_StillWaitsForAMatch - the receiver has no spans catch-up; asserts it passes when the span arrives later.
- extra: TwoSpansOpen_AreBothNamed - asserts "2 open: <a>, <b>".
- 23.1: update `MetricTests.ExpectMetric_WithNoMatchingTags_FailsAtTheDeadlineWithIncreaseZero` (106-117), renamed `ExpectMetric_WithNoMatchingTags_FailsAtOnceWithIncreaseZero`, to the exact message "When request POST /carts/{cartId}/orders: ExpectMetric(orders.placed, {channel=phone}, 1): expected an increase of 1 since the baseline, but found 0." with no `PassingClock`; ExpectMetric_OnAMeasurementInsideASpanThatEndsAfterTheStep_CountsIt - an `Action` records a counter inside an `Activity` under `ctx.Traceparent` that ends after the step, as in 13.1; asserts the increase of 1. Update `MetricTests.cs:56` (`Equal`) and `:93` (`Contains`) to end at "but found 2." and "but found 1." (qa 119), and `ObservableMetricTests.ExpectMetric_OnAnObservableCounter_UsesCumulativeValues` (18-34) to drop `PassingClock` and assert "… expected an increase of 7 since the baseline, but found 2."
- 23.2: update `MetricTests.ExpectMetric_CountsAMeasurementWithoutATraceIdByTags` (97-103): the sample's `CartExpiryWorker` signals each expiry it handled, and the test registers, through `api.With(...)`, an `ICatchUp` that waits until every expiry written to the channel is handled; asserts the test passes.
- 23.3: ExpectMetric_WithWaitForMetricsExport_ChecksOnceAfterTheExport - in `OtlpReceiverTests`, after the two exports; asserts it fails at once with the found value when it differs. `OtlpReceiverTests.ExpectMetric_OverOtlp_SumsDeltasAndSubtractsTheCumulativeBaseline` (418-440) passes unchanged.

Existing tests this step breaks:
- `ClockTests.cs:18-27`, `SharedAppTests.cs:46-57`, `ConfigurationTests.cs:18-24` and `TraceTests.cs:162-174`, updated as in 13.4.
- `TraceTests.cs:27-41` (`ExpectTrace_WithAWrongChild_FailsAtTheDeadlineDescribingTheFinishedSpans`): drop `PassingClock`, rename it `ExpectTrace_WithAWrongChild_FailsAtOnceDescribingTheFinishedSpans`, and end the `StartsWith` text at "below '{PlaceOrderSpan}'." without ", when the deadline of 00:00:02 passed".
- `TraceTests.cs:53`, `:70` and `:151`: drop `PassingClock`, whose deadline would now pass while "handle OrderPlaced" is still open (`Ogooreck.Sample.Api/Program.cs:225-230`) and fail with "didn't catch up"; their `Contains` hold.
- `TraceTests.ExpectTrace_WaitsForASpanThatFinishesAfterTheResponse` (88-102): `ExpectResponse` now runs after the spans catch-up, so releasing the handler there would wait for the deadline; the test releases it from a catch-up registered through `api.With(...)`, and keeps its name.
- `TraceTests.CancellingThen_WhileExpectTraceWaits_NamesTheExpectation` (177-190): in process `ExpectTrace` no longer waits, so the test uses its own `ITelemetrySource` that wraps `InProcess()` and cancels at the first check, as `MetricTests.cs:145-160` does; the message stays.
- `MetricTests.cs:56`, `:93`, `:97-103`, `:106-117` and `ObservableMetricTests.cs:18-34`, updated as in 23.1 and 23.2.
- `OtlpReceiverTests.cs:400`: the message becomes the one of 15.1.
- `MetricTests.cs:121-135` (its own source still waits), `WaitingAspireApiTests`, `OtlpReceiverTests.cs:355-369` and `ClockTests.cs:71` (`NeverCollecting`) pass unchanged.

Docs: README "Traces and metrics" (`mdsource/README.source.md` 374-384: `ExpectMetric` checks once, and a background worker needs a catch-up) and "Apps out of process" (394-402); the skill; XML docs of `ExpectTrace` and `ExpectMetric`, and of `ExpectCorrelatedTrace` (`src/dotnet/Ogooreck/API/Telemetry/ApiSpecification.Telemetry.cs:67`, "Put it after an ExpectTrace that waits for the last span", which stops being true).
```

---

## Step 6. Marten on the contract

```text
Use the `implement-step` skill.

Blocked by
Step 2, and the proof of concept of spec Q3. This prompt is finished after it.

Acceptance criteria
- 16 Marten waits on its projections' progress, with no clock and no polling.
- 16.1 GIVEN an async projection WHEN a step appends an event THEN the next step sees the projection (`ProjectionCatchUp_MakesAReadOfAnAsyncProjectionSeeTheGivenStepsEvent` keeps passing), woken by the shard state tracker.
- 16.2 GIVEN a projection behind past the deadline WHEN the deadline passes THEN the message lists "Marten projection <shard>: processed up to event <n> of <m>."
- 17 A projection that fails is a consumer failure.
- 17.1 GIVEN a projection that throws on `OrderPlaced`, in an app that turned Marten's skipping off WHEN Marten stops the shard THEN the step fails at once with "Marten projection <shard> failed on OrderPlaced {…}: <Marten's message>".
- 17.2 GIVEN `Events.Marten.ExpectProjectionFailure<OrderStatus>(new OrderPlaced(cartId))` and the failure of 17.1 WHEN Then runs THEN it passes.
- 18 A test waits only for the projections it names.
- 18.1 GIVEN `Events.Marten.WaitingOnlyFor<CartView>()` and a second projection behind WHEN a step ends THEN the next step runs without waiting for the second projection.
- 24 A projection event Marten skips doesn't stop the test, and a test can expect the skip in Marten's words.
- 24.1 GIVEN a projection that throws on `OrderPlaced` and Marten's default `SkipApplyErrors = true` WHEN Marten skips the event THEN the next step runs, and the skip is recorded as in 21.1.
- 24.2 GIVEN that skip WHEN Then has `Events.Marten.ExpectProjectionSkipped<OrderStatus>(new OrderPlaced(cartId))` THEN it passes.
- 25 Marten waits only for what its setup runs, with no switch.
- 25.1 GIVEN an app with no async projections WHEN a step appends an event THEN the step's catch-up returns at once (`EventSetupTests.AppendingToAStringStream_RecordsTheEvents` passes with `.Use(EventStore.Marten)`).
- 25.2 GIVEN an app with async projections and no daemon WHEN a step appends an event THEN the step's catch-up returns at once, and the span `Marten wait for the async projections` has the attribute `ogooreck.marten.daemon_running` = `false`.

Context known so far
- `src/dotnet/Ogooreck.Marten/MartenPlugin.cs`: `StaleCheck` (35), `Register` (73-81), `WaitForProjections` (101-128) with the 90% clock (110).
- `IDocumentStore.Storage.Database.Tracker` is a JasperFx `ShardStateTracker` with `Subscribe(IObserver<ShardState>)`, `CurrentStates()` and `HighWaterMark`; `ShardState` has `ShardName`, `Sequence`, `Failure` (`ShardFailure` with `Event.EventId` and `Event.Sequence`) and `PauseReason` (Marten 9.58.0, by reflection).
- `src/dotnet/Ogooreck.Marten.Tests/MartenPluginTests.cs:97-123` and the fixture `MartenApi.WithStalledProjections` are rewritten with a daemon running and a projection that waits for the test to release it; `:121` was updated in step 1.
- `MartenPlugin.WithoutCatchUp()` (70) is removed, with `MartenApi.WithoutCatchUp` (`Fixtures/MartenApi.cs:14-15`), the test `MartenPluginTests.cs:57-65` (core covers the rule in `RecordedMessageTests.cs:156`) and the README row (`mdsource/README.source.md:315`); `EventSetupTests.cs:119` uses `.Use(EventStore.Marten)`.
```

---

## Step 7. Wolverine on the contract

```text
Use the `implement-step` skill.

Blocked by
Step 2, and the proof of concept of spec Q3. This prompt is finished after it.

Acceptance criteria
- 19 A message Wolverine dead-letters doesn't stop the test, and a test can expect it in Wolverine's words.
- 19.1 GIVEN a handler that throws on `ShipOrder` until Wolverine moves it to its dead letter queue WHEN the step's tracked session ends THEN the next step runs, and the skip is recorded as in 21.1 with the consumer "Wolverine handler of ShipOrder".
- 19.2 GIVEN that skip WHEN Then has `Messaging.Wolverine.ExpectDeadLettered(new ShipOrder(cartId))` THEN it passes.
- 20 Wolverine's tracked session ends when Ogooreck stops waiting.
- 20.1 GIVEN a handler that keeps sending messages WHEN the deadline passes THEN the session ends then, not at twice the deadline, and the next Wolverine step doesn't wait for it.
- 26 A message Wolverine requeues again and again is a consumer failure.
- 26.1 GIVEN a handler whose error policy requeues `ShipOrder` on every failure, and `ConsumerFailsAfter(attempts: 3)` WHEN the message is delivered the fourth time THEN the step fails at once with "Wolverine handler of ShipOrder failed on ShipOrder {…}: <exception>".
- 26.2 GIVEN that failure WHEN Then has `Messaging.Wolverine.ExpectHandlerFailure(new ShipOrder(cartId))` THEN it passes.

Context known so far
- `src/dotnet/Ogooreck.Wolverine/WolverinePlugin.cs`: `Register` (79-86), `Tracked` (88-105) with `TrackActivity(registration.Deadline * 2)` (95) and `oneSessionAtATime`; `Published` is filled from `session.Sent` (97-99).
- `ITrackedSession` has `Status` (`Active`, `Completed`, `TimedOut`), `MessageFailed`, `MovedToErrorQueue` and `AllExceptions()`; `TrackedSessionConfiguration` has `Timeout(TimeSpan)`, `DoNotAssertOnExceptionsDetected()` and `WaitForCondition(ITrackedCondition)` (`Record`, `IsCompleted`); `ExecuteAndWaitAsync` takes no `CancellationToken` (WolverineFx 6.63.0, by reflection). By default the session throws an `AggregateException` of handler exceptions and times out after 5 s (Wolverine testing docs).
```

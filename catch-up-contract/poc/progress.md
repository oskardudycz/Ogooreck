# Q3 proof of concept: Marten 9.58.0 and WolverineFx 6.63.0

All answers below come from code that ran against real Marten on PostgreSQL 18.7 (Testcontainers 4.16.0) and a real Wolverine host with local queues, on .NET 11. The source of Marten (commit 8ed8870), JasperFx v2.100.0 and Wolverine (commit 0e32299) was read only to explain what the runs showed.

POC folder: `/tmp/claude-1000/-home-oskar-repos-Ogooreck/f085107c-df56-4980-b01f-691ef061dfd3/scratchpad/poc/` with `marten/` (console app: `Program.cs`, `TargetScenario.cs`, `Domain.cs`, `Recorder.cs`, `DeadLetterListener.cs`) and `wolverine/` (console app: `Program.cs`, `Handlers.cs`). Each run's full output is in the `out-*.log` files next to the code. Run with `dotnet run -- <scenario>`.

The log lines start with the local wall clock. `ShardState.Timestamp` is UTC, one hour behind. WSL moved the wall clock by about 2 s twice during the Wolverine runs, so durations are taken from a `Stopwatch` ("session returned after N ms"), not from the timestamps.

## (a) Marten: what `ShardStateTracker` publishes

Setup: `OrderStatusProjection: SingleStreamProjection<OrderStatus, Guid>` registered `Async`, whose `Apply(Boom, OrderStatus)` throws `InvalidOperationException`. The test appends `ItemAdded, Boom, ItemAdded` to one stream (sequences 1, 2, 3). A recorder subscribed with `store.Storage.Database.Tracker.Subscribe(observer)` logs every field that is set. `AddAsyncDaemon(DaemonMode.Solo)`, `UseListenNotifyForEventAppends = true`.

### (a)(1) Apply throws, default error options (skip)

Observed: no state with `Failure` or `Exception` arrives, and no `ShardAction.Skipped` for the shard. The shard publishes plain `Updated` states up to `Sequence=3`, which equals the high-water mark. The view has `Count=2`, so the event was skipped. The only trace of the skip is a `DeadLetterEvent` document, which Marten writes in the background through a store session. A store-level `DocumentSessionListenerBase` sees it in `AfterCommitAsync` (`commit.Inserted`). The daemon stays `Running`, `HasAnyPaused=False`. Code: `marten/Program.cs` `Scenarios.Skip`, `marten/DeadLetterListener.cs`; output `out-skip.log`, `out-skip-repeat.log`.

```
Errors: SkipApplyErrors=True SkipUnknownEvents=True SkipSerializationErrors=True
11:39:33.132 | [skip] ShardName=HighWaterMark, Action=Updated, Sequence=3, ...
11:39:33.256 | LOG fail: ... Subscription OrderStatus:All failed while creating a SQL batch for updates for events from 0 to 3 JasperFx.Events.Daemon.ApplyEventException: Failure to apply event #2 Id(acf72e20-...)  ---> System.InvalidOperationException: Boom applied to order 6bc1b1e9-...
11:39:33.274 | [listener] AfterCommitAsync saw DeadLetterEvent: ProjectionName=OrderStatus ShardName=All EventSequence=2 ExceptionType=InvalidOperationException ExceptionMessage=Failure to apply event #2 Id(acf72e20-...)
11:39:33.294 | [skip] ShardName=OrderStatus:All, Action=Updated, Sequence=3, Mode=continuous, AgentStatus=Running, LastAdvanced=10:39:33.294, ...
11:39:33.294 | [skip] ShardName=OrderStatus:All, Action=Updated, Sequence=3, Mode=continuous, ...
11:39:34.398 | OrderStatus view: Count=2
11:39:34.421 | dead letter events: 1
11:39:34.424 | daemon.IsRunning=True HasAnyPaused=False StatusFor(OrderStatus:All)=Running
```

In 6 of 6 runs the listener saw the `DeadLetterEvent` 5 to 20 ms before the shard's `Updated` to `Sequence=3`. The code does not promise this order: `GroupedProjectionExecution.buildBatchWithSkipping` posts the dead letter to a `RetryBlock` (`JasperFxAsyncDaemon.RecordDeadLetterEventAsync` → `_deadLetterBlock.PostAsync`), and `MartenDatabase.StoreDeadLetterEventAsync` writes it with `store.LightweightSession(...)` while the shard rebuilds and commits the batch. `ShardAction.Skipped` exists, but only the high-water agent publishes it, for sequence gaps (`ShardStateTracker.MarkSkippingAsync`), not for skipped events. The `DeadLetterEvent` carries `ProjectionName`, `ShardName` (the shard key, `All`), `EventSequence`, `ExceptionType` (the inner exception's type) and `ExceptionMessage`, which is the wrapper's message ("Failure to apply event #2 Id(...)"), not the projection's message. It has no event id or event data, so the event must be found by its sequence.

### (a)(2) Apply throws, `SkipApplyErrors = false`

Observed: Marten does not retry inside the agent. 8 ms after the first failure log the shard publishes `Action=Paused, AgentStatus=Paused, Sequence=0` with `PauseReason`, `Exception` and `Failure` set. `Sequence` stays at 0, the last committed position, so the good event #1 in the same batch is not applied either. The daemon's health check (`HealthCheckPollingTime`, default 5 s) restarts the paused agent: about 5.8 s later it publishes `Action=Started`, fails on the same event and publishes `Paused` again with the same `Failure`. The high-water mark keeps moving (`Sequence=4` after one more append) while the shard stays paused. `WaitForNonStaleProjectionDataAsync` times out. Code: `Scenarios.NoSkip`; output `out-noskip.log`.

```
11:39:46.390 | LOG fail: ... Subscription OrderStatus:All failed while creating a SQL batch for updates for events from 0 to 3 ... ApplyEventException ...
11:39:46.398 | [noskip] ShardName=OrderStatus:All, Action=Paused, Sequence=0, Mode=continuous, AgentStatus=Paused,
    PauseReason=JasperFx.Events.Daemon.ApplyEventException: Failure to apply event #2 Id(34fa05f6-...) at ...GroupedProjectionExecution.executeRangeAsync ...,
    Exception=ApplyEventException: Failure to apply event #2 Id(34fa05f6-...) | inner=InvalidOperationException: Boom applied to order 7c7c36b3-...,
    Failure={Category=ApplyEvent, ExceptionType=JasperFx.Events.Daemon.ApplyEventException, RootExceptionType=System.InvalidOperationException,
             Message=Failure to apply event #2 Id(34fa05f6-...), Event=event #2 (boom) on stream 7c7c36b3-... for tenant '*DEFAULT*', DeadLetterEventId=, IsTransient=False}
11:39:51.257 | WaitForNonStaleProjectionDataAsync threw System.TimeoutException: The projection shards (in total of 2) haven't been completely started within the timeout span
11:39:52.240 | [noskip] ShardName=OrderStatus:All, Action=Started, Sequence=0, Mode=continuous, AgentStatus=Running
11:39:52.244 | [noskip] ShardName=OrderStatus:All, Action=Paused, Sequence=0, ... (same Exception and Failure)
11:39:55.889 | daemon.IsRunning=True HasAnyPaused=True StatusFor(OrderStatus:All)=Paused
11:39:55.889 | agent OrderStatus:All Status=Paused Position=0
11:39:57.896 | tracker.HighWaterMark=4
```

The source agrees: every daemon failure goes through `SubscriptionAgent.ReportCriticalFailureAsync`, which publishes `Paused` (or `Stopped` for `ProgressionProgressOutOfOrderException`) with `Exception`, `PauseReason = failure.Detail` and `Failure = ShardFailure.For(ex, ...)`. `Failure.Event` (`EventFailureDetails`) carries `Sequence`, `EventTypeName`, `StreamId` or `StreamKey` and `TenantId`.

### (a)(3) Normal progress, high-water mark, and late subscribers

Observed: the high-water agent publishes `ShardName=HighWaterMark` states, `Started` once, then `Updated` when the mark moves and about once a second as a heartbeat. Each shard publishes `Started` once, then two `Updated` states per batch with the same `Sequence`: one with `AgentStatus=Running` and `LastAdvanced`, one without. The high-water mark moves first, then the shards follow. When all is done, `tracker.HighWaterMark` (5) equals every shard's `Sequence` (5). On host stop each shard publishes `Stopped`. Code: `Scenarios.Progress`; output `out-shards-progress.log`.

```
11:38:02.356 | appended 3 event(s) to 6956c847-...: ItemAdded, ItemAdded, ItemAdded
11:38:02.372 | [before-start] ShardName=HighWaterMark, Action=Updated, Sequence=3, ...
11:38:02.373 | appended 2 event(s) to b970f732-...: ItemAdded, ItemAdded
11:38:02.386 | [before-start] ShardName=HighWaterMark, Action=Updated, Sequence=5, ...
11:38:02.386 | [before-start] ShardName=SnapView:All, Action=Updated, Sequence=3, ..., AgentStatus=Running, LastAdvanced=...
11:38:02.405 | [before-start] ShardName=OrderStatus:All, Action=Updated, Sequence=3, ...
11:38:02.409 | [before-start] ShardName=OrderStatus:All, Action=Updated, Sequence=5, ...
11:38:02.410 | [before-start] ShardName=Totals:All, Action=Updated, Sequence=5, ...
11:38:03.639 | tracker.HighWaterMark=5
11:38:03.639 |   CurrentStates: ShardName=OrderStatus:All, Action=Updated, Sequence=5, ...
```

Right after an append the tracker's high-water mark lags: it read 0 while sequences 1 and 2 were already committed, and moved to 2 about 16 ms later. `IEvent.Sequence` is already set in a session listener's `AfterCommitAsync`, even with the default `EventAppendMode.QuickWithServerTimestamps`, and `store.Storage.Database.FetchHighestEventSequenceNumber()` returned 2 at once. Code: `marten/TargetScenario.cs`; output `out-target.log`.

```
11:41:16.012 | [listener] AfterCommitAsync event item_added Sequence=1 Version=1
11:41:16.012 | [listener] AfterCommitAsync event item_added Sequence=2 Version=2
11:41:16.015 | right after append: FetchHighestEventSequenceNumber=2 tracker.HighWaterMark=0 OrderStatus:All=0
11:41:16.032 | [target] ShardName=HighWaterMark, Action=Updated, Sequence=2, ...
11:41:16.172 | [target] ShardName=OrderStatus:All, Action=Updated, Sequence=2, ...
```

`Subscribe` does not replay. An observer that subscribed after all progress got nothing until the next high-water heartbeat about 1 s later, and then only new states. `CurrentStates()` and `CurrentState(name)` return the last state of each shard, including `Failure` on a paused shard, so a catch-up can subscribe first and then read the snapshot.

```
11:38:03.639 | subscribed late, after all progress; waiting 1 s to see if anything replays
11:38:04.391 | [late] ShardName=HighWaterMark, Action=Updated, Sequence=5, ... (the next heartbeat)
11:38:04.644 | late subscriber received 1 state(s) without a new append
```

### What this means for the design (a)

16.1 can be built as written: the tracker wakes the catch-up on every shard and high-water change, with no polling. Subscribe first, then read `CurrentStates()`, because `Subscribe` doesn't replay. The target must be the highest sequence the step appended (from `IEvent.Sequence` in the listener Ogooreck already registers, or one `FetchHighestEventSequenceNumber()` call), not `tracker.HighWaterMark`, which lags the append by about 20 ms and would let a catch-up return before the projection saw the event.

16.2 can be built: "processed up to event <n> of <m>" is the shard's last `Sequence` and the target sequence.

17.1 and 17.2 can be built: with skipping off, the shard publishes `Paused` with `Failure` and `Exception` at once, with no retry first. `Failure.Event.Sequence` finds the event among the recorded appended events. Two details for the spec: Marten restarts the shard every 5 s, so a `Started` after a `Paused` must not clear the failure; and "<Marten's message>" has to choose between `Failure.Message` ("Failure to apply event #2 Id(...)") and the projection's own message in `Exception.InnerException.Message`.

24.1 and 24.2 cannot be built from the tracker, because a skip publishes no state. They can be built from the `DeadLetterEvent` that a store-level session listener sees, but with two limits. First, the dead letter is written in the background, so the code does not guarantee it is seen before the shard reaches the target (it was, 6 of 6 times, by 5 to 20 ms). Second, it does not store the projection's exception message, only the exception type and the wrapper message, so "<error message>" in 21.1 can only be "Failure to apply event #2 Id(...)" plus the type.

## (b) Marten: from a view type to its shard names

Observed: `ProjectionOptions.AsyncShardsPublishingType(typeof(TView))` returns the `ShardName[]` whose `Identity` is exactly the `ShardState.ShardName` the tracker publishes. It works for a `SingleStreamProjection<OrderStatus, Guid>`, for `Snapshot<SnapView>(SnapshotLifecycle.Async)` and for a `MultiStreamProjection<Totals, string>`. `TryFindAggregate(type, out var projection)` also works: the result is an `IProjectionSource<IDocumentOperations, IQuerySession>` whose `Shards()` give the same names. `TryFindAsyncShard` takes a shard identity ("OrderStatus:All"), not a type or projection name. Code: `Scenarios.Shards`; output `out-shards-progress.log`.

```csharp
var projections = ((StoreOptions)store.Options).Projections;
var shardNames = projections.AsyncShardsPublishingType(typeof(OrderStatus)).Select(name => name.Identity);
```

```
AsyncShardsPublishingType(OrderStatus) = [OrderStatus:All]
TryFindAggregate(OrderStatus) = True OrderStatusProjection
   as IProjectionSource: Name=OrderStatus Version=1 Shards=[OrderStatus:All]
AsyncShardsPublishingType(SnapView) = [SnapView:All]
AsyncShardsPublishingType(Totals) = [Totals:All]
TryFindAsyncShard("OrderStatus") = False
TryFindAsyncShard("OrderStatusProjection") = False
TryFindAsyncShard("OrderStatus:All") = True OrderStatus:All
ShardState.ShardName seen by the tracker: SnapView:All, OrderStatus:All, HighWaterMark, Totals:All
```

Not tested: a projection with an explicit name, a projection version above 1, sharded or multi-tenant projections, and projections with no view type (`EventProjection`).

### What this means for the design (b)

18.1 can be built as written: `WaitingOnlyFor<CartView>()` maps to `AsyncShardsPublishingType(typeof(CartView))`, and the plugin compares `ShardName.Identity` with `ShardState.ShardName`. 17.2 and 24.2 can use the same map from `TView` to the shard. A `DeadLetterEvent` names its shard as `ProjectionName` plus `ShardName` (the key), which joins to `<ProjectionName>:<ShardName>`.

## (c) Marten: is a daemon running?

Observed on a started host, per setup. Code: `Scenarios.Daemon`; output `out-daemon.log`.

| Setup | `HasAnyAsyncProjections()` | `Projections.AsyncMode` | `IProjectionCoordinator` in DI | tracker states after an append |
|---|---|---|---|---|
| async projections, no `AddAsyncDaemon` | True | Disabled | null | 0 |
| async projections, `AddAsyncDaemon(Disabled)` | True | Disabled | null | 0 |
| async projections, `AddAsyncDaemon(Solo)` | True | Solo | `ProjectionCoordinator` (Mode=Solo) | 12 |
| no projections, `AddAsyncDaemon(Solo)` | False | Solo | `ProjectionCoordinator` | 0 |
| inline projection only, `AddAsyncDaemon(Solo)` | False | Solo | `ProjectionCoordinator` | 0 |
| no projections, no daemon | False | Disabled | null | 0 |

`daemon.IsRunning` is not a usable signal at the start of a test: with `Solo` and async projections it was `False` right after `host.StartAsync()` returned and turned `True` about 80 ms later, and the shards published `Started` about 200 ms after the host start. With `Solo` and no async projections it stays `False`.

```
11:41:15.800 | host started: daemon.IsRunning=False agents=0 tracker.HighWaterMark=0 AsyncMode=Solo
11:41:15.880 | daemon.IsRunning=True agents=0
11:41:15.994 | [target] ShardName=OrderStatus:All, Action=Started, Sequence=0, ...
```

With async projections and no daemon, Marten logs "Warning: The async daemon is disabled. Projections ... will not be executed without the async daemon enabled" at start, and `WaitForNonStaleProjectionDataAsync` throws `TimeoutException` "... There is no recorded projection, subscription, or even high water mark activity detected. Is the daemon started correctly?".

Not tested: `DaemonMode.HotCold` on a node that is not the leader, and `DaemonMode.ExternallyManaged` (Wolverine-managed distribution). In both, `AsyncMode` is not `Disabled`, but this process may not run the shards.

### What this means for the design (c)

25.1 can be built as written: `((StoreOptions)store.Options).Projections.HasAnyAsyncProjections()` is false, so the catch-up returns at once. 25.2 can be built: `Projections.AsyncMode == DaemonMode.Disabled` (or no `IProjectionCoordinator` in the app's services) gives `ogooreck.marten.daemon_running = false`. Use these configuration values, not `IsRunning`. HotCold and ExternallyManaged are open: there the catch-up would wait for shards another process runs.

## (d) Wolverine: `TrackActivity().Timeout(...).WaitForCondition(ITrackedCondition)`

Setup: one host, local queues, `RecordingCondition` that logs each `Record(EnvelopeRecord)` and each `IsCompleted()` call. Handlers: `Ping` (300 ms, returns `Pong`), `Pong` (300 ms), `Slow` (3 s), `AlwaysFails` (throws), `RequeuedForever` (throws `ForeverException`, policy `opts.OnException<ForeverException>().RequeueIndefinitely()`), `KeepsSending` (sends itself every 100 ms, stops after 40). Code: `wolverine/Program.cs`, `wolverine/Handlers.cs`.

### (d)(1) Is `Record` called live?

Observed: yes. `TrackedSession.Record` first updates the envelope history, then calls `condition.Record(record)` on the thread that reports the event, in the same millisecond as the handler. `MovedToErrorQueue` and `Requeued` arrive live too. A dead-lettered message gave no `MessageFailed` record: the dead letter path reports only `MovedToErrorQueue`, and that record carries the exception. `Requeued` and `ExecutionFinished` records carry no exception. Output `out-live.log`, `out-deadletter.log`, `out-requeue.log`.

```
11:44:38.005 | [all-complete] Record ExecutionStarted Ping ... attempt=0 IsComplete=False
11:44:38.005 | handler Ping 2 started
11:44:38.309 | handler Ping 2 returns Pong
11:44:38.309 | [all-complete] Record ExecutionFinished Ping ... attempt=1 IsComplete=True
11:44:38.309 | [all-complete] Record Sent Pong ... destination=local://pong/

11:45:59.256 | handler AlwaysFails 2 attempt 1 throws
11:45:59.257 | [all-complete] Record ExecutionFinished AlwaysFails ... attempt=1 IsComplete=True exception=:
11:45:59.257 | [all-complete] Record MovedToErrorQueue AlwaysFails ... attempt=1 IsComplete=True exception=InvalidOperationException: AlwaysFails 2 failed on attempt 1

11:46:11.021 | handler RequeuedForever 2 attempt 1 throws
11:46:11.021 | [fourth-attempt] Record ExecutionFinished RequeuedForever envelope=08df4e05-fb70-eb17-... attempt=1 IsComplete=True exception=:
11:46:11.021 | [fourth-attempt] Record Requeued RequeuedForever envelope=08df4e05-fb70-eb17-... attempt=1 IsComplete=False exception=:
11:46:11.021 | [fourth-attempt] Record ExecutionStarted RequeuedForever envelope=08df4e05-fb70-eb17-... attempt=1 IsComplete=False exception=:
```

A requeued envelope keeps its `Id`, and `AttemptNumber` grows by one per delivery.

### (d)(2) Can a condition end the session early?

Observed: yes. A condition that returns true on the `ExecutionStarted` of `Slow` ended the session after 27 ms, while the handler ran 3 more seconds. The session's `Status` is `Completed`. Output `out-api-live-early-outside.log`.

```
11:44:03.650 | [started-slow] Record ExecutionStarted Slow ...
11:44:03.650 | [started-slow] IsCompleted() -> True
11:44:03.650 | condition completes on ExecutionStarted of Slow: session returned after 27 ms, Status=Completed, records=3
11:44:03.651 | handler Slow 1 started
11:44:06.648 | handler Slow 1 finished
```

A condition replaces Wolverine's own completion rule, it doesn't add to it: once any condition is registered, `TrackedSession.IsCompleted()` returns `_conditions.All(x => x.IsCompleted())` and no longer checks the envelope histories. A condition that wants the default "all activity done" must re-create it. A condition that returns true when every record it has seen is complete matched the default in 12 of 14 runs (session ended after about 600 ms, when `Pong` finished). In 2 of 14 runs it ended the session after 0 to 2 ms, while `Ping` was just starting. The cause is a race: `IsCompleted()` runs from another thread (the check after the step) between Wolverine's history update and the `condition.Record` call, so the condition evaluates a list that is missing the newest record. Output `out-live-2.log`:

```
11:44:59.267 | [all-complete] Record ExecutionStarted Ping ...
11:44:59.267 | [all-complete] IsCompleted() -> True over [Sent:True, Received:False]   (result computed before Received was added; the list was printed after)
11:44:59.267 | handler Ping 2 started
11:44:59.267 | condition = all records complete: session returned after 0 ms, Status=Completed, records=3
```

### (d)(3) What happens at the timeout?

Observed: with the default assertions, `ExecuteAndWaitAsync` throws `System.TimeoutException` with no inner exception, about the timeout after the start. The message is "This TrackedSession timed out before all activity completed." followed by an "Activity detected:" grid of every record, and the conditions when there are any. No session object is returned, so `Status` can't be read. With `DoNotAssertOnTimeout()` the session is returned with `Status=TimedOut` and all records so far. A condition holds every record it received, so its records are available either way. When the step itself runs longer than the timeout, the session throws the same `TimeoutException` with an inner `TimeoutException` (from `WaitAsync(Timeout)` around the step), and the step keeps running. Output `out-timeout.log`.

```
11:45:32.306 | default asserts, KeepsSending, Timeout 1 s: session threw after 1044 ms System.TimeoutException (inner ): This TrackedSession timed out before all activity completed.
      Activity detected:
      | Message Id                             | Message Type   | Time (ms)   | Event      |
      | 08df4e05-e3c1-e83d-0015-5d027c0b0000   | KeepsSending   |           19| Sent       |
      ...
11:45:33.309 | DoNotAssertOnTimeout, KeepsSending, Timeout 1 s: session returned after 1001 ms, Status=TimedOut, records=64
11:45:33.311 | returned session: Status=TimedOut Sent=13 Executed=12
11:45:37.287 | step itself blocks 2 s, Timeout 1 s: session threw after 1003 ms System.TimeoutException (inner TimeoutException): This TrackedSession timed out before all activity completed.
11:45:38.283 | blocking step finished
```

The activity of a session that timed out or ended early keeps running, and the next session records it and waits for it. A default `Ping` session that takes 604 ms alone took 2620 ms and recorded 137 records when started after a timed-out `KeepsSending` session, and returned right after that chain ended. Output `out-isolate.log`:

```
11:46:58.966 | baseline (Ping) with nothing else running: session returned after 604 ms, Status=Completed, records=10
11:47:03.193 | handler KeepsSending 2040 ends its chain
11:47:03.193 | next session without isolation: session returned after 2620 ms, Status=Completed, records=137
```

### (d)(4) A CancellationToken, or ending a session from outside

Observed: there is none. No public member of `TrackedSessionConfiguration` or `ITrackedSession` takes a `CancellationToken` that ends the session (`api` scenario in `out-api-live-early-outside.log`). `BeforeExecution`, `AddStage` and `AfterExecution` receive the session's own token, which Wolverine cancels at its timeout. `TrackingStatus` is `Active, Completed, TimedOut`, and its setter is private.

A condition flipped from outside does not end a quiet session: Wolverine calls `IsCompleted()` only when a new record arrives. A flag set at 500 ms ended the session only at 3003 ms, when `Slow` finished:

```
11:44:07.651 | outside flag set to true (no new record follows until the Slow handler ends)
11:44:10.152 | [outside-flag] Record ExecutionFinished Slow ...
11:44:10.152 | [outside-flag] IsCompleted() -> True
11:44:10.153 | condition flipped from outside at 500 ms: session returned after 3003 ms, Status=Completed, records=5
```

Abandoning a session from outside is unsafe. A session publishes itself in one slot, `runtime.ActiveSession`, and sets it to null in `cleanUp()` when it ends. Session A (`KeepsSending`, Timeout 3 s) was abandoned with `WaitAsync(500 ms)`, then session B (`Slow`) started. When A timed out at 3 s it cleared the slot, B never got the `ExecutionFinished` of `Slow`, and B timed out at its own 10 s. Output `out-abandon.log`:

```
11:49:30.063 | session A (KeepsSending, its own Timeout 3 s) abandoned by the caller at 500 ms with WaitAsync(500 ms)
11:49:30.063 | session B (Slow, 3 s handler) started while A still runs: session starts
11:49:30.065 | handler Slow 41 started
11:49:32.564 | session A really ended at 3000 ms: Status=TimedOut
11:49:33.070 | handler Slow 41 finished
11:49:42.050 | session B (Slow, 3 s handler) started while A still runs: session threw after 10012 ms System.TimeoutException ...
      | 08df4e06-7215-1bcd-...   | Slow   |   1| Sent             |
      | 08df4e06-7215-1bcd-...   | Slow   |   1| Received         |
      | 08df4e06-7215-1bcd-...   | Slow   |   1| ExecutionStarted |     (no ExecutionFinished: A cleared the slot)
```

The next session can be kept free of earlier activity by ignoring envelopes that another step caused. `WithCorrelationId(id)` only sets the correlation id of the `IMessageContext` the session passes to the step, and Ogooreck's step does not use that context: a step that published through a scoped `IMessageContext` from the app's services got another correlation id, and the filtered session ignored everything and returned after 3 ms with 0 records (`out-isolate-own-bus.log`). A bus takes `Activity.Current?.RootId` as its default correlation id (`MessageBus` constructor), so running the step inside its own `Activity` and filtering with `IgnoreEnvelopes(e => e.CorrelationId != step.RootId)` worked: the session saw only `Ping` and `Pong`, and returned after 603 ms while a leftover `KeepsSending` chain still ran.

```
11:48:12.341 | own bus CorrelationId=921d7c97775ec8d9f7891a93ff856434 (step RootId 921d7c97775ec8d9f7891a93ff856434)
11:48:12.943 | step in its own Activity, own scoped bus; IgnoreEnvelopes(CorrelationId != step RootId): session returned after 603 ms, Status=Completed, records=10
11:48:12.944 | records seen: 10 types: Ping, Pong
11:48:15.593 | handler KeepsSending 3040 ends its chain
```

Not tested: whether messages sent from an HTTP request through `WebApplicationFactory`'s TestServer, or from a background service, carry the step's trace root id as their correlation id.

### (d)(5) A handler that always throws

Default error policy, local queue: one attempt, then `MovedToErrorQueue`; no retries and no `MessageFailed` record. With the default assertions the session throws `System.AggregateException` "One or more errors occurred. (AlwaysFails 1 failed on attempt 1)", with the handler's `InvalidOperationException` inside. With `DoNotAssertOnExceptionsDetected()` the session completes after 6 ms and `session.MovedToErrorQueue` has the message. Output `out-deadletter.log`:

```
11:45:59.252 | default asserts, AlwaysFails: session threw after 1288 ms System.AggregateException (inner InvalidOperationException): One or more errors occurred. (AlwaysFails 1 failed on attempt 1)
11:45:59.259 | DoNotAssertOnExceptionsDetected + condition, AlwaysFails: session returned after 6 ms, Status=Completed, records=5
11:45:59.259 |   session record: MovedToErrorQueue AlwaysFails attempt=1 exception=AlwaysFails 2 failed on attempt 1
11:45:59.260 | session.MovedToErrorQueue=1
```

`RequeueIndefinitely()`: the message is delivered again at once, in a tight loop (more than 4,700 attempts in about 4 s). The default session never completes and throws the timeout `TimeoutException` after 2056 ms. A condition that counts `ExecutionStarted` records of the envelope ended the session after the fourth delivery, in 7 ms. The session's `AllExceptions()` was empty and no record carried the handler's exception, so the exception of a requeued delivery is only in Wolverine's error log. The loop keeps running after the session and its records leak into the next session (the condition saw envelope `f90a...` of the earlier session at attempt 3535). Output `out-requeue.log`:

```
11:47:06.529 | default asserts, RequeuedForever, Timeout 2 s: session threw after 2056 ms System.TimeoutException (inner ): This TrackedSession timed out before all activity completed.
11:47:06.537 | condition: 4th ExecutionStarted of RequeuedForever 2: session returned after 7 ms, Status=Completed, records=22
11:47:06.539 | session returned: Status=Completed; AllExceptions=0: ; Requeued records=6; ...
```

### What this means for the design (d)

19.1 and 19.2 can be built as written: a dead-lettered message shows up live as a `MovedToErrorQueue` record with the message and the exception, and also in `session.MovedToErrorQueue`. The plugin must call `DoNotAssertOnExceptionsDetected()`; without it, the session throws `AggregateException` on any handler exception, so today a dead-lettered message fails the step instead of counting as a skip.

20.1 can't be built as written. `Timeout(deadline)` ends the session at the deadline (not at twice the deadline), and `DoNotAssertOnTimeout()` returns the records with `Status=TimedOut`. But there is no token, a condition flipped from outside works only while records keep arriving, and abandoning the session breaks the next one when the abandoned session later clears `runtime.ActiveSession`. So the session's own timeout must be Ogooreck's deadline, and the plugin must keep starting one session at a time, as the semaphore in `WolverinePlugin.Tracked` does now. The second half, "the next Wolverine step doesn't wait for it", fails by default: the leftover activity runs on, and the next session records it and waits for it. It can hold only if each session ignores envelopes another step caused, for example by the step's trace root id as shown above. That works when every message the step causes carries that id. This POC showed it for a bus created under the step's `Activity` only, not for HTTP requests or background services.

26.1 and 26.2 can be built only in part. A condition sees each `Requeued` and `ExecutionStarted` live, with a stable envelope id and a growing `AttemptNumber`, and can end the session at attempt `attempts + 1`. But the condition then replaces Wolverine's own completion rule for every other message in the step, and re-creating that rule from the records raced in 2 of 14 runs. And the "<exception>" in 26.1's message is not available from the tracked session for a requeued delivery: no record carries it and `AllExceptions()` is empty. It would need another source, such as Wolverine's error log or its handler span, which this POC didn't test. The requeue loop also keeps running after the step and leaks into later sessions.

## Follow-up

Three open questions from the catch-up redesign, answered with the same versions (Marten 9.58.0, JasperFx.Events 2.100.0, WolverineFx 6.63.0, .NET 11, PostgreSQL 18.7 in Testcontainers). Code and logs are in the same POC folder: `marten/SkipOrder.cs` (scenario `skip-order`, `VARIANT=<name>` picks one variant), `wolverine/Observe.cs` (scenarios `observe-failures` and `observe-race`), and a new pair `web/` (ASP.NET Core app with Wolverine and WolverineFx.Http 6.63.0) plus `webdriver/` (console driver that uses `WebApplicationFactory`), with `WebPoc.slnx` and the `WebPoc` symlink next to them so the factory finds its content root. Source line numbers refer to the clones in `scratchpad/src/` at the tags above.

### (e) Marten skip order

Setup: three async projections that throw on `Boom`: `OrderStatusProjection` (single stream), `BoomTotalsProjection` (multi stream) and `BoomEventsProjection` (`EventProjection`), default error options (`SkipApplyErrors = true`), `DaemonMode.Solo`. Three observers record into one sequence with a global `Interlocked` counter, so the order does not depend on clocks: a store-level `DocumentSessionListenerBase` (in `StoreOptions.Listeners`, where Ogooreck's `AppendedEventsListener` already sits) that records each `DeadLetterEvent` in `AfterCommitAsync`, a `ShardStateTracker` observer that records every `Updated` state, and a `MeterListener` on the `Marten` meter. Each step appends, then the driver waits (tracker-driven, no polling) until every shard reaches the highest appended sequence. For each (shard, skipped event N) pair the check is: the listener saw the dead letter before the shard's first `Updated` with `Sequence >= N`. Variants: `baseline` (1 projection, `ItemAdded, Boom, ItemAdded`, 50 steps), `many` (3 projections, 4 streams x 25 events with every third a `Boom`, one session, 30 steps), `parallel` (3 projections, 8 parallel sessions x 10 events, `Maximum Pool Size=4`, 30 steps), `pool2` (the same with `Maximum Pool Size=2`, 15 steps), `slow-listener` (the listener awaits 300 ms before it records each dead letter, 5 steps; a sleep in the driver's listener, on purpose, to widen any race), `lost` (the listener throws from `BeforeSaveChangesAsync` when the session holds a `DeadLetterEvent`, 3 steps).

Observed: the order held every time. 6,180 (shard, skipped event) pairs over 130 steps, 0 dead letters after the shard's progress, 0 missing. The time from the dead letter to the shard's `Updated` was 1.7 ms at least, with medians from 2 ms (baseline) to 43 ms (pool2). Output `out-skip-order-baseline.log`, `out-skip-order-many.log`, `out-skip-order-parallel.log`, `out-skip-order-pool2.log`.

```
=== many: 3 projections, 4 streams x 25 events, every 3rd a Boom, one session: 30 steps
Boom events appended: 960; (shard, Boom) pairs checked: 2880
dead letter seen by AfterCommitAsync BEFORE the shard's first Updated past its sequence: 2880
dead letter seen AFTER that Updated: 0
dead letter never seen: 0
dead letters seen in total: 2880; '.skipped' counter total: 2880
ms from dead letter to the shard's Updated past it: min=1.7 median=29.4 max=96.7
```

The slow listener shows the order is causal, not lucky: the shard waited for the listener. Each step with two skipped events took about 620 ms instead of about 10 ms, and the shard's `Updated` came right after the second delayed dead letter (`out-skip-order-slow-listener.log`):

```
#2 12:03:45.095 metric marten.orderstatus.all.skipped seq/value=1
#3 12:03:45.431 dead OrderStatus:All seq/value=3 InvalidOperationException
#4 12:03:45.434 metric marten.orderstatus.all.skipped seq/value=1
#5 12:03:45.740 dead OrderStatus:All seq/value=6 InvalidOperationException
#6 12:03:45.760 progress OrderStatus:All seq/value=7
step duration ms: min=619 median=625 max=1463; steps that timed out: 0
```

The source explains it. The skip path awaits the whole dead-letter write before it rebuilds the batch: `GroupedProjectionExecution.buildBatchWithSkipping` (JasperFx `Daemon/GroupedProjectionExecution.cs` 393-425, and `Projections/ProjectionExecution.cs` 302-323 for `EventProjection`) awaits `range.Agent.RecordDeadLetterEventAsync`, which goes to `JasperFxAsyncDaemon.RecordDeadLetterEventAsync` (1645-1648) and `_deadLetterBlock.PostAsync`. `RetryBlock.PostAsync` (`JasperFx/Blocks/RetryBlock.cs` 106-125) runs the handler inline on the first attempt and only posts to the background block when that attempt throws. The handler is `MartenDatabase.StoreDeadLetterEventAsync` (`Storage/MartenDatabase.EventStorage.cs` 1025-1059), which opens a `LightweightSession` and awaits `SaveChangesAsync`, and `SaveChangesAsync` awaits every store-level listener's `AfterCommitAsync` after the commit (`Internal/Sessions/DocumentSessionBase.SaveChanges.cs` 87-90). Only after `buildBatchWithSkipping` returns does `executeRangeAsync` execute the batch and call `MarkSuccessAsync` (`GroupedProjectionExecution.cs` 347, 360), which publishes the `Updated` state (`SubscriptionAgent.cs` 571-582). So the code guarantees: when the tracker publishes progress past N for a shard, the store-level listener has already returned from `AfterCommitAsync` for that shard's dead letter of N. The serialization-error skip in `EventLoader` (`Events/Daemon/Internals/EventLoader.cs` 291-299) awaits the same call before the page is returned.

The one gap is a dead-letter write that fails. Marten catches every exception in `StoreDeadLetterEventAsync` except a wrong `storage` argument, logs it and returns, so the shard moves on with no `DeadLetterEvent`; the background retry in `RetryBlock` is never reached for Marten. Even then the skip is known before the progress, through two public signals on the same await chain: the error log (category `Marten.Storage.MartenDatabase`, structured fields `ProjectionName`, `ShardName`, `EventSequence`, `TenantId`, `Database`) and the `.skipped` counter (`out-skip-order-lost.log`):

```
#2 12:03:58.745 metric marten.orderstatus.all.skipped seq/value=1
#3 12:03:58.756 log OrderStatus:All seq/value=2 Error category=Marten.Storage.MartenDatabase eventId=0 fields=[ProjectionName=OrderStatus, ShardName=All, EventSequence=2, TenantId=*DEFAULT*, Database=Main] exception=InvalidOperationException: PoC: dead letter write refused
#4 12:03:58.784 progress OrderStatus:All seq/value=3
dead letter never seen: 3
dead letters seen in total: 0; '.skipped' counter total: 3
```

Other public signals at skip time: `SubscriptionMetrics.IncrementSkips` adds 1 to a counter on the store's meter (`Marten`) named `marten.<projection name, lower case>.<shard key, lower case>.skipped`, tagged only with `database.uri`, so it says how many events a shard skipped but not which ones. It is called from `EventRange.SkipEventSequence` (`Projections/EventRange.cs` 160-169), before the dead letter is written; the counter total matched the dead letters in every variant. The `marten.<projection>.<shard>.page.execution` span carries `page.size`, `event.floor` and `event.ceiling` but no event, status or exception for a skip (0 of 283 spans had any). The failure itself is logged as an error by category `Marten.Events.Daemon.Coordination.ProjectionCoordinator` ("Subscription OrderStatus:All failed while creating a SQL batch ...") with the `ApplyEventException` and its inner exception, so that log, not the dead letter, holds the projection's own message. `ShardState` has no field for skipped events (`SkippedEventsCount` is for high-water gaps). There is no daemon method to drain the dead-letter block other than `StopAllAsync`, and none is needed.

Not tested: `SkipUnknownEvents` (the source only logs `EventUnknown` and counts the event for the page ceiling, with no dead letter and no `.skipped` count), `SkipSerializationErrors` at run time, rebuilds, composite projections, multi-tenant and multi-database stores, `HotCold` and Wolverine-managed daemons, and a listener whose `AfterCommitAsync` throws (from the source, Marten would then log "The record of this skipped event has been lost" although the row was committed). At host stop in `many` and `parallel`, JasperFx printed `ObjectDisposedException: The CancellationTokenSource has been disposed` from `Block<IStorageOperation>`; it happened after all steps and doesn't affect the results.

#### What this means for the design (e)

24.1 and 24.2 can be built without a race and without waiting on anything extra: the plugin's store-level listener (the one Ogooreck already registers) records `DeadLetterEvent`s as they commit, and when the tracker says a shard reached the target, every dead letter of that shard up to the target is already recorded. The catch-up reports those as skipped at that moment. Two details for the spec: the listener must be fast and must never throw, because the daemon waits for it inside the skip path; and for "<error message>", the dead letter has only the exception type and the wrapper message, while the projection's own message is in the `ProjectionCoordinator` error log. For the rare lost dead letter, the `.skipped` counter (per shard, from a `MeterListener` Ogooreck already runs) shows that a shard skipped more events than the listener saw, so the catch-up can still report "skipped N events, the dead letter record was lost" instead of "caught up".

### (f) Wolverine observation without a session

Setup: the same Wolverine host as (d), with local queues, no `TrackActivity` and no `TrackedSession` anywhere in the `observe-*` scenarios. Handlers: `Ping`/`Pong` (300 ms each), `AlwaysFails` (default policy), `Flaky` with `opts.OnException<FlakyException>().RetryTimes(3)`, `RequeuedUntil` (requeued by `RequeueIndefinitely`, succeeds on attempt 4), `RequeuedForever` (requeued for ever), and for the race check `Chain` (a handler that returns the next link, depth 5, no delay) and `Fan` (one handler returning 8 `Leaf` messages through `OutgoingMessages`, each leaf waits 0 to 3 ms). Each step runs inside its own `Activity` (as Ogooreck's `StepActivity` does) and publishes through a scoped `IMessageBus`. A `StepWatcher` keyed by the step's trace id gets every stopped span of the `Wolverine` `ActivitySource` from one `ActivityListener`, and keeps per envelope (by `messaging.message_id`): attempts, last outcome, last exception, terminal or not. Terminal outcomes: a handler span with status Ok, or with the event `wolverine.error.queued`, `wolverine.envelope.discarded` or `wolverine.no.handler`. Non-terminal: `wolverine.envelope.requeued`, `wolverine.envelope.retried`, `wolverine.envelope.rescheduled`. The step is caught up when the step has returned and every envelope seen in its trace is terminal; the check runs under one lock on every span and once after the step, and completes a `TaskCompletionSource` that the driver awaits with a `CancellationToken` for the deadline. Also recorded for comparison: a `MeterListener` on the `Wolverine:<ServiceName>` meter, an `IWireTap` registered with `opts.Policies.AllLocalQueues(q => q.UseWireTap())`, and an `ILoggerProvider` for the `Wolverine` categories.

Observed, per candidate (`out-observe-failures.log`):

- `ActivitySource` "Wolverine" spans: public (OpenTelemetry), fire live in `ActivityStopped`, one handler span per delivery attempt, named after the message type, with tags `messaging.message_id` (envelope id), `messaging.conversation_id` (the envelope's `CorrelationId`), `messaging.message_type`, `messaging.destination`, and the trace id and parent of the message's trace. A failed attempt has status `Error/<exception type>` and an `exception` event with `exception.type` and `exception.message`, also for a requeued or retried delivery, followed by the continuation event. Each retry links to the previous attempt (`links=1`). There is no attempt number tag; counting handler spans per message id gives it. Local queues emit no `send` span; instead a `receive` span (kind Consumer) wraps the post into the local queue, on the publisher's thread, as a child of the publisher's span (`BufferedReceiver.Enqueue`/`EnqueueAsync`, `Runtime/WorkerQueues/BufferedReceiver.cs` 396-418), once per delivery including each requeue.
- `IWolverineObserver`: public, but only node, agent, leadership, back pressure and circuit breaker events; nothing per envelope.
- `IMessageTracker` / `runtime.MessageTracking`: covers every envelope event, but it is the runtime itself (`WolverineRuntime.MessageTracking => this`, `Runtime/WolverineRuntime.cs` 347). It can't be replaced or decorated without replacing an internal service, and the only fan-out it does is to `ActiveSession`, logs, metrics and the wire tap.
- Metrics: public, live (the callback runs on the handler's thread, so `Activity.Current` is the handler span), instruments `wolverine-messages-sent`, `wolverine-execution-time`, `wolverine-execution-failure` (tag `exception.type`), `wolverine-messages-succeeded`, `wolverine-dead-letter-queue`, `wolverine-effective-time`. Tags are `message.type`, `message.destination`, `tenant.id`, `source`; no envelope id, no correlation id, no exception message, and no requeue counter.
- Wire tap: public, but needs `UseWireTap()` on endpoints and one `IWireTap` service (the app may have its own). It fires on send (attempts=0), on success, and on the final failure with the exception; nothing for a requeue or a retry.
- Logs: live. A dead letter logs event id 108 with the exception attached. A requeue logs "Requeue for message {Id}" and event id 109, both without the exception. From the source, the executor also logs "Failed to process message" with the exception on every failed attempt, at the handler's failure level (`Runtime/Handlers/Executor.cs` 93, 271); the PoC printed only the first 8 log lines per step, so that line is not in the log. Usable only through an `ILoggerProvider` in the app and Wolverine's message templates.
- Middleware or failure policies: they would change the app's own error handling or generated code, so they were not tried.

```
[Flaky (RetryTimes(3))] caught up after 17 ms; trace=1190a846b5d2fe897cb5e20b4cb227a1; spans seen=4
   envelope Flaky id=08df4e09-3be1-... attempts=4 outcome=dead-lettered lastException=FlakyException: Flaky 502 failed on attempt 4
[RequeuedUntil attempt 4 (RequeueIndefinitely)] caught up after 17 ms; trace=9c7afc773876b4321787221f2e772cc0; spans seen=8
   envelope RequeuedUntil id=08df4e09-3be4-... attempts=4 outcome=succeeded lastException=ForeverException: RequeuedUntil 503 failed on attempt 3
   span stop RequeuedUntil kind=Internal ... status=Error/ForeverException events=[exception,wolverine.envelope.requeued] links=1 exception=ForeverException: RequeuedUntil 503 failed on attempt 2
[RequeuedForever, deadline 1 s] DEADLINE after 1013 ms; trace=184e58e6ecddd47251a222b08e82a89b; spans seen=7425
   envelope RequeuedForever id=08df4e09-3be6-... attempts=3712 outcome=open: requeued lastException=ForeverException: RequeuedForever 504 failed on attempt 3712
[Ping -> Pong while RequeuedForever 504 still loops] caught up after 599 ms
   the looping message's spans went to its own watcher: 12343 (none leaked into the Ping step: its envelopes are Ping, Pong)
```

`RetryTimes` retries run nested: attempt 2 starts inside attempt 1's span, so the spans stop in the order 4, 3, 2, 1. The last attempt is the one with the latest start time, not the last one stopped. The default policy on a local queue dead-letters `AlwaysFails` after one attempt with `events=[exception,wolverine.error.queued]`.

Race check: 3 runs of 400 steps (1,200 steps, alternating `Chain` depth 5 and `Fan` width 8). The check counts handler bodies that finished for the step at the moment the watcher said caught up. 0 caught up early, 0 hit the deadline, median 1 to 2 ms per step (`out-observe-race-1.log` to `out-observe-race-3.log`). As a control, the same harness with a rule that ignores the `receive` spans and only counts handler spans (what a tracked-session condition sees from execution records) caught up early in 334 of 400 steps (`out-observe-race-control-handler-only.log`), so the check does detect the race when it exists:

```
race check: 400 steps (Chain depth 5 and Fan width 8, alternating); caught up before all handlers finished: 0; deadline reached: 0; ms min=0 median=1 max=1424
RULE=handler-only: race check: 400 steps ...; caught up before all handlers finished: 334; deadline reached: 0
EARLY: Fan width 8 caught up with 1/9 handlers finished
```

Why the span source doesn't race the way (d)(2) did: the watcher owns its state and reads and writes it under one lock in the same callback, so there is no gap between "history updated" and "condition told". And a message's `receive` span stops on the publisher's thread inside the publisher's span: for a cascading message the handler flushes its outgoing messages in `MessageSucceededContinuation` before `HandlerPipeline.InvokeAsync` stops the handler span in its `finally` (`Runtime/HandlerPipeline.cs` 102-140). So when a parent's handler span stops, every child it published is already known. A child that runs fast can stop its handler span before its own `receive` span stops; the watcher handles that because only handler spans set the terminal state.

Not tested: durable local queues and the transactional outbox (`DurableReceiver` starts its `receive` span in another place), external transports (they emit a `send` Producer span; a message to a broker no local listener reads would never get a handler span, so the plugin must not wait for it), scheduled and delayed messages, `ScheduleRetry` (`wolverine.envelope.rescheduled`), sagas, `InvokeAsync` (inline execution has no `receive` span), endpoints with `TelemetryEnabled(false)`, `Tracking.RecordExceptionsOnSpans = false` (the status description then still has the exception type), and a message published from code outside any span of the step.

#### What this means for the design (f)

The "Wolverine" spans, which Ogooreck already listens to, are a public and supported source that can replace the tracked session. They are live, they cover handled, failed, retried, requeued, dead-lettered, discarded and no-handler, they carry the exception of every attempt (which the tracked session doesn't for a requeue, see (d)(5)), and they carry the envelope id and correlation id; the attempt number is the count of handler spans per envelope id. "All work the step caused is done" can be derived from them with the rule above, without the race from (d)(2), for local queues. Because the watcher is keyed by the step's trace id, it doesn't touch `runtime.ActiveSession`, several steps can be watched at once, a `CancellationToken` simply stops the wait (20.1), and a requeue loop that outlives its step keeps feeding only its own trace (20.1's second half). 26.1 can report the attempt count and the last exception at the deadline. Two conditions: the app's `Wolverine` source must be listened to with all data (Ogooreck's default `InProcess` telemetry does that), and every message must carry the step's trace, which (g) checks.

### (g) Trace ids across entry points

Setup: `web/Program.cs` is an ASP.NET Core app with Wolverine and WolverineFx.Http on local queues: a minimal API endpoint that publishes `Noted` through `IMessageContext`, a Wolverine HTTP endpoint that does the same, a Wolverine HTTP endpoint that returns `Noted` in `OutgoingMessages`, a minimal API endpoint that writes a `Channel<BackgroundWork>`, and a `BackgroundService` that reads the channel and publishes `Noted` from a new scope. The `Noted` handler records `envelope.CorrelationId`, `envelope.ParentId` and `Activity.Current`. `webdriver/Program.cs` uses `WebApplicationFactory`, sends requests through `factory.Server.CreateHandler()` wrapped in a copy of Ogooreck's `StepHandler` (it sets only the `traceparent` header, with a new trace id per step, and starts no client-side `Activity`, as `src/dotnet/Ogooreck/API/Running/StepHandler.cs` does), and runs action-style steps inside `new Activity(...).SetParentId(traceparent).Start()` as `StepActivity` does. Three modes: an `ActivityListener` for every source (what Ogooreck's default `InProcess` telemetry attaches), no listener at all, and the listener with the host started while an `Activity` was current. Ogooreck itself starts the host outside any step `Activity`: `Diagnostics.Start` restores the previous `Activity.Current` after creating its span.

Observed (`out-trace-listener.log`, `out-trace-no-listener.log`, `out-trace-listener-start-under-activity.log`):

| Case | envelope.CorrelationId = step trace id | Wolverine handler span in the step trace |
|---|---|---|
| 1. HTTP step, `traceparent` header, minimal API, `IMessageContext.PublishAsync` | yes, in all modes | yes (with a listener) |
| 2. HTTP step, Wolverine HTTP endpoint, `IMessageContext.PublishAsync` | yes, in all modes | yes |
| 3. HTTP step, Wolverine HTTP endpoint, cascading `OutgoingMessages` | yes, in all modes | yes |
| 4. HTTP step, endpoint writes a `Channel`, `BackgroundService` publishes | no | no |
| 5. Action step under the step `Activity` writes the `Channel`, `BackgroundService` publishes | no | no |
| 6. Action step under the step `Activity`, scoped `IMessageBus` (control) | yes, in all modes | yes |
| 7. HTTP request under a client-side `Activity`, no `traceparent` header | no | no |

```
--- case 1: HTTP step (traceparent header, as Ogooreck's StepHandler) -> minimal API -> IMessageBus.PublishAsync
step trace id: 32057e69154372e82093408d62f60d59
  #1 minimal API endpoint: Activity.Current=Microsoft.AspNetCore.Hosting.HttpRequestIn trace=32057e69154372e82093408d62f60d59 parentSpan=f65ec759cd6c374d rootId=32057e69154372e82093408d62f60d59 bus.CorrelationId=32057e69154372e82093408d62f60d59
  #1 Noted handler: envelope.CorrelationId=32057e69154372e82093408d62f60d59 envelope.ParentId=00-32057e69154372e82093408d62f60d59-bba6c6be2f525154-01 Activity.Current=Noted trace=32057e69154372e82093408d62f60d59
--- case 4: HTTP step -> minimal API writes a Channel -> BackgroundService publishes
step trace id: b49d02f5649290a6561f925c3370da5e
  #4 minimal API endpoint writing to the channel: Activity.Current=Microsoft.AspNetCore.Hosting.HttpRequestIn trace=b49d02f5649290a6561f925c3370da5e ...
  #4 BackgroundService publishing: Activity.Current=null bus.CorrelationId=06a37762-7251-4500-a2d3-0d3be2484509
  #4 Noted handler: envelope.CorrelationId=06a37762-7251-4500-a2d3-0d3be2484509 envelope.ParentId= Activity.Current=Noted trace=814bf7e79b584b1f4d4d7c8ad73f57f7 parentSpan=0000000000000000
--- case 7: HTTP request with a client-side Activity and no traceparent header -> minimal API
step trace id: 7c0018c9c393b88ea61ec01219ce5248
  #7 minimal API endpoint: Activity.Current=Microsoft.AspNetCore.Hosting.HttpRequestIn trace=e60cf20de45dbc3d0a082439c03749a1 parentSpan=0000000000000000 ...
```

With the host started under an `Activity`, the `BackgroundService` kept that `Activity` as `Activity.Current` for the host's lifetime, because `ExecuteAsync` starts inside `StartAsync` and the execution context flows into it. Every message it published then carried the start-up trace, for every later step:

```
host started under trace da28ba45b632315d27358cefd66d56df
  #4 BackgroundService publishing: Activity.Current=first step (host start) trace=da28ba45b632315d27358cefd66d56df parentSpan=0000000000000000 rootId=da28ba45b632315d27358cefd66d56df bus.CorrelationId=da28ba45b632315d27358cefd66d56df
  #5 BackgroundService publishing: Activity.Current=first step (host start) trace=da28ba45b632315d27358cefd66d56df ...
```

Where the id is lost and why: in cases 4 and 5 the work crosses a `Channel`, which carries no execution context, and the reader loop runs under whatever `Activity` was current when the host started (none in Ogooreck). `MessageBus` then takes `Activity.Current?.RootId ?? Guid.NewGuid()` (`Runtime/MessageBus.cs` 28), so the correlation id is a fresh GUID and the handler span starts a new trace. No Wolverine or ASP.NET Core option fixes this, because nothing ambient survives the channel; only app code that carries the step's context with the work item (for example its `traceparent`, then an `Activity` started with that parent around the publish) would. In case 7, TestServer's handler doesn't flow the client's `Activity` into the request (the request starts a new root trace); Ogooreck always sends the header, so this only matters for a test that uses its own `HttpClient` on `factory.Server`. Without any `ActivityListener`, the request `Activity` still existed with the step's trace (why ASP.NET Core created it here wasn't checked), so the correlation id matched in cases 1 to 3 and 6, but the Wolverine handler had no `Activity` (`Activity.Current=null`) and no spans were recorded.

Not tested: real Kestrel with `SocketsHttpHandler`, messages published from `IHostedService.StartAsync`, timers, `Task.Run` without an awaited context, Wolverine's own scheduled or delayed messages, durable outbox relays, and external broker round trips.

#### What this means for the design (g)

Telling one step's messages from another by the step's trace id works for every entry point that runs inside the step's request or the step's `Activity`: HTTP through Ogooreck's client (minimal API and Wolverine HTTP, with `IMessageContext` or cascading messages), and publish or action steps. It fails for work handed to a background service through a queue or channel: those messages get a new trace and a new correlation id, so a trace-keyed catch-up won't wait for them and won't see their failures, and a host started under an `Activity` would wrongly put all of them in one old trace. The spec should say this plainly: the Wolverine catch-up covers what the step causes inside its own trace; work that a background service picks up later belongs to no step unless the app carries the trace context across. The span-based watcher from (f) also needs the `Wolverine` source to be listened to with all data, which Ogooreck's default telemetry does; with telemetry off, only the correlation id is left, which keeps the attribution but gives no live outcomes.

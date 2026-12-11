# Reference

[Ogooreck](../README.md) · [Business logic](business-logic.md) · [API](api-testing.md) · [Messaging](messaging.md) · [Telemetry](telemetry.md) · [Given / When / Then](given-when-then.md) · [Agents](coding-agents.md) · **Reference**

## Packages

| Package | For |
|---|---|
| [Ogooreck](https://www.nuget.org/packages/Ogooreck/) | Business logic and API specifications, spans and metrics, the export of test runs |
| [Ogooreck.Wolverine](https://www.nuget.org/packages/Ogooreck.Wolverine/) | Apps that publish and handle messages with Wolverine |
| [Ogooreck.Marten](https://www.nuget.org/packages/Ogooreck.Marten/) | Apps that store events with Marten |
| [Ogooreck.Kafka](https://www.nuget.org/packages/Ogooreck.Kafka/) | Apps that produce and consume Kafka messages |
| [Ogooreck.RabbitMQ](https://www.nuget.org/packages/Ogooreck.RabbitMQ/) | Apps that publish and consume RabbitMQ messages |
| [Ogooreck.Mcp](https://www.nuget.org/packages/Ogooreck.Mcp/) | The MCP server, a dotnet tool |

The packages target .NET 10 and .NET 11.

## Setting up the specification

Call these before the first step. Each replaces a default.

| Setup | Does |
|---|---|
| `ApiSpecification<Program>`, `ApiSpecification.For<Program>()` | Starts the app in process with `WebApplicationFactory<Program>` on the first step |
| `For<Program>(factory => factory.WithWebHostBuilder(...))` | Changes the host: settings, services |
| `ApiSpecification.For(async () => address)` | Uses an app that runs out of process (redirects aren't followed, matching in-process tests) |
| `ApiSpecification.For(host)` | Uses a host you built with `UseTestServer()` |
| `.Use(plugin)` | Adds a plugin; repeatable |
| `.Deadline(TimeSpan)` | How long a catch-up or an expectation may wait before it fails; 30 seconds by default |
| `.Clock(TimeProvider)` | The clock that measures the deadline |
| `.Json(JsonSerializerOptions)` | The JSON options of `Body` and of publishing; the app's by default |
| `.Telemetry(source)` | Where spans and metrics come from; `TelemetrySources.Off` turns them off |
| `.CatchUp(ct => ...)` | Adds a catch-up of your own, run after each step |
| `.Publishing(...)`, `.PublishingWith<TService>(...)` | Sets the function of `Publish(...)` steps |
| `.AppendingToStream(...)`, `.AppendingToStreamWith<TService>(...)` | Sets the function of `AppendToStream(...)` steps |
| `api.With(spec => ...)` | Another setup on the same running app |
| `api.WithNewApp(spec => ...)` | Another setup on a new copy of the app |

## Steps

| Step | Does |
|---|---|
| `Get(path, options)`, `Head(path, options)`, `Delete(path, options)` | Sends a request without a body; `path` is a string or `ctx => ...`; `options` is optional |
| `Post(path, body, options)`, `Put(...)`, `Patch(...)`, `Query(...)` | Sends a request with an optional JSON body, serialized with the app's JSON settings; `path` is a string or `ctx => ...`, and so is `body` when `path` is `ctx => ...`; `options` is optional, also without a body: `Post(path, options)` |
| `new RequestOptions { Query, Headers, Configure, SendCookies }` | `Query` is an object or dictionary of query parameters, `Headers` is `[(name, value)]`, `Configure = (request, ctx) => ...` changes the request before it's sent, and `SendCookies = true` sends the cookies that earlier responses set, as a browser does |
| `Request(client => ...)`, `Request((client, ctx) => ...)` | Sends any other request, for example one whose response the step reads; `ctx` is the step context: `Responses`, `ResponsesOf(method, path)`, `LastResponse`, `Steps`, `Cookies` and `CreatedId()` |
| `Publish(messages...)` | Publishes messages as another system would |
| `AppendToStream(streamId, events...)` | Appends events to a stream |
| `Action(ctx => ...)` | Runs any code, such as moving a fake clock |
| `Attempt(step)` | Runs a Given step that may fail |
| `WithoutCatchUp(step)` | Runs a step without waiting for catch-ups afterwards |
| `On(otherApp, step)` | Runs a Given or When step on another app of the same test; the run waits for every app's catch-ups and counts the messages, traces and metrics of every app |
| `Eventually(request)` | Sends the request again until response expectations pass (in When) or the request succeeds (in Given) |
| `Scenario(steps...)` | Combines steps into a reusable array |

## Expectations

| Outcome | Expectation |
|---|---|
| Status and body | `ExpectResponse(status, Body(new { ... }))` |
| Body with values known only after Given or When | `Body(ctx => new { ... })` or `Body(ctx => new TypedRecord(ctx.CreatedId<Guid>(), ...))` |
| Custom assertions on a JSON body | `Body<T>(body => ...)`, using the specification's JSON settings |
| Headers | `Location(...)`, `ETag(WeakETag(version))`, `Headers(...)` inside `ExpectResponse` |
| Cookies | `SetsCookie(name, parts...)` inside `ExpectResponse`, comparing the parts ignoring case |
| Redirect or page | `RedirectsTo(...)`, `HtmlContaining(...)` inside `ExpectResponse`; `HtmlContaining(ctx => [...])` for values known only after Given or When |
| Anything else about the response | `Satisfying(response => ...)` inside `ExpectResponse` |
| Any response check with values known only after Given or When | `ExpectResponse(status, ctx => [...])`, which builds the checks once the status matches |
| Rejected request | `ExpectError(status)`, `ExpectError(status, new ProblemDetails { ... })` or `new ValidationProblemDetails(...)` |
| Published messages | `ExpectPublished(...)`, `ExpectPublishedInAnyOrder(...)`, `ExpectNothingPublished()`, `ExpectPublishedIn(recorder, ...)`, `ExpectPublishedInAnyOrderIn(recorder, ...)` |
| Appended events | `ExpectAppended(...)`, `ExpectNothingAppended()`, `ExpectAppendedIn(recorder, ...)` |
| Which message caused which | `ExpectCausation(Published(message, Sent(command)))`, with `Published`, `Sent` and `Appended` |
| A message a consumer failed on | The plugin's check, listed [below](#what-each-plugin-waits-for); `ExpectConsumerFailure(message)` and `ExpectConsumerSkip(message)` for a catch-up of your own; `ExpectConsumerFailure()` for any consumer failure, also one that names no message |
| Spans | `ExpectTrace(Span(...))`, `ExpectCorrelatedTrace()` |
| Metrics | `ExpectMetric(name, tags, increase)`, `ExpectGauge(name, tags, value)` |
| Business logic | `Then(events...)`, `Then(state)`, `Then(assertions...)`, `ThenThrows<TException>(...)` |

## What each plugin waits for

| Plugin | Caught up when | A consumer failed on a message |
|---|---|---|
| `WolverinePlugin` | Wolverine's tracked session of the step has finished | `ExpectDeadLettered(message)` when Wolverine moved it to its dead letter queue, `ExpectHandlerFailure(message)` when it keeps retrying it |
| `MartenPlugin` | Each async projection and subscription has processed the events the step appended | `ExpectProjectionSkipped<TView>(event)` when Marten skipped the event, `ExpectProjectionFailure<TView>(event)` when skipping is off and the projection stopped |
| `KafkaPlugin.Decorating()` | Each consumer of the app has read up to the end offsets and polls again | `ExpectConsumerGroupFailure(group, message)` |
| `RabbitMQPlugin.Decorating()` | A probe sent through each consumed queue has come back, and no handler is running | `ExpectQueueConsumerRejected(queue, message)` when the consumer rejected it without requeue, `ExpectQueueConsumerFailure(queue, message)` when RabbitMQ kept redelivering it |
| `KafkaPlugin.Consuming(...)` | With `QuietFor(...)` or `WaitingForGroups(...)`: when the watched groups have zero lag and the topics stay quiet; without them, never | |
| `RabbitMQPlugin.Consuming(...)` | With `QuietFor(...)` or `WaitingForQueues(...)`: when the watched queues have zero ready messages and the exchanges stay quiet; without them, never | |

- Call each check on the plugin, for example `Messaging.Wolverine.ExpectDeadLettered(message)`. It passes only when that plugin's consumer failed on the message.
- A message tried more than `ConsumerFailsAfter(attempts)` times, 3 by default, fails the step at once.
- `WaitingOnlyFor(...)` limits the Marten, Kafka and RabbitMQ plugins to some projections, consumer groups or queues. On Marten, it takes a view type or the names of projections and subscriptions, and `NotWaitingFor(...)` skips the projections and subscriptions it names. On Kafka, `NotWaitingAtStartFor(...)` skips waiting at startup for consumers whose topics are created later. Pass the limited plugin to `Use(...)` in the specification for all its tests, or in `api.With(...)` for the tests of one class on a shared app.
- Run Wolverine tests that expect failed or dead-lettered messages one at a time, as Wolverine's docs keep tracked-session tests in one collection.
- With `KafkaPlugin.Consuming(...)` or `RabbitMQPlugin.Consuming(...)`, add `QuietFor(...)` (and `WaitingForGroups(...)` or `WaitingForQueues(...)` when the app consumes too) so `ExpectNothingPublished` and exact `ExpectPublished` / `ExpectPublishedInAnyOrder` know when the app is quiet. Without them, `ExpectPublished` passes as soon as the expected messages arrive and `ExpectNothingPublished` fails.

## Message headers

| Header | Holds |
|---|---|
| `messageType` | The message type name |
| `messageId` | The id of the message |
| `correlationId` | The id shared by the messages of one flow |
| `causationId` | The id of the message that caused this one |
| `traceparent` | The W3C trace context of the step |

Pass your own `MessageHeaders` to the plugin's `Headers(...)` when your app uses other names.

## MCP server tools

| Tool | Returns |
|---|---|
| `ogooreck_test_run` | The status, counts, slowest tests, duration outliers (in repeated runs), build errors, build warnings and failed tests of a run; with `coverage` or `--coverlet`, code coverage; with `repeat`, `repeatFor` or `repeatUntil`, runs until a failure; with `hangTimeout`, stops a hung run and includes the latest catch-up `WaitState` on each `NeverEnded` span |
| `ogooreck_test_spans` | The span tree of a test |
| `ogooreck_scenario_diagram` | A Mermaid sequence diagram of a test's steps and messages |
| `ogooreck_find_spans` | Spans by name, error or attribute |
| `ogooreck_concurrent_spans` | What ran during a span, in other tests too |
| `ogooreck_slowest_steps` | The slowest steps, catch-ups, app starts and expectations |
| `ogooreck_critical_path` | The chain of spans that set the time of a run or a test, and the time no span covers |
| `ogooreck_export_spans` | All spans, written to a JSON file |
| `ogooreck_import_spans` | Spans of an earlier run, such as a CI run, read back for the other tools |

# How to test with Given / When / Then

[Ogooreck](../README.md) · [Business logic](business-logic.md) · [API](api-testing.md) · [Messaging](messaging.md) · [Telemetry](telemetry.md) · **Given / When / Then** · [Agents](coding-agents.md) · [Reference](reference.md)

Ogooreck follows Behaviour-Driven Design. [Dan North introduced it](https://dannorth.net/introducing-bdd/) with a few ideas: test names should be sentences, "behaviour" is a more useful word than "test", and acceptance criteria should be executable. A test describes one behaviour of the system, in the words of the business, and checks it. BDD is [more than tests](https://event-driven.io/en/behaviour_driven_design_is_not_about_tests/): the same behaviour shows in the design and the code, and the tests are where you can run it.

Each behaviour has the same shape:

- **Given** what already happened: the facts that make up the state before the action.
- **When** one action: the behaviour you describe.
- **Then** what that action caused, as someone outside the code sees it.

The facts and the results depend on what you test:

| Test | Given | When | Then |
|---|---|---|---|
| Business logic | the events of the entity, or its state | a command | the new events or state, or the exception |
| API | requests clients sent, events in the app's streams, messages from other systems | one request, message or action | the response, the published messages, the appended events, which caused which, spans and metrics |

## Describe one behaviour per test

Dan North's [Introducing BDD](https://dannorth.net/blog/introducing-bdd/) and [What's in a Story?](https://dannorth.net/blog/whats-in-a-story/) give the practices that keep a test about behaviour:

- **Start from the next most important behaviour the system doesn't have.** Write it as a sentence, then the test, then the code. One sentence is also how much one test should cover.
- **Name the test after the behaviour, in the words of the business**, such as `PlacingAnOrder_ShipsIt` or `ConfirmingACart_WithAnOutdatedVersion_IsRejected`. The code, the domain experts and the tests then use the same words.
- **Group the scenarios of one activity in one class**, and let their names say what differs between them: `PlacingAnOrder_ShipsIt` and `PlacingAnOrder_ForAnEmptyCart_IsRejected` differ by the state and the outcome. A class with more than five or six scenarios usually splits along business lines.
- **Give all the context the behaviour needs, and only that.** Each Given step should matter to the outcome, so a reader can tell why the result is what it is.
- **Let the When step be the feature.** The scenarios of one feature share their When, and differ in their Givens and Thens. When a scenario seems to need two actions, the first one is part of the state, so it goes to Given.
- **Check every outcome that matters**, including the ones that say nothing happened, such as "nothing was shipped".
- **Reuse the fragments.** Requests, messages and [scenarios](api-testing.md#name-the-state-with-scenarios) written once and named in business terms make a new test read as a new sentence made of known words.
- **When a test fails, ask what changed.** A bug: fix the code. A behaviour that moved: move the test. A behaviour nobody wants anymore: delete the test. A name that says what the system should do makes that choice quick.

## Where each check belongs

Business rules belong in [business logic tests](business-logic.md). They run in memory, so they're fast enough to cover every rule and edge case, such as a confirmed cart or an empty one.

API tests cover what happens around the rules. The request can fail mapping or validation, middleware such as authorization can say no, and the HTTP contract, with its status, headers and problem details, is what clients depend on. API tests also check the wiring to the event store and the bus. Write them for the important scenarios of each endpoint and each message flow. This is Martin Thwaites' [outside-in approach](https://www.infoq.com/news/2024/04/qcon-london-outsidein-testing/): test at the points where the parts of a system meet and production behaviour shows, and replace only what you don't own, such as a third-party service.

Tests of an [app out of process](telemetry.md#test-an-app-out-of-process), such as one Aspire starts, cover a few journeys with the real infrastructure, through the API only.

## Choosing the Given

A test is as believable as its setup, so set up the state the way it comes about in production:

- **Requests**, when clients create the state through the [app's API](api-testing.md#write-each-request-once). The setup runs the same validation and handlers as production, and keeps working when the app changes how it stores data. It costs a full flow per step, and reaches only the states the API allows. A test of an app out of process sets up with requests only.
- **Events**, with `AppendToStream(...)`, when the app is event-sourced, so its history is its state. The setup is short and exact, and reaches states the API no longer creates, such as events of an older version. The test then depends on the event schema, so append only events the app really writes; the business logic tests show which ones a command produces.
- **Messages**, with `Publish(...)`, when the state comes from another module or system that the app listens to.
- **Actions**, with `Action(...)`, for what's outside the app, such as the time.

An empty `Given()` describes the initial state: the first product in a new cart, or reading a cart that doesn't exist. Most behaviour happens in a state, such as confirming a cart with products, so most tests start from Given steps that build it.

## Deterministic test data

A test can state exact results only when it controls every input that can change between runs. That starts in the code:

- **Resolve the inputs at the edge.** The endpoint or command handler reads the time, generates the ids and asks other systems for values, such as a price, then passes them into the command, as the [shopping cart decider](business-logic.md#decider-and-command-handling-tests) gets `Now` and the unit price. The business logic decides only from the command and the state, so its tests expect exact events.
- **Let the client name what it creates**, where the API allows it, as the shop's cart id comes from the client. The test then knows every id it checks.
- **Keep the edge replaceable.** Register the clock and the clients of other systems in the app's services, so the test host can swap them.

Then control those inputs in each test:

- **Ids**: new for each test, kept in its fields. Read an id the server generated with [`ctx.CreatedId()`](api-testing.md#use-an-id-the-server-created).
- **Time**: the app reads an injected `TimeProvider`, the test replaces it with a fake one and moves it with `Action(...)`, as the shop's [fake clock plugin](messaging.md#write-a-plugin) does. Then the test checks the exact timestamp.
- **What you don't own**, such as a price list or an exchange rate: a fixed answer in the test host, through `WithWebHostBuilder(...)`.
- **Random values**: generated in the test, so it knows them, or left out of the checks, since `Body` compares only the fields you list.

## What Then checks

Then lists the expectations of the When step. They run in order, and the first one that fails stops the test with the step, what it expected and what it found. The [reference](reference.md#expectations) lists them all. A few principles decide what to put there:

- **Check what the When step caused.** Ogooreck leaves the messages and events of Given steps out of `ExpectPublished` and `ExpectAppended`, so Then describes the behaviour, not the setup. When the app's reaction to a message is the behaviour, publish that message in When.
- **Check the app's reaction to your input.** When the When step publishes `OrderPlaced`, the result is what the app did with it: the `ShipOrder` it sent, checked with `ExpectPublished(...)` or `ExpectCausation(Published(new OrderPlaced(...), Sent(new ShipOrder(...))))`.
- **Check through what clients see**: the response, the messages and events that leave the app, or a read through the API. The test then keeps passing when the app changes how it stores data.
- **List the whole reaction.** `ExpectPublished` and `ExpectAppended` are exact, so the test shows everything the action caused. When the app starts publishing something new, the test fails, and you decide whether that's intended.
- **Check errors the way the client gets them**, with `ExpectError` and the problem details.
- **Check what the behaviour promises.** A test that also checks unrelated headers and fields breaks on unrelated changes, and its name stops saying what it checks.

The [Testing Event Sourcing, Emmett edition](https://event-driven.io/en/testing_event_sourcing_emmett_edition/) article explains the same approach in TypeScript.

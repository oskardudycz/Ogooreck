# Testing the API

[Ogooreck](../README.md) · [Business logic](business-logic.md) · **API** · [Messaging](messaging.md) · [Telemetry](telemetry.md) · [Given / When / Then](given-when-then.md) · [Agents](coding-agents.md) · [Reference](reference.md)

`ApiSpecification<Program>` starts your app in the test process with `WebApplicationFactory<Program>`, sends the requests of each step, and checks what the app did. Add these usings to your tests:

snippet: ApiUsings

The samples on this page test the shop from the [getting started](../README.md#getting-started): carts, products and orders. Most of them call the version of the shop that keeps its data in memory; the last sections use its Marten and Wolverine versions.

## Share one app

Inject `ApiSpecification<Program>` as a class fixture. It starts the app on the first step and stops it after the last test of the class. Each test then uses its own new ids, so the tests of a class, or of several classes, share the app without seeing each other's data.

When the tests need a changed host, such as other settings or a replaced service, write the setup once in a subclass, such as `ShopApi: ApiSpecification<Program>`, and pass it to the base constructor. The Marten version of the shop points the app at the test database this way:

snippet: MartenShopApi

Share that subclass through your test framework's fixtures: `IClassFixture`, a collection or assembly fixture, NUnit's `SetUpFixture` or MSTest's `AssemblyInitialize`. The [reference](reference.md#setting-up-the-specification) lists the other ways to start an app, including one that runs out of process.

## Write each request once

A step is a function of `HttpClient`. Write the requests of a module once, named after what they do, and reuse them in Given and When:

snippet: ApiRequests

A request that needs headers, such as `If-Match` for an optimistic concurrency check, builds an `HttpRequestMessage`, as `CheckOut` and `RemoveProduct` do.

## Name the state with scenarios

Most behaviour happens in a state: checking out a cart that has products, or a cart that is already checked out. Group the Given steps that build a state into an array named after it, and reuse it across tests:

snippet: ApiScenario

`Given(scenario, more...)` adds steps for one test, and `Scenario(scenario, more...)` builds another reusable array. A scenario can mix requests with the [published messages, appended events and actions](#set-up-the-state-with-events-messages-and-time) below.

## Check the response

`ExpectResponse` checks the status and, optionally, the body and the headers. `Body` compares the fields you list and allows others, and the order and length of arrays matter:

snippet: ApiGetCart

snippet: ApiPostCreated

A request with a stale `If-Match` version gets a different answer than one with the current version:

snippet: ApiIfMatch

Ogooreck doesn't follow redirects and sends no cookies on its own, so the test sees what the app answered:

snippet: ApiRedirectsAndHtml

A step that acts as the visitor's browser sends the cookies that earlier responses set, with `SendCookies = true`:

snippet: ApiSendCookies

`ctx.Cookies` holds those cookies as a browser keeps them, in .NET's `CookieCollection`: a cookie is kept per name, domain and path, the last `Set-Cookie` of one wins, a deleted or expired cookie is gone, a cookie for another site's domain is left out, and a step sends only the cookies whose domain and path match its URL. Expiry follows the specification's clock, so moving a fake clock past a cookie's `Max-Age` expires it. Each step turns sending on for itself, so the steps of one scenario can also act as two browsers.

`Body(expected)` serializes the expected fields with the app's response JSON settings: MVC's output formatter settings when registered, otherwise the minimal API settings. That includes string enums, naming policies and custom converters. Field names are compared using the inherited `PropertyNameCaseInsensitive` setting, including inside nested objects and arrays. `api.With(spec => spec.Json(options))` overrides these settings for that specification.

For a check that needs a typed body, use `Body<T>(check)`. It deserializes with those same settings:

snippet: ApiTypedBody

For a check on the raw HTTP response, use `Satisfying(response => ...)`. The standalone helpers `GetResultFromJson<T>()` and `ReadFromJsonAsync<T>()` use web defaults unless you pass JSON options; they cannot discover the app's settings from an `HttpResponseMessage`. Prefer the built-in body expectations to copying serializer configuration into the tests.

## Check errors

`ExpectError` checks an error status and, optionally, the problem details the client gets, field by field:

snippet: ApiErrors

A Given request that fails stops the test with its step, status and body. Wrap a Given request that may fail, such as reading an order that may not exist yet, in `Attempt(...)`.

## Use an id the server created

A step that needs an id the server generated builds its path, and its body, from the step context: `Get(ctx => ...)`, `Post(ctx => ..., ctx => new ResolveIncident(ctx.CreatedId<Guid>()))`, or `Request((client, ctx) => ...)`. `ctx.CreatedId()` reads the id from the last path segment of the `Location` header of the first `201 Created` response, ignoring its query string, and `ctx.CreatedId<T>()` converts it. `Body(ctx => ...)` builds the expected body when Then checks the response, so it sees that id, and any value the test captured while Given and When ran. `Body(new { ... })` builds its object earlier, when the test defines Then. A typed record states every field, so a null field must be null in the response:

snippet: ApiCreatedId

`ctx.Responses` holds all earlier responses, for anything else a step needs from them.

`ctx.LastResponse` is the latest of them, for example to follow a redirect. `ctx.Steps` lists every earlier step with each request it sent and its response, including each attempt of `Eventually`, and the messages and events the step caused. `ctx.ResponsesOf(method, path)` finds the responses to one request by its method and path, in the order their responses arrived, so `ctx.ResponsesOf(HttpMethod.Post, "/login").First()` reads the first login without counting steps; `Last()`, `Single()` and an index work too, and each fails with a message that lists the requests the steps sent. A response check reads the same context through `ExpectResponse(status, ctx => [...])`, which builds the checks once the status matches: `ExpectResponse(Found, ctx => [RedirectsTo($"/carts/{ctx.CreatedId()}")])`.

## Set up the state with events, messages and time

A Given step can also append events, publish a message or run an action. With Marten, append the events the app would have written; the projection catch-up runs after the step, so the request reads the result:

snippet: MartenAppendSetup

With Wolverine, publish the events as another module would; the handlers finish before the next step:

snippet: WolverinePublishSetup

`Action(...)` runs any code between steps, such as moving a fake clock:

snippet: WolverineAction

[Choosing the Given](given-when-then.md#choosing-the-given) explains when to use which.

## Other test frameworks and F#

Ogooreck throws its own `AssertionException`, so it works with any test framework. The [NUnit](/src/dotnet/Ogooreck.NUnit.Tests/CartTests.cs), [MSTest](/src/dotnet/Ogooreck.MSTest.Tests/CartTests.cs) and [TUnit](/src/dotnet/Ogooreck.TUnit.Tests/CartTests.cs) samples run the same cart test.

From F#, open `Ogooreck.API.ApiSpecification` as a type:

snippet: FSharpApiTest

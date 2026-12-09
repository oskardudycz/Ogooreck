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

`Post`, `Put`, `Patch` and `Query` send their body as JSON. A body that is already an `HttpContent` goes as it is, so `AddProductWithTheCartPageForm` posts a form with `FormUrlEncodedContent`, as the shop's cart page does. A file upload works the same way, with `MultipartFormDataContent`.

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

Ogooreck doesn't follow redirects, so the test sees what the app answered:

snippet: ApiRedirectsAndHtml

The sample shop keeps a guest's cart in a cookie: opening a cart sets it, and `GET /cart` shows the cart named in it. The first test checks the cookie that opening a cart sets. The second tests that a returning guest sees their cart, so its `GET /cart` sends the cookie back with `SendCookies = true`:

snippet: ApiCookies

Ogooreck keeps the cookies that the responses of a scenario set, and sends them with each request that has `SendCookies = true`; a request without it sends none. `RequestOptions` sets what a request sends besides its path and body: its query, its headers, and with `SendCookies`, the cookies. Ogooreck sends a cookie only to the paths and domains it allows, as a browser does, and drops it after its `Max-Age` on the scenario's clock, so a test can move a fake clock 30 days ahead and see `GET /cart` return 404. To use a cookie's value in a step or a check, read `ctx.Cookies`.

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

To use one of them, find it by its request. Here the Given step checks out the cart, and the When step opens the order at the `Location` the checkout answered with:

snippet: ApiEarlierResponses

`ctx.ResponsesOf(method, path)` returns the responses to that request in the order they arrived, and `Single()`, `First()`, `Last()` or an index picks one. When no response matches, the step fails and lists the requests the steps sent. `ctx.LastResponse` is the latest response of any request. `ctx.Steps` lists every earlier step with its requests and responses, including each attempt of `Eventually`, and the messages it published and the events it appended.

A check reads the same context through `ExpectResponse(status, ctx => [...])`, which builds its checks once the status matches. `ExpectResponse(Found, ctx => [RedirectsTo($"/carts/{ctx.CreatedId()}")])` checks a redirect to a cart the server created.

## Set up the state with events, messages and time

A Given step can also append events, publish a message or run an action. With Marten, append the events the app would have written; the projection catch-up runs after the step, so the request reads the result:

snippet: MartenAppendSetup

With Wolverine, publish the events as another module would; the handlers finish before the next step:

snippet: WolverinePublishSetup

`Action(...)` runs any code between steps, such as moving a fake clock:

snippet: WolverineAction

[Choosing the Given](given-when-then.md#choosing-the-given) explains when to use which.

## Test a flow across several apps

When a flow crosses apps, such as one app sending a message that another app handles, give each app its own specification and run the steps of the other apps with `On(otherApp, step)`, in Given or in When:

snippet: OnAnotherApp

The test still runs once. Ogooreck starts every app the steps name, waits after each step until the catch-ups of all of them are done and no app records anything new, and counts the messages, events, traces and metrics of every app in the expectations. Don't run a second Given/When/Then on another app inside a step to set it up: that run waits only for its own app, and its spans fall outside the test's trace.

## Other test frameworks and F#

Ogooreck throws its own `AssertionException`, so it works with any test framework. The [NUnit](/src/dotnet/Ogooreck.NUnit.Tests/CartTests.cs), [MSTest](/src/dotnet/Ogooreck.MSTest.Tests/CartTests.cs) and [TUnit](/src/dotnet/Ogooreck.TUnit.Tests/CartTests.cs) samples run the same cart test.

From F#, open `Ogooreck.API.ApiSpecification` as a type:

snippet: FSharpApiTest

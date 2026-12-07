# Migrating from Ogooreck 0.x

[Ogooreck](../README.md) · [API testing](api-testing.md) · [Agents](coding-agents.md) · [Reference](reference.md)

Ogooreck 1.x keeps Given / When / Then and replaces the HTTP transform DSL with normal `HttpClient` requests. Migrate one behaviour at a time: its Given steps build all the state, one When performs the action under test, and Then checks its outcome.

## Update setup and packages

Upgrade `Ogooreck` and the plugin packages you use together. Refresh the installed `ogooreck-tests` skill from the upgraded project's packages as described in [coding agents](coding-agents.md#teach-agents-to-write-ogooreck-tests).

`new ApiSpecification<Program>()` still starts an in-process app. Replace `ApiSpecification.Setup(factory)` with `ApiSpecification.For<Program>(_ => factory)`. To customize the factory, use `For<Program>(factory => factory.WithWebHostBuilder(...))` or put that setup in a shared subclass of `ApiSpecification<Program>`. Move logging configuration into the test host.

The core and plugin packages allow newer external dependencies within the same major, starting from the version each package was built against. For example, a Marten requirement of `[9.58.0, 10.0.0)` accepts 9.64.0; it does not accept 10.0.0. A new dependency major needs a compatibility review and an updated Ogooreck package.

## Replace the HTTP DSL

Keep `using static Ogooreck.API.ApiSpecification;` and import statuses with `using static System.Net.HttpStatusCode;`.

| Before (0.x) | After (1.x) |
|---|---|
| `SEND(URI(path), POST, BODY(value))` | `Post(path, value)` |
| `SEND(URI(path), GET)` | `Get(path)` |
| `RequestDefinition` | `TestStep` |
| `TestContext` in a request callback | `StepContext` |
| `URI(ctx => ...GetCreatedId())` | `Get(ctx => $"/carts/{ctx.CreatedId()}")` |
| `HEADERS(IF_MATCH(version))` | Set `request.Headers.IfMatch` on an `HttpRequestMessage` |
| `Then(OK, RESPONSE_BODY(expected), ct)` | `Then([ExpectResponse(OK, Body(expected))], ct)` |
| `RESPONSE_BODY<T>(assert)` | Prefer `Body(expected)` for known fields; use `Body<T>(assert)` for typed assertions |
| `RESPONSE_ETAG_HEADER(version)` | `ETag(WeakETag(version))` inside `ExpectResponse` |
| `RESPONSE_LOCATION_HEADER(path)` | `Location(path)` inside `ExpectResponse` |
| `CREATED_WITH_DEFAULT_HEADERS(...)` | List the promised headers explicitly with `ExpectResponse(Created, Location(...), ETag(...))` |
| `BAD_REQUEST`, `NOT_FOUND`, `CONFLICT`, `PRECONDITION_FAILED`, `METHOD_NOT_ALLOWED` | `ExpectError(BadRequest)`, `ExpectError(NotFound)`, and the corresponding HTTP statuses |
| `And(...)` and response-chaining `Scenario(...)` | Requests in Given, reusable `TestStep[]` scenarios, and `StepContext` |
| `Until(...)` | A plugin or `CatchUp(...)`; `Eventually(request)` only when the app has no idle signal |

Write each request once as a step and reuse it in Given and When:

snippet: ApiRequests

Pass the test's cancellation token to `Then` and the HTTP requests. In xUnit v3 it is `Xunit.TestContext.Current.CancellationToken`; inside a two-argument request callback, `ctx.CancellationToken` carries the step's token.

## Turn request chains into scenarios

Each test has one When. Requests that create its starting state belong in Given. Use `ctx.CreatedId<T>()` when a later request needs an id from an earlier response:

snippet: ApiCreatedId

Name reusable sequences with `TestStep[]`, and join them with `Scenario(existing, more...)`:

snippet: ApiScenario

Split a chain that checks several behaviours into separate tests. For example, checking out belongs in When for the test of checkout's status, and in Given for the test that reads the placed order. Fixtures share the app and its connections; Given builds each test's business state.

## Check response changes

`Body(expected)` matches the fields you list and permits additional response fields. Arrays now require the same length and order, including nested arrays. State the order the endpoint promises in the expected value.

Both `Body(expected)` and `Body<T>(check)` use the app's response JSON settings, including string enums and custom converters. Do not migrate typed assertions into `Satisfying(async response => ...GetResultFromJson<T>())`: that standalone helper defaults to web JSON settings. Use a typed body assertion when a comparison of known fields is insufficient:

snippet: ApiTypedBody

`Location(path)` checks an exact value. For a server-generated location or a prefix check, use a predicate such as `Location(location => location.StartsWith("/orders/", StringComparison.Ordinal))`. `ETag(WeakETag(version))` checks the complete weak ETag value.

The client no longer follows redirects, and sends cookies only when a step asks for them. Check the redirect itself with `ExpectResponse(Found, RedirectsTo(path))`, then test the destination separately if needed. Send authentication headers explicitly when the endpoint requires them. To send the cookies that earlier responses set, pass `new RequestOptions { SendCookies = true }` to the step, as in [Cookies](api-testing.md#check-the-response).

## Let the app finish each step

Add the plugin for the app's messaging or event-store tool with `Use(...)`, so each step waits for its handlers and projections. Add `CatchUp(...)` for a consumer without a plugin. Use `Eventually(...)` only for an app that exposes no idle signal; it repeats the When request until the response expectations pass. See [messaging and event stores](messaging.md).

The MCP server needs no TRX package in the test projects. [Coding agents](coding-agents.md#set-up-the-mcp-server) explains which TRX report it reads and what it reports without one.

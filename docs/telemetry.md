# Testing telemetry and apps out of process

[Ogooreck](../README.md) · [Business logic](business-logic.md) · [API](api-testing.md) · [Messaging](messaging.md) · **Telemetry** · [Given / When / Then](given-when-then.md) · [Agents](coding-agents.md) · [Reference](reference.md)

Your dashboards, alerts and whoever investigates a problem in production rely on the spans and metrics the app records. They're an output of the app like the response, so a test can check them, and a change that drops a span the team needs fails a test.

## Check spans and metrics

`ExpectTrace` checks that the spans of the test's steps contain a span tree:

<!-- snippet: ApiTrace -->
<a id='snippet-ApiTrace'></a>
```cs
[Fact]
public Task CheckingOut_PublishesAndHandlesOrderPlaced() =>
    api.Given(AddProduct(cartId, "socks"))
        .When(CheckOut(cartId))
        .Then([
            ExpectTrace(Span("POST /carts/{id}/checkout",
                Span("publish OrderPlaced",
                    Span("handle OrderPlaced"))))
        ], ct);
```
<sup><a href='/src/dotnet/Ogooreck.Api.Tests/Carts/CartsApiTests.cs#L158-L170' title='Snippet source file'>snippet source</a> | <a href='#snippet-ApiTrace' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

`ExpectMetric` checks how much a counter grew since the Given steps ended:

<!-- snippet: ApiMetric -->
<a id='snippet-ApiMetric'></a>
```cs
[Fact]
public Task CheckingOut_CountsAWebOrder() =>
    api.Given(AddProduct(cartId, "socks"))
        .When(CheckOut(cartId))
        .Then([
            ExpectMetric("orders.placed",
                new Dictionary<string, string>
                {
                    ["channel"] = "web",
                    ["cart.id"] = cartId.ToString()
                },
                increase: 1)
        ], ct);
```
<sup><a href='/src/dotnet/Ogooreck.Api.Tests/Carts/CartsApiTests.cs#L172-L188' title='Snippet source file'>snippet source</a> | <a href='#snippet-ApiMetric' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

With the app in the test process, the When step waits until no span of the test's steps is still open, then each expectation checks once. A span that never ends fails the step at the deadline, naming the span, for example `spans of the When action: 1 open: handle OrderPlaced.`

Spans are tied to a test by their trace id, and so are the spans of work that continues another trace with a link to a step, as [How messages are tied to a test](messaging.md#how-messages-are-tied-to-a-test) shows. A measurement recorded in process counts when its trace is a step's trace or when it was recorded in one of those continuing spans. A measurement has no trace id when it comes from an observable instrument, from a counter recorded outside any request, or over OTLP. Give such metrics a tag unique to the test, as the `cart.id` tag above, or run those tests one at a time. `ExpectCorrelatedTrace()` checks that all spans of a trace carry the same correlation id.

## Test an app out of process

When Aspire starts the app, it runs in its own process and exports its telemetry over OTLP. Start an `OtlpReceiver` in the test, pass its `Endpoint` to the app, and tell the specification to read telemetry from it:

<!-- snippet: AspireSpecification -->
<a id='snippet-AspireSpecification'></a>
```cs
public sealed class AspireApi: ApiSpecification, IAsyncDisposable
{
    public static readonly OtlpReceiver Otlp = OtlpReceiver.Start();

    public static readonly AspireApp App = new(Otlp, withKafka: true);

    public AspireApi() : base(App.Api, spec => spec
        .Telemetry(Otlp)
        .Use(App.Kafka)
        .Deadline(TimeSpan.FromSeconds(30)))
    {
    }
```
<sup><a href='/src/dotnet/Ogooreck.Aspire.Tests/Fixtures/AspireApi.cs#L5-L20' title='Snippet source file'>snippet source</a> | <a href='#snippet-AspireSpecification' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

The tests look the same as for an app in process:

<!-- snippet: AspireTest -->
<a id='snippet-AspireTest'></a>
```cs
[Fact]
public async Task CheckingOut_ExportsTheRequestSpanOverOtlp()
{
    var cartId = Guid.NewGuid();

    await api.Given(AddProduct(cartId, "socks"))
        .When(CheckOut(cartId))
        .Then([
            ExpectResponse(Created),
            ExpectTrace(Span("POST /carts/{id}/checkout", Cart(cartId)))
        ], Ct);
}
```
<sup><a href='/src/dotnet/Ogooreck.Aspire.Tests/AspireApiTests.cs#L19-L34' title='Snippet source file'>snippet source</a> | <a href='#snippet-AspireTest' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

The receiver also passes everything it receives on to the endpoint the tests export to, so the app's spans show up next to the test's.

Over OTLP, metrics arrive in periodic exports, so an increase from a Given step can arrive after the When step started. Either tag such metrics with something only the When step touches, or start the receiver with `WaitForMetricsExport = true`: it waits for the next export of each process before and after the When step. Set `ServiceName` to the app's `service.name` when other processes, such as the `dotnet` CLI that Aspire runs the app with, export to the same receiver.

## See your test runs as traces

Set `OTEL_EXPORTER_OTLP_ENDPOINT` when you run the tests, and Ogooreck sends the spans of the test process there, with no code and no extra package:

```shell
OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4317 dotnet test
```

Each test becomes a trace in the Aspire dashboard, Jaeger, an OpenTelemetry Collector or any OTLP backend. Its root span names the test, its file and line. Below it come starting the app, each step with the app's spans under it and the time the step waited for the app to catch up, and each expectation. A test that hangs still leaves its spans, because Ogooreck sends them every 50 ms and names the test on each span. The `Ogooreck` meter records how long runs, app starts, steps, catch-ups and expectations take.

The service is named after the test project unless you set `OTEL_SERVICE_NAME`. Ogooreck reads the other standard `OTEL_*` variables too, such as `OTEL_EXPORTER_OTLP_PROTOCOL` and `OTEL_EXPORTER_OTLP_HEADERS`.

An app started with `For<Program>()` runs in the test process, so its spans are already in that export. Ogooreck starts the app with `OTEL_SDK_DISABLED=true`, so the app's own OpenTelemetry setup doesn't send each span a second time. When a test checks what that setup collects, set `OGOORECK_OTLP_EXPORT=false`: Ogooreck then exports nothing and leaves the app's setup on.

While it exports, Ogooreck listens to every `ActivitySource`. Code that behaves differently when its source has a listener can pass with the export on and fail without it, so run such a test with plain `dotnet test` too.

An app in its own process sends its own spans. They carry the step's trace id, because Ogooreck sends the `traceparent` header with each request, so they only need to reach the same backend:

1. Start an `OtlpReceiver` in the test, as above. It passes what it receives on to the tests' endpoint when that endpoint takes OTLP over HTTP (`OTEL_EXPORTER_OTLP_PROTOCOL=http/protobuf`).
2. In the AppHost, give the app the receiver's `Endpoint` as `OTEL_EXPORTER_OTLP_ENDPOINT`, and `http/protobuf` as `OTEL_EXPORTER_OTLP_PROTOCOL`.
3. Give the app its own OpenTelemetry export, such as the one in Aspire's ServiceDefaults.

## Keep the traces of a CI run

In CI, run an OpenTelemetry Collector that writes the spans to a file, and upload the file when the run fails. This repository's workflow uses this configuration:

<!-- snippet: .github/otel-collector.yaml -->
<a id='snippet-.github/otel-collector.yaml'></a>
```yaml
receivers:
  otlp:
    protocols:
      http:
        endpoint: 0.0.0.0:4318
exporters:
  file:
    path: /spans/spans.pb
    format: proto
service:
  pipelines:
    traces:
      receivers: [otlp]
      exporters: [file]
```
<sup><a href='#snippet-.github/otel-collector.yaml' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

Download the file of a failed run, and read it with the [MCP server](coding-agents.md)'s `ogooreck_import_spans` or any tool that reads OTLP.

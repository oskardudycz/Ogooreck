using System.Globalization;
using Ogooreck.Assertions;

namespace Ogooreck.API;

public partial class ApiSpecification
{
    private const string MessageId = "messaging.message.id";
    private const string CorrelationId = "messaging.message.correlation_id";
    private const string CausationId = "messaging.message.causation_id";

    /// <summary>
    /// Checks what the app did inside: the test's finished spans contain the expected tree, and the failure lists those spans.
    /// The test's spans are those whose trace id belongs to a Given step or an attempt of the When step, so spans of parallel tests don't count,
    /// and the spans that continue another trace with a link to one of those steps, with the spans below them.
    /// A child expected span may be anywhere below its parent in the same trace. For an app in process, the When step waits until no span of the test's steps is open,
    /// and the tree is checked once; a span that never ends fails the step at the deadline, naming it. Over OTLP or with your own source, it waits until the tree arrives,
    /// and fails at the deadline.
    /// </summary>
    /// <example>
    /// <code>
    /// await api.Given(AddProduct(cartId, "socks"))
    ///     .When(PlaceOrder(cartId))
    ///     .Then([ExpectTrace(Span("POST /carts/{id}/orders", Span("publish OrderPlaced")))], ct);
    /// </code>
    /// </example>
    public static Expectation ExpectTrace(ExpectedSpan root) =>
        new(async outcome =>
        {
            var call = $"ExpectTrace({root})";
            RequireTelemetry(outcome, call);

            IReadOnlyList<RecordedSpan> spans = [];
            if (outcome.Telemetry.ChecksSpansOnce)
            {
                spans = outcome.Telemetry.Spans();
                if (SpanTree.MismatchOf(root, spans) is { } found)
                    throw new AssertionException(
                        $"{outcome.When}: {call}: {found}.{Environment.NewLine}Finished spans of the test:{Environment.NewLine}{SpanTree.Describe(spans)}");
                return;
            }

            await Waiting.Until(outcome, call, () => outcome.Telemetry.SpansArrived,
                _ =>
                {
                    spans = outcome.Telemetry.Spans();
                    return Task.FromResult(SpanTree.MismatchOf(root, spans));
                },
                mismatch =>
                    $"{outcome.When}: {call}: {mismatch}, when the deadline of {outcome.Deadline} passed.{Environment.NewLine}Finished spans of the test:{Environment.NewLine}{SpanTree.Describe(spans)}");
        })
        { WaitsForSpans = true };

    /// <summary>Describes a span for <c>ExpectTrace</c> by its name, with the spans expected below it. Any attributes are allowed.</summary>
    /// <example>
    /// <code>
    /// Span("POST /carts/{id}/orders", Span("publish OrderPlaced"))
    /// </code>
    /// </example>
    public static ExpectedSpan Span(string name, params ExpectedSpan[] children) =>
        new(name, new Dictionary<string, string>(), children);

    /// <summary>
    /// Describes a span for <c>ExpectTrace</c> by its name and the attributes it must have, with the spans expected below it.
    /// Attribute values are compared as strings, as Java's <c>String.valueOf</c> writes them: <c>true</c>, <c>1.5</c>.
    /// </summary>
    /// <example>
    /// <code>
    /// ExpectTrace(Span("POST /carts/{id}/orders", new Dictionary&lt;string, string&gt; { ["cart.closed"] = "true", ["cart.total"] = "1.5" }))
    /// </code>
    /// </example>
    public static ExpectedSpan Span(string name, IReadOnlyDictionary<string, string> attributes,
        params ExpectedSpan[] children) =>
        new(name, attributes, children);

    /// <summary>
    /// Checks that correlation ids flow through the app's handlers. It checks the test's finished spans once, after catch-up:
    /// every span in a trace that carries <c>messaging.message.correlation_id</c> carries the same one,
    /// and a span with <c>messaging.message.causation_id</c> is below the span whose <c>messaging.message.id</c> it names, in the same trace.
    /// It fails when no span carries a correlation id. For an app in process, it makes the When step wait until no span of the test's steps is open, as <c>ExpectTrace</c> does.
    /// </summary>
    /// <example>
    /// <code>
    /// .Then([
    ///     ExpectTrace(Span("POST /carts/{id}/orders", Span("publish OrderPlaced", Span("handle OrderPlaced")))),
    ///     ExpectCorrelatedTrace()
    /// ], ct);
    /// </code>
    /// </example>
    public static Expectation ExpectCorrelatedTrace() =>
        new(outcome =>
        {
            const string call = "ExpectCorrelatedTrace()";
            RequireTelemetry(outcome, call);

            var spans = outcome.Telemetry.Spans();
            var mismatch = CorrelationMismatchOf(spans);
            if (mismatch is not null)
                throw new AssertionException(
                    $"{outcome.When}: {call}: {mismatch}.{Environment.NewLine}Finished spans of the test:{Environment.NewLine}{SpanTree.Describe(spans)}");
            return Task.CompletedTask;
        })
        { WaitsForSpans = true };

    /// <summary>
    /// Checks what the app reports: the increase of metric <paramref name="name"/> since the baseline, taken before the When step,
    /// summed across series whose tags include <paramref name="tags"/>, equals <paramref name="increase"/>.
    /// For an app in process, the When step waits until no span of the test's steps is open, then the increase is checked once, so a wrong one fails at once;
    /// a background worker that records outside any request needs a catch-up that waits for it. With an <c>OtlpReceiver</c> that waits for metrics exports, it checks once after the next export.
    /// Otherwise it waits until the increase matches, fails at once when it is greater, and at the deadline when it is smaller.
    /// </summary>
    /// <remarks>
    /// A histogram counts its measurements, not their sum. Observable instruments count their latest value minus the baseline value.
    /// Measurements recorded under the test's traces count; measurements without a trace id, such as observable instruments or work outside any request,
    /// count by tags only, so filter them by a tag unique to the test or run those tests serially.
    /// </remarks>
    /// <example>
    /// <code>
    /// await api.Given(AddProduct(cartId, "socks"))
    ///     .When(PlaceOrder(cartId))
    ///     .Then([ExpectMetric("orders.placed", new Dictionary&lt;string, string&gt; { ["channel"] = "web" }, 1)], ct);
    /// </code>
    /// </example>
    public static Expectation ExpectMetric(string name, IReadOnlyDictionary<string, string> tags, double increase) =>
        new(async outcome =>
        {
            var call = $"ExpectMetric({name}, {SpanTree.Describe(tags)}, {Format(increase)})";
            RequireTelemetry(outcome, call);

            if (outcome.Telemetry.ChecksMetricsOnce)
            {
                var increased = await outcome.Telemetry.Increase($"{outcome.When}: {call}", name, tags, outcome.CancellationToken);
                if (increased != increase)
                    throw new AssertionException(
                        $"{outcome.When}: {call}: expected an increase of {Format(increase)} since the baseline, but found {Format(increased)}.");
                return;
            }

            await Waiting.Until(outcome, call, () => outcome.Telemetry.MeasurementsArrived,
                async ct =>
                {
                    var found = await outcome.Telemetry.Increase($"{outcome.When}: {call}", name, tags, ct);
                    if (found > increase)
                        throw new AssertionException(
                            $"{outcome.When}: {call}: expected an increase of {Format(increase)} since the baseline, but found {Format(found)}, which is more.");
                    return found == increase ? null : Format(found);
                },
                found =>
                    $"{outcome.When}: {call}: expected an increase of {Format(increase)} since the baseline, but found {found} when the deadline of {outcome.Deadline} passed.");
        })
        { WaitsForSpans = true, WaitsForMetrics = true };

    /// <summary>
    /// Checks the current value of gauge <paramref name="name"/>, summed across series whose tags include <paramref name="tags"/>,
    /// after the Given and When steps have run.
    /// </summary>
    /// <remarks>
    /// Unlike <see cref="ExpectMetric"/>, this checks the gauge's latest reported value rather than its increase during the When step,
    /// so Given steps can establish the state the gauge reflects.
    /// </remarks>
    /// <example>
    /// <code>
    /// await api.Given(PlaceOrder(orderId))
    ///     .When(GetOrder(orderId))
    ///     .Then([ExpectGauge("orders.in_progress", new Dictionary&lt;string, string&gt; { ["cart.id"] = orderId.ToString() }, 1)], ct);
    /// </code>
    /// </example>
    public static Expectation ExpectGauge(string name, IReadOnlyDictionary<string, string> tags, double value) =>
        new(async outcome =>
        {
            var call = $"ExpectGauge({name}, {SpanTree.Describe(tags)}, {Format(value)})";
            RequireTelemetry(outcome, call);

            if (outcome.Telemetry.ChecksMetricsOnce)
            {
                var found = await outcome.Telemetry.Value($"{outcome.When}: {call}", name, tags, outcome.CancellationToken);
                if (found != value)
                    throw new AssertionException(
                        $"{outcome.When}: {call}: expected value {Format(value)}, but found {Describe(found)}.");
                return;
            }

            await Waiting.Until(outcome, call, () => outcome.Telemetry.MeasurementsArrived,
                async ct =>
                {
                    var found = await outcome.Telemetry.Value($"{outcome.When}: {call}", name, tags, ct);
                    return found == value ? null : Describe(found);
                },
                found =>
                    $"{outcome.When}: {call}: expected value {Format(value)}, but found {found} when the deadline of {outcome.Deadline} passed.");
        })
        { WaitsForSpans = true, WaitsForMetrics = true };

    private static string Describe(double? value) => value is { } found ? Format(found) : "none";

    private static void RequireTelemetry(Outcome outcome, string call)
    {
        if (outcome.Telemetry.IsOff)
            throw new AssertionException(
                $"{outcome.When}: {call} needs telemetry, but telemetry is off for this specification; configure a source with Telemetry(...), for example TelemetrySources.InProcess().");
    }

    private static string Format(double value) => value.ToString(CultureInfo.InvariantCulture);

    private static string? CorrelationMismatchOf(IReadOnlyList<RecordedSpan> spans)
    {
        var correlated = spans.Where(span => span.Attributes.ContainsKey(CorrelationId)).ToList();
        if (correlated.Count == 0)
            return $"No span carries the attribute {CorrelationId}";

        foreach (var trace in correlated.GroupBy(span => span.TraceId))
        {
            var correlationId = trace
                .GroupBy(span => span.Attributes[CorrelationId])
                .MaxBy(group => group.Count())!
                .Key;

            foreach (var span in trace)
            {
                var spanCorrelationId = span.Attributes[CorrelationId];
                if (spanCorrelationId != correlationId)
                    return $"Span '{span.Name}' carries correlation '{spanCorrelationId}', but its trace carries '{correlationId}'";
            }
        }

        var handlersOf = spans
            .Where(span => span.Attributes.ContainsKey(MessageId))
            .GroupBy(span => span.Attributes[MessageId])
            .ToDictionary(group => group.Key, group => group.ToList());

        foreach (var span in spans)
        {
            if (!span.Attributes.TryGetValue(CausationId, out var causationId)
                || span.Attributes.TryGetValue(CorrelationId, out var spanCorrelationId) && causationId == spanCorrelationId)
                continue;

            if (!handlersOf.TryGetValue(causationId, out var handlers))
                return $"Span '{span.Name}' was caused by message {causationId}, but no span handled that message";

            if (!handlers.Any(handler => ReferenceEquals(handler, span) || SpanTree.IsBelow(span, handler, spans)))
                return $"Span '{span.Name}' was caused by message {causationId}, but is not below '{handlers[0].Name}' that handled it";
        }

        return null;
    }
}

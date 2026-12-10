namespace Ogooreck.API;

/// <summary>
/// A finished span, as an <see cref="ITelemetrySource"/> adds it. <c>ExpectTrace</c> and <c>ExpectCorrelatedTrace</c> read these.
/// Create one only in a custom source.
/// </summary>
/// <param name="TraceId">The trace id as 32 lowercase hex characters, as in a W3C <c>traceparent</c>. The span counts for a test when it is one of the test's trace ids.</param>
/// <param name="SpanId">The span id as 16 lowercase hex characters.</param>
/// <param name="ParentSpanId">The parent span id, or null for a root span.</param>
/// <param name="Name">The span name that <c>Span(name, ...)</c> matches, for example <c>POST /carts/{id}/orders</c>.</param>
/// <param name="Attributes">The attributes, with values written as Java's <c>String.valueOf</c> does: <c>true</c>, <c>1.5</c>.</param>
/// <example>
/// <code>
/// spans.Add(new RecordedSpan(traceId, spanId, parentSpanId, "publish OrderPlaced", new Dictionary&lt;string, string&gt;()));
/// </code>
/// </example>
public sealed record RecordedSpan(string TraceId, string SpanId, string? ParentSpanId, string Name,
    IReadOnlyDictionary<string, string> Attributes)
{
    /// <summary>
    /// The trace ids that the span's links point to, as 32 lowercase hex characters. An app that continues an earlier trace, such as a timeout handler
    /// that starts its span under the stored <c>traceparent</c> of a stream's last event, links that span to the step that triggered it. The span, the spans below it,
    /// and the messages and events they write then count for that step.
    /// </summary>
    /// <example>
    /// <code>
    /// spans.Add(new RecordedSpan(traceId, spanId, null, "handle TimeOutPayment", new Dictionary&lt;string, string&gt;()) { LinkedTraceIds = [whenTraceId] });
    /// </code>
    /// </example>
    public IReadOnlyList<string> LinkedTraceIds { get; init; } = [];

    /// <summary>
    /// The spans that the span's links point to, as trace and span ids in lowercase hex. Work that continues another trace can itself be taken over:
    /// a timeout handler that runs in the trace of a step-linked worker may continue a stream's earlier trace and link to the handler's span.
    /// A span linked to a span that counts for a step counts too, together with the spans below it, so the chain of links is followed span by span.
    /// </summary>
    /// <example>
    /// <code>
    /// spans.Add(new RecordedSpan(traceId, spanId, earlierSpanId, "close cart", new Dictionary&lt;string, string&gt;()) { LinkedSpans = [(handlerTraceId, handlerSpanId)] });
    /// </code>
    /// </example>
    public IReadOnlyList<(string TraceId, string SpanId)> LinkedSpans { get; init; } = [];
}

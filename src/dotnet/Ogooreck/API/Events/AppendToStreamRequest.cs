namespace Ogooreck.API;

/// <summary>What an <c>AppendToStream</c> step asks the event store to save: the stream id, events in order and the step's W3C <c>traceparent</c>.</summary>
/// <example>
/// <code>
/// AppendingToStream((request, ct) =&gt; store.AppendToStream(request, ct))
/// </code>
/// </example>
public sealed record AppendToStreamRequest(object StreamId, IReadOnlyList<object> Events, string Traceparent);

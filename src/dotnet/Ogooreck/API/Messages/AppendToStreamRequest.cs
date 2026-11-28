namespace Ogooreck.API;

/// <summary>What an <c>AppendToStream</c> step asks the event store to save: the stream id, events in order and the step's W3C <c>traceparent</c>.</summary>
/// <example>
/// <code>
/// public async Task AppendToStream(AppendToStreamRequest request, CancellationToken ct)
/// {
///     await using var session = store.LightweightSession();
///     session.SetHeader("traceparent", request.Traceparent);
///     session.Events.Append((Guid)request.StreamId, request.Events);
///     await session.SaveChangesAsync(ct);
/// }
/// </code>
/// </example>
public sealed record AppendToStreamRequest(object StreamId, IReadOnlyList<object> Events, string Traceparent);

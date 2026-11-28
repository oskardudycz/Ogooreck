namespace Ogooreck.API;

/// <summary>What a <c>Publish</c> step asks the publish function to put on the bus: the messages, in order, and the step's W3C <c>traceparent</c>.</summary>
/// <example>
/// <code>
/// PublishingWith&lt;EventPublisher&gt;(async (publisher, request, _) =&gt;
/// {
///     foreach (var message in request.Messages)
///         await publisher.Publish(message, request.Traceparent);
/// })
/// </code>
/// </example>
public sealed record PublishRequest(IReadOnlyList<object> Messages, string Traceparent);

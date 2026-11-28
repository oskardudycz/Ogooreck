namespace Ogooreck.API;

/// <summary>An adapter that appends a scenario's event batch to a stream. Register your own implementation in the app's services to replace a plugin's default appender.</summary>
/// <remarks>This contract is optional. Use <c>AppendingToStreamWith&lt;TStore&gt;(...)</c> with a callback to adapt an existing store interface or use backend-specific operations.</remarks>
public interface IEventStore
{
    /// <summary>Appends the whole batch in order and waits until it is saved. Carry <see cref="AppendToStreamRequest.Traceparent"/> into the events so recording and causation can identify the step.</summary>
    /// <example>
    /// <code>
    /// api.AppendingToStreamWith&lt;IEventStore&gt;()
    /// </code>
    /// </example>
    public Task AppendToStream(AppendToStreamRequest request, CancellationToken ct);
}

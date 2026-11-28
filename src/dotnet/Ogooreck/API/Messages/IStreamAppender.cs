namespace Ogooreck.API;

/// <summary>Appends the events of an <c>AppendToStream</c> step to a stream. The Marten plugin registers its own appender in the app's services; register yours there to append your way and keep the plugin's recording and catch-up.</summary>
/// <example>
/// <code>
/// builder.ConfigureServices(services =&gt; services.AddScoped&lt;IStreamAppender&gt;(_ =&gt; new AppAppender(seen, () =&gt; disposed++)))
/// </code>
/// </example>
/// <remarks>This contract is optional. Use <c>AppendingToStreamWith&lt;TStore&gt;(...)</c> with a callback to adapt an existing store interface or use backend-specific operations.</remarks>
public interface IStreamAppender
{
    /// <summary>Appends the whole batch in order and waits until it is saved. Carry <see cref="AppendToStreamRequest.Traceparent"/> into the events so recording and causation can identify the step.</summary>
    /// <example>
    /// <code>
    /// api.AppendingToStreamWith&lt;IStreamAppender&gt;()
    /// </code>
    /// </example>
    public Task AppendToStream(AppendToStreamRequest request, CancellationToken ct);
}

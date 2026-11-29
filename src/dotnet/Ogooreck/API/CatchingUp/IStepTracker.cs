namespace Ogooreck.API;

/// <summary>
/// A wait that wraps each step, for tools that track what a step causes only while it runs, such as Wolverine's tracked sessions.
/// Ogooreck runs the step inside <see cref="Track"/>; the tracker must call the step exactly once, and the catch-up is done when it returns.
/// It reports its consumers' progress the same way as an <see cref="ICatchUp"/>.
/// </summary>
/// <example>
/// <code>
/// public sealed class SessionTracker(IHost host): IStepTracker
/// {
///     public Task Track(Func&lt;CancellationToken, Task&gt; step, CatchUpContext context) =&gt;
///         host.TrackActivity(context.TimeLeft).ExecuteAndWaitAsync((IMessageContext _) =&gt; step(context.Token));
/// }
///
/// spec.CatchUp(new SessionTracker(host));
/// </code>
/// </example>
public interface IStepTracker
{
    /// <summary>Runs <paramref name="step"/> once and waits until the app has processed what it caused, reporting progress to <paramref name="context"/>.</summary>
    /// <example>
    /// <code>
    /// await tracker.Track(step, context);
    /// </code>
    /// </example>
    public Task Track(Func<CancellationToken, Task> step, CatchUpContext context);
}

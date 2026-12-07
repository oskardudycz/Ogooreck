namespace Ogooreck.API;

/// <summary>
/// What a catch-up gets from Ogooreck for one step: the token that stops it at the deadline, the time left until then,
/// and the calls that report how far each consumer got. Ogooreck makes one per catch-up and step.
/// </summary>
/// <example>
/// <code>
/// context.NotCaughtUp("OrderStatus projection", $"processed up to event {processed} of {appended}");
/// await shard.WaitForChange(context.Token);
/// </code>
/// </example>
public sealed class CatchUpContext
{
    private readonly CatchUpProgress progress;
    private readonly Func<TimeSpan> timeLeft;

    internal CatchUpContext(CatchUpProgress progress, CancellationToken token, Func<TimeSpan> timeLeft)
    {
        this.progress = progress;
        this.timeLeft = timeLeft;
        Token = token;
    }

    /// <summary>Cancelled when Ogooreck's deadline passes or Then is cancelled. Pass it to every wait, so the catch-up stops when Ogooreck stops waiting.</summary>
    /// <example>
    /// <code>
    /// await Task.Delay(Timeout.Infinite, context.Token);
    /// </code>
    /// </example>
    public CancellationToken Token { get; }

    /// <summary>The time left until Ogooreck's deadline, on the specification's clock, for a tool call that takes a timeout and no token. It is read from Ogooreck's deadline, not from a second clock.</summary>
    /// <example>
    /// <code>
    /// var offsets = consumer.QueryWatermarkOffsets(partition, context.TimeLeft);
    /// </code>
    /// </example>
    public TimeSpan TimeLeft => timeLeft();

    /// <summary>Reports that <paramref name="consumer"/> has processed what the step caused, so a deadline failure no longer lists it.</summary>
    /// <example>
    /// <code>
    /// context.CaughtUp("OrderStatus projection");
    /// </code>
    /// </example>
    public void CaughtUp(string consumer) => progress.CaughtUp(consumer);

    /// <summary>
    /// Reports that <paramref name="consumer"/> hasn't processed everything the step caused yet, and how far it got.
    /// When the deadline passes, the step fails with the last progress of each consumer that hadn't caught up, as "&lt;consumer&gt;: &lt;progress&gt;.".
    /// </summary>
    /// <example>
    /// <code>
    /// context.NotCaughtUp("OrderStatus projection", "processed up to event 118 of 120");
    /// </code>
    /// </example>
    public void NotCaughtUp(string consumer, string progress) => this.progress.NotCaughtUp(this, consumer, progress);

    /// <summary>
    /// Reports that <paramref name="consumer"/> failed on <paramref name="message"/> and its tool moved past it, for example Marten skipped the event,
    /// Wolverine moved the message to its dead letter queue, or the consumer rejected it. The step goes on, its <c>catch-up</c> span lists the skip,
    /// and <c>ExpectConsumerSkip</c> checks it. Pass no <paramref name="error"/> for a deliberate reject.
    /// </summary>
    /// <example>
    /// <code>
    /// context.Skipped("RabbitMQ queue shipping", observed, null);
    /// </code>
    /// </example>
    public void Skipped(string consumer, Observed message, Exception? error) =>
        progress.Skipped(new ConsumerReport(consumer, message, error));

    /// <summary>
    /// Reports that <paramref name="consumer"/> failed on <paramref name="message"/> and its tool stays on it, for example the broker delivers it again and again.
    /// The step fails at once with "&lt;consumer&gt; failed on &lt;message&gt;: &lt;error&gt;", without waiting for the deadline, and the other catch-ups' token is cancelled,
    /// unless Then expects that failure with <c>ExpectConsumerFailure</c>. The consumer counts as done either way.
    /// </summary>
    /// <example>
    /// <code>
    /// context.Failed("RabbitMQ queue shipping", observed, new InvalidOperationException("delivered 4 times"));
    /// </code>
    /// </example>
    public void Failed(string consumer, Observed message, Exception error) =>
        progress.Failed(new ConsumerReport(consumer, message, error));

    /// <summary>
    /// Reports that <paramref name="consumer"/> failed, but not on one message its tool can name, for example a subscription that can't reach its broker, or a database outage.
    /// The step fails at once with "&lt;consumer&gt; failed: &lt;error&gt;", as <see cref="Failed(string, Observed, Exception)"/> does, unless Then expects a failure with <c>ExpectConsumerFailure()</c>.
    /// </summary>
    /// <example>
    /// <code>
    /// context.Failed("Marten subscription KafkaProducer:All", new InvalidOperationException("the broker is unreachable"));
    /// </code>
    /// </example>
    public void Failed(string consumer, Exception error) =>
        progress.Failed(new ConsumerReport(consumer, null, error));

    internal void Returned() => progress.Returned(this);
}

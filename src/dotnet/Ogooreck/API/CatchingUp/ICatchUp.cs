namespace Ogooreck.API;

/// <summary>
/// A wait after each step, until the app's consumers have processed what the step caused, that reports how far each consumer got.
/// Ogooreck calls <see cref="CatchUp"/> after each step, in rounds, until a round records nothing new, and runs the catch-ups of a round at the same time.
/// Return when each consumer has caught up. When Ogooreck's deadline passes first, the step fails with the last progress each consumer reported,
/// so report it with <see cref="CatchUpContext.NotCaughtUp"/> while you wait, and stop when <see cref="CatchUpContext.Token"/> is cancelled.
/// </summary>
/// <example>
/// <code>
/// public sealed class OrdersCatchUp(OrdersQueue queue): ICatchUp
/// {
///     public async Task CatchUp(CatchUpContext context)
///     {
///         while (queue.Pending &gt; 0)
///         {
///             context.NotCaughtUp("orders queue", $"{queue.Pending} orders pending");
///             await queue.WaitForChange(context.Token);
///         }
///         context.CaughtUp("orders queue");
///     }
/// }
///
/// spec.CatchUp(new OrdersCatchUp(queue));
/// </code>
/// </example>
public interface ICatchUp
{
    /// <summary>Waits until each consumer this catch-up watches has processed what the step caused, reporting their progress to <paramref name="context"/>.</summary>
    /// <example>
    /// <code>
    /// await catchUp.CatchUp(context);
    /// </code>
    /// </example>
    public Task CatchUp(CatchUpContext context);
}

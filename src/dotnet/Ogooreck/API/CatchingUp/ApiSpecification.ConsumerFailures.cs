using System.Text.Json;
using Ogooreck.Assertions;

namespace Ogooreck.API;

public partial class ApiSpecification
{
    /// <summary>
    /// Checks that a consumer failed on <paramref name="message"/> after the When step, for a test whose behaviour is that failure.
    /// The When step then accepts that failure instead of failing at once; a failure on any other message still fails it. The message is compared on all fields, as <c>ExpectPublished</c> compares it.
    /// </summary>
    /// <example>
    /// <code>
    /// .Then([ExpectConsumerFailure(new ShipOrder(cartId))], ct)
    /// </code>
    /// </example>
    public static Expectation ExpectConsumerFailure(object message) => ConsumerFailure(message, null);

    /// <summary>
    /// Checks that a consumer failed after the When step, for a test whose behaviour is that failure, such as a subscription that can't reach its broker.
    /// It accepts any consumer failure, also one that names no message, so use <see cref="ExpectConsumerFailure(object)"/> when the failure has a message to check.
    /// </summary>
    /// <example>
    /// <code>
    /// .Then([ExpectConsumerFailure()], ct)
    /// </code>
    /// </example>
    public static Expectation ExpectConsumerFailure() =>
        new(outcome => outcome.Failures.Count > 0
            ? Task.CompletedTask
            : throw new AssertionException($"{outcome.When}: ExpectConsumerFailure(): expected a consumer to fail, but no consumer failed."))
        {
            ExpectsFailure = _ => true
        };

    /// <summary>
    /// Checks that <paramref name="consumer"/> failed on <paramref name="message"/> after the When step, as <see cref="ExpectConsumerFailure(object)"/> does, for plugin authors who build an expectation in their tool's words.
    /// A failure of another consumer doesn't count.
    /// </summary>
    /// <example>
    /// <code>
    /// ExpectConsumerFailure(new ShipOrder(cartId), "RabbitMQ queue shipping")
    /// </code>
    /// </example>
    public static Expectation ExpectConsumerFailure(object message, string consumer) => ConsumerFailure(message, consumer);

    /// <summary>
    /// Checks that a consumer skipped <paramref name="message"/> after the When step: it failed on it, and its tool moved past it, for example to a dead letter queue.
    /// The message is compared on all fields, as <c>ExpectPublished</c> compares it.
    /// </summary>
    /// <example>
    /// <code>
    /// .Then([ExpectConsumerSkip(new ShipOrder(cartId))], ct)
    /// </code>
    /// </example>
    public static Expectation ExpectConsumerSkip(object message) => ConsumerSkip(message, null);

    /// <summary>
    /// Checks that <paramref name="consumer"/> skipped <paramref name="message"/> after the When step, as <see cref="ExpectConsumerSkip(object)"/> does, for plugin authors who build an expectation in their tool's words.
    /// </summary>
    /// <example>
    /// <code>
    /// ExpectConsumerSkip(new ShipOrder(cartId), "RabbitMQ queue shipping")
    /// </code>
    /// </example>
    public static Expectation ExpectConsumerSkip(object message, string consumer) => ConsumerSkip(message, consumer);

    private static Expectation ConsumerFailure(object message, string? consumer) =>
        new(outcome => Reported(outcome.Failures, "ExpectConsumerFailure", "fail on", "but no consumer failed.", message, consumer, outcome))
        {
            ExpectsFailure = report => Matches(report, message, consumer)
        };

    private static Expectation ConsumerSkip(object message, string? consumer) =>
        new(outcome => Reported(outcome.Skips, "ExpectConsumerSkip", "skip", "but no consumer skipped it.", message, consumer, outcome));

    private static Task Reported(IReadOnlyList<ConsumerReport> reports, string call, string verb, string none, object message,
        string? consumer, Outcome outcome)
    {
        if (reports.Any(report => Matches(report, message, consumer)))
            return Task.CompletedTask;
        var expected = $"{message.GetType().Name} {JsonSerializer.Serialize(message, message.GetType(), outcome.Json)}";
        throw new AssertionException(consumer is null
            ? $"{outcome.When}: {call}(...): expected a consumer to {verb} {expected}, {none}"
            : $"{outcome.When}: {call}(...): expected {consumer} to {verb} {expected}, but it didn't.");
    }

    private static bool Matches(ConsumerReport report, object message, string? consumer) =>
        (consumer is null || report.Consumer == consumer) && report.Message is { } observed
                                                          && DifferenceOfOne(PublishedWording, observed.Message, message, 0) is null;
}

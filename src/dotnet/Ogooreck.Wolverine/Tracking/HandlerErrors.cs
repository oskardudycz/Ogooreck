using System.Collections.Concurrent;
using System.Diagnostics;

namespace Ogooreck.Wolverine;

internal sealed class HandlerErrors
{
    public static readonly HandlerErrors Shared = new();

    private readonly ConcurrentDictionary<Guid, string> last = new();
    private readonly ConcurrentDictionary<StepCondition, byte> watching = new();
    private readonly ActivityListener listener;

    private HandlerErrors()
    {
        listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Wolverine",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = Stopped
        };
        ActivitySource.AddActivityListener(listener);
    }

    public string? Of(Guid envelopeId) => last.GetValueOrDefault(envelopeId);

    public void Watch(StepCondition condition) => watching[condition] = 0;

    public void Unwatch(StepCondition condition) => watching.TryRemove(condition, out _);

    private void Stopped(Activity activity)
    {
        if (activity.Status != ActivityStatusCode.Error || !Guid.TryParse($"{activity.GetTagItem("messaging.message_id")}", out var id))
            return;
        var exception = activity.Events.LastOrDefault(item => item.Name == "exception");
        last[id] = $"{exception.Tags.FirstOrDefault(tag => tag.Key == "exception.message").Value}";
        foreach (var condition in watching.Keys)
            condition.ReportFailure(id);
    }
}

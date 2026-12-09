using System.Diagnostics;

namespace Ogooreck.Api.Tests.API.Telemetry;

public static class TestSpans
{
    public const string MessageId = "messaging.message.id";
    public const string CorrelationId = "messaging.message.correlation_id";
    public const string CausationId = "messaging.message.causation_id";

    private static readonly ActivitySource Handlers = new("Ogooreck.Api.Tests");

    private static readonly ActivitySource Work = new("Ogooreck.Api.Tests.Work");

    public static Task Emit(params (string Name, (string Key, string Value)[] Attributes)[] spans)
    {
        foreach (var (name, attributes) in spans)
        {
            using var span = Handlers.StartActivity(name);
            foreach (var (key, value) in attributes)
                span?.SetTag(key, value);
        }

        return Task.CompletedTask;
    }

    public static void EmitBelow(string traceparent, string name, params (string Key, string Value)[] attributes)
    {
        using var span = Handlers.StartActivity(name, ActivityKind.Consumer, ActivityContext.Parse(traceparent, null));
        foreach (var (key, value) in attributes)
            span?.SetTag(key, value);
    }

    public static string ContinueWithALink(string traceparent, string name, string childName)
    {
        #region ContinuingAnEarlierTrace

        var lastEvent = ActivityContext.Parse(traceparent, null);
        using var span = Handlers.StartActivity(name, ActivityKind.Internal,
            lastEvent, links: [new ActivityLink(Activity.Current!.Context)]);

        #endregion

        using var child = Handlers.StartActivity(childName)!;
        return child.Id!;
    }

    public static Activity StartOpenWithALink(string name, string traceparent)
    {
        var previous = Activity.Current;
        var activity = Work.StartActivity(name, ActivityKind.Internal, ActivityContext.Parse(traceparent, null),
            links: [new ActivityLink(previous!.Context)])!;
        Activity.Current = previous;
        return activity;
    }

    public static Activity StartOpen(string name, string traceparent)
    {
        var previous = Activity.Current;
        var activity = Work.StartActivity(name, ActivityKind.Internal, traceparent)!;
        Activity.Current = previous;
        return activity;
    }

    public sealed class ActivityHolder: IDisposable
    {
        private readonly List<Activity> activities = [];

        public void Add(Activity activity) => activities.Add(activity);

        public void Dispose()
        {
            foreach (var activity in activities)
                activity.Stop();
        }
    }
}

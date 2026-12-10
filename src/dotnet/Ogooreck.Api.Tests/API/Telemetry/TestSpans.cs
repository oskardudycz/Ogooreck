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
        var lastEvent = ActivityContext.Parse(traceparent, null);
        using var span = Handlers.StartActivity(name, ActivityKind.Internal,
            lastEvent, links: [new ActivityLink(Activity.Current!.Context)]);

        using var child = Handlers.StartActivity(childName)!;
        return child.Id!;
    }

    public static string ContinueFromContinuedWork(string traceparent, string name, string childName)
    {
        var step = Activity.Current!;
        Activity.Current = null;
        string continued;
        using (Handlers.StartActivity("expire authorization", ActivityKind.Internal, default(ActivityContext),
                   links: [new ActivityLink(step.Context)]))
        using (Handlers.StartActivity("handle TimeOutPayment"))
            continued = ContinueWithALink(traceparent, name, childName);
        Activity.Current = step;
        return continued;
    }

    public static Activity StartOpenFromContinuedWork(string name, string traceparent)
    {
        var step = Activity.Current!;
        Activity.Current = null;
        Activity work;
        using (Handlers.StartActivity("expire authorization", ActivityKind.Internal, default(ActivityContext),
                   links: [new ActivityLink(step.Context)]))
        using (Handlers.StartActivity("handle TimeOutPayment"))
            work = StartOpenWithALink(name, traceparent);
        Activity.Current = step;
        return work;
    }

    public static string Finished(string name)
    {
        var previous = Activity.Current;
        Activity.Current = null;
        string traceparent;
        using (var span = Handlers.StartActivity(name)!)
            traceparent = span.Id!;
        Activity.Current = previous;
        return traceparent;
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

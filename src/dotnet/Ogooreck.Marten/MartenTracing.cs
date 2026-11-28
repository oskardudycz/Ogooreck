using System.Diagnostics;

namespace Ogooreck.Marten;

internal static class MartenTracing
{
    public static readonly ActivitySource Source = new("Ogooreck.Marten");

    static MartenTracing() => ActivitySource.AddActivityListener(new ActivityListener
    {
        ShouldListenTo = source => source == Source,
        Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData
    });
}

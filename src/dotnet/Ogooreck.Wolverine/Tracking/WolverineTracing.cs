using System.Diagnostics;

namespace Ogooreck.Wolverine;

internal static class WolverineTracing
{
    public static readonly ActivitySource Source = new("Ogooreck.Wolverine");

    static WolverineTracing() => ActivitySource.AddActivityListener(new ActivityListener
    {
        ShouldListenTo = source => source == Source || source.Name == "Wolverine",
        Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData
    });
}

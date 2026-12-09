namespace Ogooreck.API;

internal sealed class RunApps(SpecificationSettings main, IReadOnlyList<SpecificationSettings> others)
{
    private readonly SpecificationSettings[] all = [main, .. others];

    public ICatchUp[] CatchUps => [.. all.SelectMany(app => app.CatchUps.Items).Distinct()];

    public IStepTracker[] AroundSteps => [.. all.SelectMany(app => app.AroundSteps.Items).Distinct()];

    public RecordingSource[] Recordings =>
        [.. all.SelectMany(app => app.Recordings.Items).DistinctBy(recording => (recording.Recorded, recording.Role))];

    public int RecordedCount => Recordings.Sum(recording => recording.Count);
}

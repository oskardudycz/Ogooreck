namespace Ogooreck.Mcp;

internal sealed class DurationOutliers
{
    private const double OutlierRatio = 10;
    private readonly Dictionary<(string Name, string Framework), List<double>> durations = [];

    public void Record(IEnumerable<TrxResult> tests)
    {
        foreach (var test in tests)
        {
            var key = (test.Name, test.Framework);
            if (!durations.TryGetValue(key, out var list))
                durations[key] = list = [];
            list.Add(test.Duration.TotalSeconds);
        }
    }

    public DurationOutlier[] Detect() =>
        durations
            .Where(entry => entry.Value.Count > 1)
            .Select(entry =>
            {
                var sorted = entry.Value.Order().ToArray();
                var min = sorted[0];
                var mid = sorted.Length / 2;
                var median = sorted.Length % 2 == 0 ? (sorted[mid - 1] + sorted[mid]) / 2 : sorted[mid];
                var max = sorted[^1];
                var ratio = max / Math.Max(median, 0.0001);
                return new DurationOutlier(entry.Key.Name, entry.Key.Framework, min, median, max, ratio);
            })
            .Where(outlier => outlier.Ratio > OutlierRatio)
            .OrderByDescending(outlier => outlier.Ratio)
            .ToArray();
}

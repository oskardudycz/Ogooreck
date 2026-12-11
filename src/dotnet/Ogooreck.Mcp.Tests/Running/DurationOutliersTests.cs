using Xunit;

namespace Ogooreck.Mcp.Tests.Running;

public class DurationOutliersTests
{
    [Fact]
    public void RecordingAnOddNumberOfAttemptsWithASlowOutlier_FlagsItUsingTheMiddleMedian()
    {
        var outliers = new DurationOutliers();
        outliers.Record([Result("CartTests.CheckingOut", TimeSpan.FromMilliseconds(10))]);
        outliers.Record([Result("CartTests.CheckingOut", TimeSpan.FromMilliseconds(12))]);
        outliers.Record([Result("CartTests.CheckingOut", TimeSpan.FromMilliseconds(150))]);

        var outlier = Assert.Single(outliers.Detect());
        Assert.Equal("CartTests.CheckingOut", outlier.Name);
        Assert.Equal("net11.0", outlier.Framework);
        Assert.Equal(0.01, outlier.MinSeconds);
        Assert.Equal(0.012, outlier.MedianSeconds);
        Assert.Equal(0.15, outlier.MaxSeconds);
        Assert.Equal(0.15 / 0.012, outlier.Ratio);
    }

    [Fact]
    public void RecordingAnEvenNumberOfAttemptsWithASlowOutlier_FlagsItUsingTheAveragedMedian()
    {
        var outliers = new DurationOutliers();
        outliers.Record([Result("CartTests.CheckingOut", TimeSpan.FromMilliseconds(10))]);
        outliers.Record([Result("CartTests.CheckingOut", TimeSpan.FromMilliseconds(10))]);
        outliers.Record([Result("CartTests.CheckingOut", TimeSpan.FromMilliseconds(30))]);
        outliers.Record([Result("CartTests.CheckingOut", TimeSpan.FromMilliseconds(250))]);

        var outlier = Assert.Single(outliers.Detect());
        Assert.Equal(0.02, outlier.MedianSeconds);
        Assert.Equal(0.25 / 0.02, outlier.Ratio);
    }

    [Fact]
    public void RecordingConsistentOrSingleAttemptDurations_FlagsNoOutliers()
    {
        var outliers = new DurationOutliers();
        outliers.Record([
            Result("CartTests.Steady", TimeSpan.FromMilliseconds(10)),
            Result("CartTests.Once", TimeSpan.FromSeconds(5))
        ]);
        outliers.Record([Result("CartTests.Steady", TimeSpan.FromMilliseconds(50))]);

        Assert.Empty(outliers.Detect());
    }

    [Fact]
    public void RecordingMultipleOutliers_OrdersThemByHighestRatioFirst()
    {
        var outliers = new DurationOutliers();
        outliers.Record([
            Result("CartTests.Moderate", TimeSpan.FromMilliseconds(10)),
            Result("CartTests.Extreme", TimeSpan.FromMilliseconds(1))
        ]);
        outliers.Record([
            Result("CartTests.Moderate", TimeSpan.FromMilliseconds(10)),
            Result("CartTests.Extreme", TimeSpan.FromMilliseconds(1))
        ]);
        outliers.Record([
            Result("CartTests.Moderate", TimeSpan.FromMilliseconds(120)),
            Result("CartTests.Extreme", TimeSpan.FromMilliseconds(50))
        ]);

        var detected = outliers.Detect();
        Assert.Equal(["CartTests.Extreme", "CartTests.Moderate"], detected.Select(item => item.Name));
    }

    private static TrxResult Result(string name, TimeSpan duration) =>
        new(name, "net11.0", "Passed", null, "", DateTimeOffset.UnixEpoch, duration);
}

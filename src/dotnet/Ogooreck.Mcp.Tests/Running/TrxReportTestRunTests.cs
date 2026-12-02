using Ogooreck.Mcp.Tests.Fixtures;
using Xunit;
using static Ogooreck.Mcp.Tests.Fixtures.Sources;

namespace Ogooreck.Mcp.Tests.Running;

public class TrxReportTestRunTests(McpServer server, SharedRuns runs): IClassFixture<McpServer>
{
    [Fact]
    public async Task RunningVSTestTests_ReadsTheirResultsFromTheTrxLogger()
    {
        var run = (await runs.Of(Fixture)).Result;

        Assert.Equal("--logger trx", run.ResultsFrom);
        Assert.Null(run.LostDetails);
    }

    [Fact]
    public async Task RunningTestsWithTheTrxReportExtension_ReadsTheirResultsFromItsReport()
    {
        var run = (await runs.Of(TestingPlatformProject, "--framework", "net11.0", "--coverlet")).Result;

        Assert.Equal("--report-trx", run.ResultsFrom);
        Assert.Null(run.LostDetails);
        Assert.NotEmpty(run.SlowestTests);
    }

    [Fact]
    public async Task RunningXunitTestsWithoutTheTrxReportExtension_ReadsTheirResultsFromXunitsOwnTrxReport()
    {
        var run = (await runs.Of(XunitProject)).Result;

        Assert.Equal("--report-xunit-trx", run.ResultsFrom);
        Assert.Null(run.LostDetails);
        Assert.Equal(new TestCounts(2, 1, 1, 0), run.Tests);
        Assert.Equal(["net11.0"], run.Frameworks);
        var failed = Assert.Single(run.FailedTests);
        Assert.Equal(XunitFailingTest, failed.Name);
        Assert.Contains("expected <200 OK>, but found <201 Created>", failed.Message);
        Assert.Equal(XunitFailingWhen, Assert.Single(failed.Runs).Location);
        Assert.Equal(2, run.SlowestTests.Length);
    }

    [Fact]
    public async Task RunningASolutionWhoseProjectsShareNoTrxReportOptionOnCI_ReadsTheResultsFromTheOutput()
    {
        await using var onCI = new McpServer
        {
            Environment = new()
            {
                ["GITHUB_ACTIONS"] = "true",
                ["CLAUDECODE"] = null,
                ["CLAUDE_CODE"] = null,
                ["CLAUDE_CODE_ENTRYPOINT"] = null
            }
        };
        await onCI.InitializeAsync();

        var run = await onCI.TestRun(TrxOptionsSolution, ["--framework", "net11.0"]);

        Assert.Equal("dotnet test output", run.ResultsFrom);
        Assert.True(run.Tests == new TestCounts(4, 3, 1, 0), $"Counted {run.Tests} from the dotnet test output:\n{string.Join('\n', run.OutputTail)}");
    }

    [Fact]
    public async Task RunningASolutionWhoseProjectsShareNoTrxReportOption_ReadsTheResultsFromTheOutputAndSaysWhatIsLost()
    {
        var run = await server.TestRun(TrxOptionsSolution, ["--framework", "net11.0"]);

        Assert.Equal("failed", run.Status);
        Assert.Equal("dotnet test output", run.ResultsFrom);
        Assert.Contains("SlowestTests", run.LostDetails);
        Assert.True(run.Tests == new TestCounts(4, 3, 1, 0), $"Counted {run.Tests} from the dotnet test output:\n{string.Join('\n', run.OutputTail)}");
        Assert.Equal(["net11.0"], run.Frameworks);
        var failed = Assert.Single(run.FailedTests);
        Assert.Equal(XunitFailingTest, failed.Name);
        Assert.Contains("expected <200 OK>, but found <201 Created>", failed.Message);
        Assert.Contains("ProductTests.cs", failed.StackTrace);
        Assert.Equal(XunitFailingWhen, Assert.Single(failed.Runs).Location);
        Assert.Empty(run.SlowestTests);
        Assert.Empty(run.RunErrors);
    }
}

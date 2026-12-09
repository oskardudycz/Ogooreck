using Ogooreck.Mcp.Tests.Fixtures;
using Xunit;
using static Ogooreck.Mcp.Tests.Fixtures.Sources;

namespace Ogooreck.Mcp.Tests.Running;

public class RunErrorsTests(McpServer server): IClassFixture<McpServer>
{
    [Fact]
    public async Task RunningTestsWhoseCleanupFails_FailsWithTheRunError()
    {
        var run = await server.TestRun(Fixture, ["--filter", "FullyQualifiedName~CleanupTests", "--", "xUnit.Explicit=on"]);

        Assert.Equal("failed", run.Status);
        Assert.Equal(new TestCounts(1, 1, 0, 0), run.Tests);
        Assert.Contains("[Test Class Cleanup Failure (Ogooreck.Mcp.Fixture.CleanupTests)] Xunit.Sdk.TestPipelineException",
            Assert.Single(run.RunErrors));
    }

    [Fact]
    public async Task RunningXunitTestsWhoseClassCleanupFailsOnTheTestingPlatform_CountsEachTestOnceAndFailsWithTheCleanupError()
    {
        var run = await server.TestRun(XunitTrxReportProject);

        Assert.Equal("failed", run.Status);
        Assert.Equal(new TestCounts(2, 2, 0, 0), run.Tests);
        Assert.Empty(run.FailedTests);
        Assert.Contains(run.RunErrors, error =>
            error.Contains("[Test Class Cleanup Failure (Ogooreck.Mcp.XunitTrxReportFixture.CleanupTests)]: Class fixture type 'Ogooreck.Mcp.XunitTrxReportFixture.FailingCleanup' threw in DisposeAsync", StringComparison.Ordinal)
            && error.Contains("the broker connection was already closed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RunningNoTests_FailsSayingSo()
    {
        var run = await server.TestRun(Fixture, ["--filter", "FullyQualifiedName~NoSuchTest"]);

        Assert.Equal("failed", run.Status);
        Assert.Equal(new TestCounts(0, 0, 0, 0), run.Tests);
        Assert.Equal("No test ran.", Assert.Single(run.RunErrors));
    }
}

using Ogooreck.Mcp.Tests.Fixtures;
using Xunit;
using static Ogooreck.Mcp.Tests.Fixtures.Sources;

namespace Ogooreck.Mcp.Tests.Running;

public class RunErrorsTests(McpServer server): IClassFixture<McpServer>
{
    [Fact]
    public async Task TestRun_WithACleanupThatFailsAfterThePassingTests_IsFailed_WithTheRunError()
    {
        var run = await server.TestRun(Fixture, ["--filter", "FullyQualifiedName~CleanupTests", "--", "xUnit.Explicit=on"]);

        Assert.Equal("failed", run.Status);
        Assert.Equal(new TestCounts(1, 1, 0, 0), run.Tests);
        Assert.Contains("[Test Class Cleanup Failure (Ogooreck.Mcp.Fixture.CleanupTests)] Xunit.Sdk.TestPipelineException",
            Assert.Single(run.RunErrors));
    }

    [Fact]
    public async Task TestRun_InWhichNoTestRan_IsFailed_SayingSo()
    {
        var run = await server.TestRun(Fixture, ["--filter", "FullyQualifiedName~NoSuchTest"]);

        Assert.Equal("failed", run.Status);
        Assert.Equal(new TestCounts(0, 0, 0, 0), run.Tests);
        Assert.Equal("No test ran.", Assert.Single(run.RunErrors));
    }
}

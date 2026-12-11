using Microsoft.Extensions.Time.Testing;
using Ogooreck.Mcp.Tests.Fixtures;
using Xunit;
using static Ogooreck.Mcp.Tests.Fixtures.Sources;

namespace Ogooreck.Mcp.Tests.Running;

public class RepeatedTestRunTests(McpServer server): IClassFixture<McpServer>
{
    [Fact]
    public async Task RepeatingTests_StopsAtTheFirstRunWithAFailure()
    {
        var run = await server.TestRun(Fixture, repeat: 3);

        Assert.Equal(1, run.Attempts);
        Assert.Equal("failed", run.Status);
        Assert.Equal(FailingTest, Assert.Single(run.FailedTests).Name);
        Assert.Equal(run.Spans, (await server.TestRunSpans()).Length);
    }

    [Fact]
    public async Task RepeatingTests_RunsThemAgainWhileTheyPass()
    {
        var run = await server.TestRun(Fixture, ["--filter", "FullyQualifiedName~RespondsWithCreated"], repeat: 2);

        Assert.Equal(2, run.Attempts);
        Assert.Equal(new TestCounts(1, 1, 0, 0), run.Tests);
        Assert.Equal("passed", run.Status);
        Assert.Empty(run.RunErrors);
    }

    [Fact]
    public async Task RepeatingTestsForAWhile_RunsThemAgainWhileTheyPassAndTimeIsLeft()
    {
        var run = await server.TestRun(Fixture, ["--filter", "FullyQualifiedName~RespondsWithCreated"], repeat: 2,
            repeatFor: 600);

        Assert.Equal(2, run.Attempts);
    }

    [Fact]
    public async Task RepeatingTestsForAWhile_StopsOnceTheTimeHasPassed()
    {
        await using var inProcess = await McpServer.StartInProcess(new FakeTimeProvider { AutoAdvanceAmount = TimeSpan.FromSeconds(10) });

        var run = await inProcess.TestRun(Fixture, ["--filter", "FullyQualifiedName~RespondsWithCreated"], repeatFor: 10);

        Assert.Equal(1, run.Attempts);
        Assert.Equal(0, run.ExitCode);
    }

    [Fact]
    public async Task RepeatingTestsForAWhile_StopsAtTheFirstRunWithAFailure()
    {
        var run = await server.TestRun(Fixture, repeatFor: 600);

        Assert.Equal(1, run.Attempts);
        Assert.Equal(FailingTest, Assert.Single(run.FailedTests).Name);
    }

    [Fact]
    public async Task RepeatingTestsUntilAFailure_StopsAtTheFirstOneThatMatches()
    {
        var run = await server.TestRun(Fixture, repeat: 3, repeatUntil: "RespondsWithOk");

        Assert.Equal(1, run.Attempts);
    }

    [Fact]
    public async Task RepeatingTestsUntilAFailure_RunsAgainAfterOneThatDoesNotMatch()
    {
        var run = await server.TestRun(Fixture, repeat: 2, repeatUntil: "a failure that never happens");

        Assert.Equal(2, run.Attempts);
        Assert.Equal(FailingTest, Assert.Single(run.FailedTests).Name);
    }
}

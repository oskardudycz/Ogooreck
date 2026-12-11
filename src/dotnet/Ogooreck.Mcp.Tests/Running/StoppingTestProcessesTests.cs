using System.Diagnostics;
using Ogooreck.Mcp.Tests.Fixtures;
using Xunit;
using static Ogooreck.Mcp.Tests.Fixtures.Sources;

namespace Ogooreck.Mcp.Tests.Running;

[CollectionDefinition(nameof(StoppingTestProcessesTests), DisableParallelization = true)]
public sealed class StoppingTestProcessesCollection;

[Collection(nameof(StoppingTestProcessesTests))]
public class StoppingTestProcessesTests(McpServer server): IClassFixture<McpServer>
{
    [Fact]
    public async Task RunningAHangingTestWithAHangTimeout_StopsTheRunAndNamesTheTest()
    {
        var run = await server.TestRun(Fixture, ["--filter", "FullyQualifiedName~NeverComes", "--", "xUnit.Explicit=on"],
            hangTimeout: 0.1);

        Assert.Equal("hung", run.Status);
        Assert.Equal([HangingTest], run.RunningWhenAborted);
        Assert.Contains("Before", Assert.Single(run.NeverEnded).EndedChildren);
        Assert.Empty(Process.GetProcessesByName(Fixture));
    }

    [Fact]
    public async Task RunningAHangingCatchUpWithAHangTimeout_StopsItAndReportsItsWaitState()
    {
        var run = await server.TestRun(Fixture, ["--filter", "FullyQualifiedName~HangsWithWaitState", "--", "xUnit.Explicit=on"],
            hangTimeout: 0.4);

        Assert.Equal("hung", run.Status);
        Assert.Equal([$"{Fixture}.ProductTests.WaitingOnACatchUpThatNeverFinishes_HangsWithWaitState"], run.RunningWhenAborted);
        Assert.Contains(run.NeverEnded, span => span.WaitState == "OrderStatus projection: processed up to event 3 of 5.");
        Assert.Empty(Process.GetProcessesByName(Fixture));
    }

    [Fact]
    public async Task RunningTestsThatFinishWithAHangTimeout_PassesWithoutStoppingThem()
    {
        var run = await server.TestRun(Fixture, ["--filter", "FullyQualifiedName~RespondsWithCreated"], hangTimeout: 5);

        Assert.Equal("passed", run.Status);
        Assert.Equal(new TestCounts(1, 1, 0, 0), run.Tests);
        Assert.Empty(run.RunningWhenAborted);
    }

    [Fact]
    public async Task RunningAHangingTestingPlatformTestWithAHangTimeout_StopsIt()
    {
        var run = await server.TestRun(TestingPlatformProject,
            ["--framework", "net11.0", "--treenode-filter", "/*/*/ProductTests/WaitingForAResponseThatNeverComes_Hangs"], hangTimeout: 0.1);

        Assert.Equal("hung", run.Status);
        Assert.Equal([$"{TestingPlatformProject}.ProductTests.WaitingForAResponseThatNeverComes_Hangs"], run.RunningWhenAborted);
        Assert.Empty(Process.GetProcessesByName(TestingPlatformProject));
    }

    [Fact]
    public async Task CancellingATestRun_StopsTheTestProcess()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var run = server.Client.CallToolAsync("ogooreck_test_run",
            new Dictionary<string, object?>
            {
                ["project"] = Fixture,
                ["arguments"] = new[] { "--no-build", "--configuration", Configuration, "--filter", "FullyQualifiedName~NeverComes", "--", "xUnit.Explicit=on" }
            },
            cancellationToken: cancel.Token).AsTask();
        await Until(() => Process.GetProcessesByName(Fixture).Length > 0, TimeSpan.FromMinutes(2));

        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        await Until(() => Process.GetProcessesByName(Fixture).Length == 0, TimeSpan.FromSeconds(30));
    }

    private static async Task Until(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, $"The condition did not hold within {timeout}.");
            await Task.Delay(TimeSpan.FromMilliseconds(200), TestContext.Current.CancellationToken);
        }
    }
}

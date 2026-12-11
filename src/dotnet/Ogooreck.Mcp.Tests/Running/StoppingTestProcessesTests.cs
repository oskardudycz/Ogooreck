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
    private const double HangTimeoutSeconds = 5;

    [Fact]
    public async Task RunningAHangingTestWithAHangTimeout_StopsTheRunAndNamesTheTest()
    {
        var run = await RunUntilHung(Fixture,
            ["--filter", "FullyQualifiedName~NeverComes", "--", "xUnit.Explicit=on"],
            span => span.Name == "Given");

        Assert.Equal("hung", run.Status);
        Assert.Equal([HangingTest], run.RunningWhenAborted);
        var neverEnded = Assert.Single(run.NeverEnded);
        Assert.Contains("Before", neverEnded.EndedChildren);
        Assert.Contains("Given", neverEnded.EndedChildren);
        Assert.Empty(Process.GetProcessesByName(Fixture));
    }

    [Fact]
    public async Task RunningAHangingCatchUpWithAHangTimeout_StopsItAndReportsItsWaitState()
    {
        var run = await RunUntilHung(Fixture,
            ["--filter", "FullyQualifiedName~HangsWithWaitState", "--", "xUnit.Explicit=on"],
            span => span.Attribute("ogooreck.wait.progress") == "OrderStatus projection: processed up to event 3 of 5.");

        Assert.Equal("hung", run.Status);
        Assert.Equal([$"{Fixture}.ProductTests.WaitingOnACatchUpThatNeverFinishes_HangsWithWaitState"], run.RunningWhenAborted);
        Assert.Contains(run.NeverEnded, span => span.WaitState == "OrderStatus projection: processed up to event 3 of 5.");
        Assert.Empty(Process.GetProcessesByName(Fixture));
    }

    [Fact]
    public async Task RunningTestsThatFinishWithAHangTimeout_PassesWithoutStoppingThem()
    {
        var run = await server.TestRun(Fixture, ["--filter", "FullyQualifiedName~RespondsWithCreated"], hangTimeout: 60);

        Assert.Equal("passed", run.Status);
        Assert.Equal(new TestCounts(1, 1, 0, 0), run.Tests);
        Assert.Empty(run.RunningWhenAborted);
    }

    [Fact]
    public async Task RunningAHangingTestingPlatformTestWithAHangTimeout_StopsIt()
    {
        var run = await RunUntilHung(TestingPlatformProject,
            ["--framework", "net11.0", "--treenode-filter", "/*/*/ProductTests/WaitingForAResponseThatNeverComes_Hangs"],
            span => span.Name == "Before");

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

    private static async Task<TestRunResult> RunUntilHung(string project, string[] arguments, Func<CollectedSpan, bool> ready)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var projectLock = await McpServer.LockProject(project);
        var observed = new CollectedSpans();
        await using var observer = SpanReceiver.Start(observed);
        var clock = new TestClock();
        var tool = new TestRunTool(new CollectedSpans(), new SpanForwarding(new Uri(observer.Endpoint, "v1/traces")), new SourceFiles(), clock);

        var running = tool.TestRun(Path.Combine(SourceDirectory, project),
            ["--no-build", "--configuration", Configuration, .. arguments],
            hangTimeout: HangTimeoutSeconds, ct: ct);

        await WaitForSpan(observer, observed, ready, running, ct);
        return await AdvanceUntilStopped(running, clock, TimeSpan.FromSeconds(HangTimeoutSeconds), ct);
    }

    private static async Task WaitForSpan(SpanReceiver observer, CollectedSpans observed, Func<CollectedSpan, bool> predicate,
        Task<TestRunResult> running, CancellationToken ct)
    {
        while (!observed.All().Any(predicate))
        {
            var received = observer.Received;
            if (observed.All().Any(predicate))
                return;
            var first = await Task.WhenAny(received, running);
            if (first == running)
                Assert.Fail($"The test run finished with status '{(await running).Status}' before the expected span arrived.");
            ct.ThrowIfCancellationRequested();
        }
    }

    private static async Task<TestRunResult> AdvanceUntilStopped(Task<TestRunResult> running, TestClock clock, TimeSpan step,
        CancellationToken ct)
    {
        while (!running.IsCompleted)
        {
            var nextTimer = clock.NextTimer;
            clock.Advance(step);
            await Task.WhenAny(running, nextTimer, Task.Delay(TimeSpan.FromMilliseconds(20), ct));
        }

        return await running;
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

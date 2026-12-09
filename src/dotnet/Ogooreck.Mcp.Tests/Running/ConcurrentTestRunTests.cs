using System.Text.Json;
using Ogooreck.Mcp.Tests.Fixtures;
using Xunit;
using static Ogooreck.Mcp.Tests.Fixtures.Sources;

namespace Ogooreck.Mcp.Tests.Running;

public class ConcurrentTestRunTests(McpServer server): IClassFixture<McpServer>
{
    [Fact]
    public async Task RunningTwoTestProjectsAtOnceOnOneServer_SavesEverySpanOfEachRunAndNoneOfTheOther()
    {
        var runs = await Task.WhenAll(server.TestRun(XunitProject), server.TestRun(TestingPlatformProject, ["--framework", "net11.0"]));

        var xunit = await SpansOf(runs[0]);
        var testingPlatform = await SpansOf(runs[1]);
        Assert.Equal(2, xunit.Count(span => span.Name == "Ogooreck Given/When/Then"));
        Assert.DoesNotContain(xunit, span => span.Service == TestingPlatformProject);
        Assert.Contains(testingPlatform, span => span.Service == TestingPlatformProject && span.Name == "Ogooreck Given/When/Then");
        Assert.DoesNotContain(testingPlatform, span => span.Service == XunitProject);
    }

    private static async Task<CollectedSpan[]> SpansOf(TestRunResult run) =>
        JsonSerializer.Deserialize<CollectedSpan[]>(await File.ReadAllTextAsync(run.SpansFile, TestContext.Current.CancellationToken),
            JsonSerializerOptions.Web)!;
}

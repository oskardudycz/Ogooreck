using System.Text.Json;
using ModelContextProtocol.Extensions.Tasks;
using ModelContextProtocol.Protocol;
using Ogooreck.Mcp.Tests.Fixtures;
using Xunit;
using static Ogooreck.Mcp.Tests.Fixtures.Sources;
using static Ogooreck.Mcp.Tests.Fixtures.ToolResults;

namespace Ogooreck.Mcp.Tests.Running;

public class BackgroundTestRunTests(McpServer server): IClassFixture<McpServer>
{
    [Fact]
    public async Task RunningTestsAsATask_RunsInTheBackgroundAndReturnsTheRunWhenItEnds()
    {
        var call = new CallToolRequestParams
        {
            Name = "ogooreck_test_run",
            Arguments = new Dictionary<string, JsonElement>
            {
                ["project"] = JsonSerializer.SerializeToElement(Fixture),
                ["arguments"] = JsonSerializer.SerializeToElement(new[]
                    { "--no-build", "--configuration", Configuration, "--filter", "FullyQualifiedName~RespondsWithCreated" })
            }
        };

        var ct = TestContext.Current.CancellationToken;
        await using var projectLock = await ProjectLock.Acquire(Fixture, exclusive: false, ct);

        var result = await server.Client.CallToolWithPollingAsync(call, cancellationToken: ct);

        Assert.Contains("io.modelcontextprotocol/tasks", server.Client.ServerCapabilities.Extensions!.Keys);
        Assert.Equal(new TestCounts(1, 1, 0, 0), Structured<TestRunResult>(result).Tests);
    }
}

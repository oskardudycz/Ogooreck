using System.Diagnostics;
using System.IO.Pipelines;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;
using static Ogooreck.Mcp.Tests.Fixtures.Sources;

namespace Ogooreck.Mcp.Tests.Fixtures;

public sealed class McpServer: IAsyncLifetime
{
    private static readonly ActivitySource Calls = new("Ogooreck.Mcp.Tests");

    private readonly DirectoryInfo files = Directory.CreateTempSubdirectory("ogooreck-mcp-tests-");
    private readonly IHost? inProcess;
    private readonly Func<Task>? closePipes;
    private (string Key, TestRunResult Result)? lastRun;
    private IList<McpClientTool>? tools;

    public McpServer()
    {
    }

    private McpServer(IHost inProcess, Func<Task> closePipes, McpClient client)
    {
        this.inProcess = inProcess;
        this.closePipes = closePipes;
        Client = client;
    }

    public Dictionary<string, string?> Environment { get; init; } = [];

    public McpClient Client { get; private set; } = null!;

    public string FileIn(string name) => Path.Combine(files.FullName, name);

    public async ValueTask InitializeAsync() =>
        Client = await McpClient.CreateAsync(new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "ogooreck",
            Command = "dotnet",
            Arguments = [Server],
            WorkingDirectory = SourceDirectory,
            EnvironmentVariables = Environment
        }), cancellationToken: TestContext.Current.CancellationToken);

    public static async Task<McpServer> StartInProcess(TimeProvider clock, Uri? forwardTo = null)
    {
        var ct = TestContext.Current.CancellationToken;
        var clientToServer = new Pipe();
        var serverToClient = new Pipe();
        var host = McpHost.Build(clock, forwardTo,
            mcp => mcp.WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream()));
        await host.StartAsync(ct);
        var client = await McpClient.CreateAsync(
            new StreamClientTransport(clientToServer.Writer.AsStream(), serverToClient.Reader.AsStream()),
            cancellationToken: ct);
        return new McpServer(host, async () =>
        {
            await clientToServer.Writer.CompleteAsync();
            await serverToClient.Writer.CompleteAsync();
        }, client);
    }

    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync();
        if (closePipes is not null)
            await closePipes();
        if (inProcess is not null)
        {
            await inProcess.StopAsync();
            inProcess.Dispose();
        }
        files.Delete(true);
    }

    public async Task<CallToolResult> Call(string tool, Dictionary<string, object?> arguments)
    {
        var ct = TestContext.Current.CancellationToken;
        if (tool is "ogooreck_test_run" or "ogooreck_import_spans")
            lastRun = null;
        using var call = Calls.StartActivity($"call {tool}");
        call?.SetTag("test.case.name", TestContext.Current.Test?.TestDisplayName);
        await using var project = tool == "ogooreck_test_run"
            ? await ProjectLock.AcquireForTestRun(arguments, ct)
            : null;
        var result = await Client.CallToolAsync(tool, arguments, cancellationToken: ct);
        if (result.StructuredContent is { } content)
            OutputSchema.AssertHasEveryRequiredProperty(await OutputSchemaOf(tool, ct), content, tool);
        return result;
    }

    public async Task<TestRunResult> TestRun(string project, string[]? arguments = null, int? repeat = null, double? repeatFor = null,
        string? repeatUntil = null, double? hangTimeout = null, bool build = false, CoverageScope? coverage = null)
    {
        var resolvedProject = inProcess is not null && !Path.IsPathRooted(project)
            ? Path.Combine(SourceDirectory, project)
            : project;
        string[] configured = ["--configuration", Configuration, .. arguments ?? []];
        var withBuild = build ? configured : ["--no-build", .. configured];
        var toolArguments = new Dictionary<string, object?>
        {
            ["project"] = resolvedProject,
            ["arguments"] = withBuild,
            ["repeat"] = repeat,
            ["repeatFor"] = repeatFor,
            ["repeatUntil"] = repeatUntil,
            ["hangTimeout"] = hangTimeout,
            ["coverage"] = coverage?.Library,
            ["coverageFiles"] = coverage?.Files,
            ["coverageTop"] = coverage?.Top ?? 25,
            ["coverageSort"] = coverage?.Sort ?? "uncovered"
        };
        var key = JsonSerializer.Serialize(toolArguments);
        if (!build && lastRun?.Key == key)
            return lastRun.Value.Result;

        var result = await Call("ogooreck_test_run", toolArguments);
        Assert.True(result.IsError is null or false, ToolResults.Text(result));
        var run = ToolResults.Structured<TestRunResult>(result);
        lastRun = (key, run);
        return run;
    }

    public async Task<CollectedSpan[]> TestRunSpans()
    {
        var file = FileIn($"spans-{Guid.NewGuid():N}.json");
        var result = await Call("ogooreck_export_spans", new() { ["path"] = file });
        Assert.Contains(file, ToolResults.Text(result));
        return JsonSerializer.Deserialize<CollectedSpan[]>(
            await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken),
            JsonSerializerOptions.Web)!;
    }

    private async Task<JsonElement> OutputSchemaOf(string tool, CancellationToken ct)
    {
        tools ??= await Client.ListToolsAsync(cancellationToken: ct);
        return tools.Single(listed => listed.Name == tool).ProtocolTool.OutputSchema!.Value;
    }
}

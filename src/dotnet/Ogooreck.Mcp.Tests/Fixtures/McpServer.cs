using System.Diagnostics;
using System.Text.Json;
using System.Xml.Linq;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;
using static Ogooreck.Mcp.Tests.Fixtures.Sources;

namespace Ogooreck.Mcp.Tests.Fixtures;

public sealed class McpServer: IAsyncLifetime
{
    private static readonly ActivitySource Calls = new("Ogooreck.Mcp.Tests");

    public Dictionary<string, string?> Environment { get; init; } = [];

    private readonly DirectoryInfo files = Directory.CreateTempSubdirectory("ogooreck-mcp-tests-");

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

    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync();
        files.Delete(true);
    }

    private (string Key, TestRunResult Result)? lastRun;

    private IList<McpClientTool>? tools;

    public async Task<CallToolResult> Call(string tool, Dictionary<string, object?> arguments)
    {
        if (tool is "ogooreck_test_run" or "ogooreck_import_spans")
            lastRun = null;
        using var call = Calls.StartActivity($"call {tool}");
        call?.SetTag("test.case.name", TestContext.Current.Test?.TestDisplayName);
        await using var project = tool == "ogooreck_test_run" ? await ProjectFiles(arguments) : null;
        var result = await Client.CallToolAsync(tool, arguments, cancellationToken: TestContext.Current.CancellationToken);
        if (result.StructuredContent is { } content)
            AssertHasEveryRequiredProperty(await OutputSchemaOf(tool), content, tool);
        return result;
    }

    internal static Task<IAsyncDisposable> LockProject(string project, bool rewritesFiles = false) =>
        LockProjectFiles(project, rewritesFiles);

    private static Task<IAsyncDisposable> ProjectFiles(Dictionary<string, object?> run)
    {
        var arguments = run.GetValueOrDefault("arguments") as string[] ?? [];
        var rewritesFiles = (run.GetValueOrDefault("coverage") is not null || arguments.Contains("--coverlet") || !arguments.Contains("--no-build"))
                            && !arguments.Contains("--artifacts-path");
        return LockProjectFiles($"{run["project"]}", rewritesFiles);
    }

    private static async Task<IAsyncDisposable> LockProjectFiles(string project, bool rewritesFiles)
    {
        using var waiting = Calls.StartActivity($"wait for the files of {ProjectName(project)}");
        waiting?.SetTag("ogooreck.mcp.tests.exclusive", rewritesFiles);
        var locks = new List<FileStream>();
        foreach (var name in ProjectNames(project).Order(StringComparer.Ordinal))
            locks.Add(await Locked(name, rewritesFiles));
        return new ProjectLocks(locks);
    }

    private static async Task<FileStream> Locked(string project, bool exclusive)
    {
        var path = Path.Combine(Path.GetTempPath(), $"ogooreck-mcp-tests-{project}.lock");
        while (true)
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite,
                    exclusive ? FileShare.None : FileShare.ReadWrite);
            }
            catch (IOException)
            {
                await Task.Delay(100, TestContext.Current.CancellationToken);
            }
    }

    private static string[] ProjectNames(string project) =>
        Path.GetExtension(project) == ".slnx" && File.Exists(Path.Combine(SourceDirectory, project))
            ? XDocument.Load(Path.Combine(SourceDirectory, project)).Descendants("Project")
                .Select(listed => ProjectName((string)listed.Attribute("Path")!)).ToArray()
            : [ProjectName(project)];

    private static string ProjectName(string project)
    {
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(project));
        return Path.GetExtension(name) is ".slnx" or ".sln" or ".csproj" or ".fsproj" ? Path.GetFileNameWithoutExtension(name) : name;
    }

    private sealed class ProjectLocks(List<FileStream> files): IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            foreach (var file in files)
                await file.DisposeAsync();
        }
    }

    private async Task<JsonElement> OutputSchemaOf(string tool)
    {
        tools ??= await Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);
        return tools.Single(listed => listed.Name == tool).ProtocolTool.OutputSchema!.Value;
    }

    private static void AssertHasEveryRequiredProperty(JsonElement schema, JsonElement value, string path)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            if (schema.TryGetProperty("required", out var required))
                foreach (var name in required.EnumerateArray().Select(name => name.GetString()!))
                    Assert.True(value.TryGetProperty(name, out _), $"{path} has no {name}, which its output schema requires.");
            if (schema.TryGetProperty("properties", out var properties))
                foreach (var property in properties.EnumerateObject())
                    if (value.TryGetProperty(property.Name, out var child))
                        AssertHasEveryRequiredProperty(property.Value, child, $"{path}.{property.Name}");
        }

        if (value.ValueKind == JsonValueKind.Array && schema.TryGetProperty("items", out var items))
            foreach (var item in value.EnumerateArray())
                AssertHasEveryRequiredProperty(items, item, $"{path}[]");
    }

    public async Task<TestRunResult> TestRun(string project, string[]? arguments = null, int? repeat = null, double? repeatFor = null, string? repeatUntil = null, double? hangTimeout = null,
        bool build = false, string? coverage = null, string? coverageFiles = null, int coverageTop = 25, string coverageSort = "uncovered")
    {
        string[] configured = ["--configuration", Configuration, .. arguments ?? []];
        var withBuild = build ? configured : ["--no-build", .. configured];
        var key = string.Join(' ', [project, .. withBuild, $"repeat={repeat}", $"repeatFor={repeatFor}", $"repeatUntil={repeatUntil}", $"hangTimeout={hangTimeout}", $"coverage={coverage}", $"coverageFiles={coverageFiles}", $"coverageTop={coverageTop}", $"coverageSort={coverageSort}"]);
        if (!build && lastRun?.Key == key)
            return lastRun.Value.Result;

        var result = await Call("ogooreck_test_run",
            new() { ["project"] = project, ["arguments"] = withBuild, ["repeat"] = repeat, ["repeatFor"] = repeatFor, ["repeatUntil"] = repeatUntil, ["hangTimeout"] = hangTimeout, ["coverage"] = coverage, ["coverageFiles"] = coverageFiles, ["coverageTop"] = coverageTop, ["coverageSort"] = coverageSort });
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
        return JsonSerializer.Deserialize<CollectedSpan[]>(await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken),
            JsonSerializerOptions.Web)!;
    }
}

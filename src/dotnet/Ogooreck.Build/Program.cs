using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using ModelContextProtocol.Client;
using static Bullseye.Targets;
using static SimpleExec.Command;

var frameworkOption = Array.IndexOf(args, "--framework");
var framework = frameworkOption < 0 ? "net11.0" : args[frameworkOption + 1];
var noBuild = args.Contains("--no-build");
var options = frameworkOption < 0 ? args : [.. args[..frameworkOption], .. args[(frameworkOption + 2)..]];
var targets = options.Where(option => option != "--no-build").ToArray();
const string configuration = "Release";
const string resultsDirectory = "results";

Target("default", dependsOn: ["compile"]);

Target("clean", () =>
    EnsureDirectoriesDeleted("results", "artifacts"));

Target("compile", dependsOn: ["clean", "docs"], () =>
    Run("dotnet", $"build Ogooreck.slnx --configuration {configuration}"));

Target("run-tests", dependsOn: ["clean", "docs"], () => RunTests(framework, noBuild));

Target("verify-format", dependsOn: ["restore-tools"], () =>
{
    Run("dotnet", "format Ogooreck.slnx --verify-no-changes");
    Run("dotnet", "fantomas --check .");
});

Target("fix", dependsOn: ["restore-tools"], () =>
{
    Run("dotnet", "format Ogooreck.slnx");
    Run("dotnet", "fantomas .");
});

Target("agent-check", dependsOn: ["fix"], () =>
    Run("dotnet", "build Ogooreck.slnx"));

Target("test", dependsOn: ["verify-format", "run-tests"]);

Target("pack", dependsOn: ["compile"], forEach: ["./Ogooreck", "./Ogooreck.Wolverine", "./Ogooreck.Marten", "./Ogooreck.Kafka", "./Ogooreck.RabbitMQ", "./Ogooreck.Mcp"], project =>
    Run("dotnet", $"pack {project} -o ./artifacts --configuration Release"));

Target("test-skill", dependsOn: ["pack", "restore-tools"], TestSkill);

Target("restore-tools", () => Run("dotnet", "tool restore"));

Target("docs", dependsOn: ["restore-tools"], () =>
{
    Run("dotnet", "tool run mdsnippets ../..");
    Run("dotnet", "tool run mdsnippets .");
});

await RunTargetsAndExitAsync(targets);

static async Task TestSkill()
{
    const string skill = "ogooreck-tests";
    var package = Directory.GetFiles("artifacts", "Ogooreck.*.nupkg")
        .Single(file => Regex.IsMatch(Path.GetFileName(file), @"^Ogooreck\.\d"));
    var version = Path.GetFileNameWithoutExtension(package)["Ogooreck.".Length..];
    var consumer = Directory.CreateTempSubdirectory("ogooreck-skill-").FullName;
    try
    {
        File.WriteAllText(Path.Combine(consumer, "nuget.config"), $"""
            <configuration>
              <packageSources>
                <clear />
                <add key="artifacts" value="{Path.GetFullPath("artifacts")}" />
                <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
              </packageSources>
              <packageSourceMapping>
                <packageSource key="artifacts"><package pattern="Ogooreck" /></packageSource>
                <packageSource key="nuget.org"><package pattern="*" /></packageSource>
              </packageSourceMapping>
            </configuration>
            """);
        File.WriteAllText(Path.Combine(consumer, "Consumer.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
              <ItemGroup><PackageReference Include="Ogooreck" Version="{version}" /></ItemGroup>
            </Project>
            """);
        void OwnPackages(IDictionary<string, string?> environment) =>
            environment["NUGET_PACKAGES"] = Path.Combine(consumer, "packages");
        var skills = Path.Combine(consumer, ".agents", "skills");
        var options = $"--source {consumer} --destination {skills}";

        Run("dotnet", "restore", consumer, configureEnvironment: OwnPackages);
        Run("dotnet", $"dotnet-package-skills install {options}", configureEnvironment: OwnPackages);
        var (listed, _) = await ReadAsync("dotnet", $"dotnet-package-skills list {options}", configureEnvironment: OwnPackages);

        using var archive = ZipFile.OpenRead(package);
        using var reader = new StreamReader(archive.GetEntry($"skills/{skill}/SKILL.md")!.Open());
        var packed = await reader.ReadToEndAsync();
        string[] markers = ["<!-- snippet:", "<!-- endSnippet", "<a id='snippet-", "<sup><a href="];

        if (File.ReadAllText(Path.Combine(skills, skill, "SKILL.md")) != packed)
            throw new InvalidOperationException($"dotnet-package-skills install did not copy the {skill} skill of the Ogooreck package.");
        if (packed.Split('\n').Any(line => markers.Any(line.StartsWith)))
            throw new InvalidOperationException($"The packed {skill} skill still has MarkdownSnippets markers.");
        if (!listed.Contains($"{skill} (Ogooreck {version})"))
            throw new InvalidOperationException($"dotnet-package-skills list does not show the {skill} skill:\n{listed}");
    }
    finally
    {
        Directory.Delete(consumer, true);
    }
}

static async Task RunTests(string framework, bool noBuild)
{
    var server = Directory.CreateTempSubdirectory("ogooreck-mcp-");
    try
    {
        await RunTestsThroughMcp(framework, noBuild, server);
    }
    finally
    {
        server.Delete(true);
    }
}

static async Task RunTestsThroughMcp(string framework, bool noBuild, DirectoryInfo server)
{
    Run("dotnet", $"build Ogooreck.Mcp --configuration {configuration} --framework net10.0 --output {server.FullName}");
    Console.WriteLine(noBuild
        ? "Running the tests through the Ogooreck MCP server's ogooreck_test_run, without building them (--no-build)"
        : "Running the tests through the Ogooreck MCP server's ogooreck_test_run, which builds them first");
    await using var mcp = await McpClient.CreateAsync(new StdioClientTransport(new StdioClientTransportOptions
    {
        Name = "ogooreck",
        Command = "dotnet",
        Arguments = [Path.Combine(server.FullName, "Ogooreck.Mcp.dll")],
        StandardErrorLines = Console.Error.WriteLine
    }));
    var called = await mcp.CallToolAsync("ogooreck_test_run", new Dictionary<string, object?>
    {
        ["project"] = "Ogooreck.slnx",
        ["arguments"] = (string[])
        [
            .. noBuild ? ["--no-build"] : Array.Empty<string>(),
            "--configuration", configuration, "--framework", framework, "--coverlet",
            "--hangdump", "--hangdump-timeout", "5m", "--max-parallel-test-modules", "4"
        ],
        ["coverageTop"] = int.MaxValue
    });
    if (called.IsError is true || called.StructuredContent is not { } content)
        throw new InvalidOperationException($"ogooreck_test_run failed: {string.Join('\n', called.Content.OfType<ModelContextProtocol.Protocol.TextContentBlock>().Select(text => text.Text))}");

    var run = content.Deserialize<TestRun>(JsonSerializerOptions.Web)!;
    Directory.CreateDirectory(resultsDirectory);
    File.Copy(run.SpansFile, Path.Combine(resultsDirectory, "spans.json"), overwrite: true);
    var reports = Path.Combine(resultsDirectory, "test-results");
    if (Directory.Exists(reports))
        Directory.Delete(reports, recursive: true);
    foreach (var file in Directory.EnumerateFiles(run.ResultsDirectory, "*", SearchOption.AllDirectories))
    {
        var copy = Path.Combine(reports, Path.GetRelativePath(run.ResultsDirectory, file));
        Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
        File.Copy(file, copy);
    }
    Console.WriteLine($"{run.Status}: {run.Tests.Passed} passed, {run.Tests.Failed} failed, {run.Tests.Skipped} skipped of {run.Tests.Total} in {run.Seconds:F0} s");
    Console.WriteLine($"The {run.Spans} spans of the run are in {Path.GetFullPath(Path.Combine(resultsDirectory, "spans.json"))}: read them with the MCP server's ogooreck_import_spans.");
    Console.WriteLine($"The TRX and coverage reports of the run are in {Path.GetFullPath(reports)}.");
    foreach (var error in run.BuildErrors)
        Console.WriteLine($"  build error {error.Code} at {error.Location}: {error.Message}");
    foreach (var test in run.FailedTests)
    {
        Console.WriteLine($"  failed: {test.Name}\n    {test.Message}");
        foreach (var same in test.FailedTheSameWay)
            Console.WriteLine($"    the same way: {same}");
        foreach (var failed in test.Runs)
            Console.WriteLine($"    run at {failed.Location}, span id {failed.SpanId}");
    }
    foreach (var error in run.RunErrors.Concat(run.OutputTail))
        Console.WriteLine($"  {error}");
    foreach (var test in run.RunningWhenAborted)
        Console.WriteLine($"  running when aborted: {test}");
    if (run.Status != "passed")
        throw new InvalidOperationException($"The tests {run.Status}.");

    string[] libraries = ["Ogooreck", "Ogooreck.Wolverine", "Ogooreck.Marten", "Ogooreck.Kafka", "Ogooreck.RabbitMQ", "Ogooreck.Mcp"];
    var notCovered = libraries.Where(library => !IsFullyCovered(library, run.Coverage)).ToArray();
    if (notCovered.Length > 0)
        throw new InvalidOperationException($"{string.Join(", ", notCovered)} need 100% line and branch coverage from their own test projects. Remove branches no public call can reach, and cover the rest through the public API.");
}

static bool IsFullyCovered(string library, Coverage[] reports)
{
    if (reports.SingleOrDefault(report => report.Library == library) is not { } coverage)
    {
        Console.WriteLine($"{library} coverage: no test loaded it");
        return false;
    }

    Console.WriteLine($"{library} coverage: lines {coverage.Lines.Covered}/{coverage.Lines.Valid}, branches {coverage.Branches.Covered}/{coverage.Branches.Valid}");
    foreach (var lines in coverage.UncoveredLines)
        Console.WriteLine($"  not covered: {lines}");
    foreach (var branches in coverage.PartlyCoveredBranches)
        Console.WriteLine($"  partly covered branches: {branches}");
    return coverage.Lines.Valid > 0 && coverage.Lines.Covered == coverage.Lines.Valid && coverage.Branches.Covered == coverage.Branches.Valid;
}

static void EnsureDirectoriesDeleted(params string[] paths)
{
    foreach (var path in paths)
    {
        if (!Directory.Exists(path))
            continue;
        var dir = new DirectoryInfo(path);
        DeleteDirectory(dir);
    }
}

static void DeleteDirectory(DirectoryInfo baseDir)
{
    baseDir.Attributes = FileAttributes.Normal;
    foreach (var childDir in baseDir.GetDirectories())
        DeleteDirectory(childDir);

    foreach (var file in baseDir.GetFiles())
        file.IsReadOnly = false;

    baseDir.Delete(true);
}

internal sealed record TestRun(string Status, double Seconds, TestCounts Tests, FailedTest[] FailedTests, BuildError[] BuildErrors, string[] RunErrors,
    int Spans, string SpansFile, string[] OutputTail, string[] RunningWhenAborted, Coverage[] Coverage, string ResultsDirectory);

internal sealed record TestCounts(int Total, int Passed, int Failed, int Skipped);

internal sealed record FailedTest(string Name, string? Message, FailedRun[] Runs, string[] FailedTheSameWay);

internal sealed record FailedRun(string Location, string SpanId);

internal sealed record BuildError(string Location, string Code, string Message);

internal sealed record Coverage(string Library, CoverageCounts Lines, CoverageCounts Branches, string[] UncoveredLines, string[] PartlyCoveredBranches);

internal sealed record CoverageCounts(int Covered, int Valid);

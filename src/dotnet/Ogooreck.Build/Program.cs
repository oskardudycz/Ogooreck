using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using static Bullseye.Targets;
using static SimpleExec.Command;

var frameworkOption = Array.IndexOf(args, "--framework");
var framework = frameworkOption < 0 ? "net11.0" : args[frameworkOption + 1];
var targets = frameworkOption < 0 ? args : [.. args[..frameworkOption], .. args[(frameworkOption + 2)..]];
const string configuration = "Release";
const string resultsDirectory = "results";

Target("default", dependsOn: ["compile"]);

Target("clean", () =>
    EnsureDirectoriesDeleted("results", "artifacts"));

Target("compile", dependsOn: ["clean", "docs"], () =>
    Run("dotnet", $"build Ogooreck.slnx --configuration {configuration}"));

Target("run-tests", dependsOn: ["compile"], () =>
    Run("dotnet",
        $"test --solution Ogooreck.slnx --no-build --configuration {configuration} --framework {framework}" +
        $" --results-directory {resultsDirectory} --report-trx --coverlet --hangdump --hangdump-timeout 5m --max-parallel-test-modules 4"));

Target("verify-format", dependsOn: ["restore-tools"], () =>
{
    Run("dotnet", "format Ogooreck.slnx --verify-no-changes");
    Run("dotnet", "fantomas --check .");
});

Target("check-coverage", dependsOn: ["run-tests"], CheckCoverage);

Target("test", dependsOn: ["verify-format", "check-coverage"]);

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
    const string skill = "ogooreck-api-tests";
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

static void CheckCoverage()
{
    var reports = Directory.GetFiles(resultsDirectory, "coverage.*.json")
        .Select(report => JsonNode.Parse(File.ReadAllText(report))!.AsObject())
        .ToArray();
    string[] libraries = ["Ogooreck", "Ogooreck.Wolverine", "Ogooreck.Marten", "Ogooreck.Kafka", "Ogooreck.RabbitMQ", "Ogooreck.Mcp"];
    var notCovered = libraries.Where(library => !IsFullyCovered(library, reports)).ToArray();

    if (notCovered.Length > 0)
        throw new InvalidOperationException($"{string.Join(", ", notCovered)} need 100% line and branch coverage from their own test projects. Remove branches no public call can reach, and cover the rest through the public API.");
}

static bool IsFullyCovered(string library, JsonObject[] reports)
{
    var methods = reports
        .SelectMany(report => report.Where(module => module.Key == $"{library}.dll"))
        .SelectMany(module => module.Value!.AsObject())
        .SelectMany(file => file.Value!.AsObject()
            .SelectMany(type => type.Value!.AsObject())
            .Select(method => (File: file.Key, Method: method.Value!.AsObject())))
        .ToArray();
    var lines = methods
        .SelectMany(entry => entry.Method["Lines"]!.AsObject()
            .Select(line => (Location: $"{entry.File}:{line.Key}", Hits: (int)line.Value!)))
        .GroupBy(line => line.Location, line => line.Hits)
        .ToDictionary(line => line.Key, line => line.Sum());
    var branches = methods
        .SelectMany(entry => entry.Method["Branches"]!.AsArray()
            .Select(branch => (Location: $"{entry.File}:{branch!["Line"]}",
                Key: $"{entry.File}:{branch["Line"]}:{branch["Offset"]}:{branch["EndOffset"]}:{branch["Path"]}:{branch["Ordinal"]}",
                Hits: (int)branch["Hits"]!)))
        .GroupBy(branch => (branch.Location, branch.Key), branch => branch.Hits)
        .Select(branch => (branch.Key.Location, Hits: branch.Sum()))
        .ToArray();

    var coveredBranches = branches.Count(branch => branch.Hits > 0);
    Console.WriteLine($"{library} coverage: lines {lines.Count(line => line.Value > 0)}/{lines.Count}, branches {coveredBranches}/{branches.Length}");

    var gaps = lines.Where(line => line.Value == 0).Select(line => line.Key)
        .Concat(branches.Where(branch => branch.Hits == 0).Select(branch => branch.Location))
        .Distinct()
        .Order();
    foreach (var gap in gaps)
        Console.WriteLine($"  not fully covered: {gap}");

    return lines.Count > 0 && lines.All(line => line.Value > 0) && coveredBranches == branches.Length;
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

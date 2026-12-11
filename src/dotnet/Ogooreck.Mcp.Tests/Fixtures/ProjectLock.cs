using System.Diagnostics;
using System.Xml.Linq;
using static Ogooreck.Mcp.Tests.Fixtures.Sources;

namespace Ogooreck.Mcp.Tests.Fixtures;

internal sealed class ProjectLock(List<FileStream> files): IAsyncDisposable
{
    private static readonly ActivitySource Activity = new("Ogooreck.Mcp.Tests");
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(100);

    public static Task<ProjectLock> AcquireForTestRun(Dictionary<string, object?> arguments, CancellationToken ct)
    {
        var runArguments = arguments.GetValueOrDefault("arguments") as string[] ?? [];
        var rewritesFiles = (arguments.GetValueOrDefault("coverage") is not null
                             || runArguments.Contains("--coverlet")
                             || !runArguments.Contains("--no-build"))
                            && !runArguments.Contains("--artifacts-path");
        return Acquire($"{arguments["project"]}", rewritesFiles, ct);
    }

    public static async Task<ProjectLock> Acquire(string project, bool exclusive, CancellationToken ct)
    {
        using var waiting = Activity.StartActivity($"wait for the files of {ProjectName(project)}");
        waiting?.SetTag("ogooreck.mcp.tests.exclusive", exclusive);
        var locks = new List<FileStream>();
        foreach (var name in ProjectNames(project).Order(StringComparer.Ordinal))
            locks.Add(await LockFile(name, exclusive, ct));
        return new ProjectLock(locks);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var file in files)
            await file.DisposeAsync();
    }

    private static async Task<FileStream> LockFile(string project, bool exclusive, CancellationToken ct)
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
                await Task.Delay(RetryDelay, ct);
            }
    }

    private static string[] ProjectNames(string project)
    {
        var solution = Path.IsPathRooted(project) ? project : Path.Combine(SourceDirectory, project);
        return Path.GetExtension(project) == ".slnx" && File.Exists(solution)
            ? XDocument.Load(solution).Descendants("Project")
                .Select(listed => ProjectName((string)listed.Attribute("Path")!)).ToArray()
            : [ProjectName(project)];
    }

    private static string ProjectName(string project)
    {
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(project));
        return Path.GetExtension(name) is ".slnx" or ".sln" or ".csproj" or ".fsproj"
            ? Path.GetFileNameWithoutExtension(name)
            : name;
    }
}

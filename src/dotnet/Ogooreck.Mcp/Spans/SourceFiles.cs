namespace Ogooreck.Mcp;

public sealed class SourceFiles
{
    private const string DeterministicRoot = "/_/";

    public string Root { get; private set; } = Directory.GetCurrentDirectory();

    public void RootAt(string project) => Root = RepositoryOf(project);

    private static string RepositoryOf(string project)
    {
        var directory = new DirectoryInfo(project);
        if (!directory.Exists)
            directory = directory.Parent!;
        for (var candidate = directory; candidate is not null; candidate = candidate.Parent)
            if (IsRepository(candidate))
                return candidate.FullName;
        return directory.FullName;
    }

    private static bool IsRepository(DirectoryInfo directory)
    {
        var git = Path.Combine(directory.FullName, ".git");
        return File.Exists(git) || File.Exists(Path.Combine(git, "HEAD"));
    }

    public string Location(CollectedSpan span) =>
        $"{Relative(span.Attribute("code.file.path")!)}:{span.Attribute("code.line.number")}";

    public string Relative(string path) =>
        Path.GetRelativePath(Root, path.StartsWith(DeterministicRoot, StringComparison.Ordinal)
            ? Path.Combine(Root, path[DeterministicRoot.Length..])
            : path).Replace(Path.DirectorySeparatorChar, '/');
}

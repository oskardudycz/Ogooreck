using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Ogooreck.Mcp;

internal static class CoverageReports
{
    private static readonly string[] BranchKeyFields = ["Offset", "EndOffset", "Path", "Ordinal"];

    public static Coverage[] Read(string results, string? library, string? files, int top, CoverageSort sort, SourceFiles sources)
    {
        var modules = Directory.EnumerateFiles(results, "*coverage*.json", SearchOption.AllDirectories)
            .SelectMany(report => JsonNode.Parse(File.ReadAllText(report))!.AsObject())
            .ToLookup(module => Path.GetFileNameWithoutExtension(module.Key), module => module.Value!.AsObject());
        var libraries = library is null
            ? modules.Select(module => module.Key).Order(StringComparer.Ordinal).ToArray()
            : [library];
        return libraries.Select(name => Summarize(name, modules[name], files, top, sort, sources)).ToArray();
    }

    private static Coverage Summarize(string library, IEnumerable<JsonObject> modules, string? files, int top,
        CoverageSort sort, SourceFiles sources)
    {
        var methods = ReadMethods(modules, files, sources);
        var hits = CountLineHits(methods);
        var branches = CountBranches(methods);
        var lines = hits.Keys.Union(branches.Keys)
            .Select(line => new CoveredLine(line.File, line.Number, hits.GetValueOrDefault(line) > 0,
                branches.GetValueOrDefault(line, new CoverageCounts(0, 0))))
            .OrderBy(line => line.File, StringComparer.Ordinal).ThenBy(line => line.Number)
            .ToArray();

        var uncovered = lines.Where(line => !line.Hit).GroupBy(line => line.File).ToArray();
        var partlyCovered = lines.Where(line => line.Branches.Covered < line.Branches.Valid).GroupBy(line => line.File).ToArray();
        return new Coverage(library,
            new CoverageCounts(lines.Count(line => line.Hit), lines.Length),
            new CoverageCounts(lines.Sum(line => line.Branches.Covered), lines.Sum(line => line.Branches.Valid)),
            Listed(uncovered, top, sort, file => $"{file.Key}: {string.Join(", ", Ranges(file))}"),
            uncovered.Length,
            Listed(partlyCovered, top, sort, file => $"{file.Key}: {string.Join(", ", file.Select(line => $"{line.Number} ({line.Branches.Covered}/{line.Branches.Valid})"))}"),
            partlyCovered.Length);
    }

    private static (string File, JsonNode Method)[] ReadMethods(IEnumerable<JsonObject> modules, string? files, SourceFiles sources) =>
        modules
            .SelectMany(module => module)
            .Select(file => (File: sources.Relative(file.Key), Classes: file.Value!.AsObject()))
            .Where(file => !file.File.Contains("/obj/", StringComparison.Ordinal))
            .Where(file => file.File.Contains(files ?? "", StringComparison.Ordinal))
            .SelectMany(file => file.Classes.SelectMany(type => type.Value!.AsObject())
                .Select(method => (file.File, Method: method.Value!)))
            .ToArray();

    private static Dictionary<(string File, int Number), int> CountLineHits((string File, JsonNode Method)[] methods) =>
        methods
            .SelectMany(method => method.Method["Lines"]!.AsObject()
                .Select(line => (method.File, Number: int.Parse(line.Key, CultureInfo.InvariantCulture), Hits: line.Value!.GetValue<int>())))
            .GroupBy(line => (line.File, line.Number), line => line.Hits)
            .ToDictionary(line => line.Key, line => line.Sum());

    private static Dictionary<(string File, int Number), CoverageCounts> CountBranches((string File, JsonNode Method)[] methods) =>
        methods
            .SelectMany(method => method.Method["Branches"]!.AsArray().Select(branch => (method.File, Branch: branch!)))
            .GroupBy(branch => (branch.File, Number: branch.Branch["Line"]!.GetValue<int>(),
                Key: string.Join(':', BranchKeyFields.Select(key => branch.Branch[key]!.GetValue<int>()))),
                branch => branch.Branch["Hits"]!.GetValue<int>())
            .GroupBy(branch => (branch.Key.File, branch.Key.Number), branch => branch.Sum() > 0)
            .ToDictionary(line => line.Key, line => new CoverageCounts(line.Count(covered => covered), line.Count()));

    private static string[] Listed(IGrouping<string, CoveredLine>[] files, int top, CoverageSort sort,
        Func<IGrouping<string, CoveredLine>, string> describe) =>
        files.OrderByDescending(file => sort == CoverageSort.Uncovered ? file.Count() : 0)
            .ThenBy(file => file.Key, StringComparer.Ordinal)
            .Take(top)
            .Select(describe)
            .ToArray();

    private static IEnumerable<string> Ranges(IEnumerable<CoveredLine> lines)
    {
        var ranges = new List<(int First, int Last)>();
        foreach (var line in lines)
            if (ranges.Count > 0 && ranges[^1].Last == line.Number - 1)
                ranges[^1] = ranges[^1] with { Last = line.Number };
            else
                ranges.Add((line.Number, line.Number));
        return ranges.Select(range => range.First == range.Last ? $"{range.First}" : $"{range.First}-{range.Last}");
    }

    private sealed record CoveredLine(string File, int Number, bool Hit, CoverageCounts Branches);
}

public sealed record Coverage(string Library, CoverageCounts Lines, CoverageCounts Branches, string[] UncoveredLines,
    int UncoveredFiles, string[] PartlyCoveredBranches, int PartlyCoveredFiles);

public sealed record CoverageCounts(int Covered, int Valid);

[JsonConverter(typeof(JsonStringEnumConverter<CoverageSort>))]
public enum CoverageSort
{
    Uncovered,
    File
}

using System.Text.RegularExpressions;

namespace Ogooreck.Mcp;

internal static partial class BuildDiagnostics
{
    public static BuildError[] Errors(string[] output, SourceFiles sources) =>
        DiagnosticsIn(output, "error", sources)
            .Distinct()
            .Select(item => new BuildError(item.Location, item.Code, item.Message))
            .ToArray();

    public static BuildWarning[] Warnings(string[] output, SourceFiles sources) =>
        DiagnosticsIn(output, "warning", sources)
            .Distinct()
            .GroupBy(item => item.Code)
            .Select(group =>
            {
                var first = group.First();
                return new BuildWarning(first.Location, group.Key, first.Message, group.Count());
            })
            .ToArray();

    private static IEnumerable<(string Location, string Code, string Message)> DiagnosticsIn(string[] output,
        string severity, SourceFiles sources) =>
        output.Select(line => DiagnosticLine().Match(line))
            .Where(match => match.Success && match.Groups["severity"].Value == severity)
            .Select(match => (
                $"{Path.GetRelativePath(sources.Root, match.Groups["file"].Value)}:{match.Groups["line"].Value}",
                match.Groups["code"].Value,
                match.Groups["message"].Value));

    [GeneratedRegex(@"^(?<file>[^(]+)\((?<line>\d+),\d+\): (?<severity>error|warning) (?<code>\w+): (?<message>.*?)(?: \[[^\]]+\])?$")]
    private static partial Regex DiagnosticLine();
}

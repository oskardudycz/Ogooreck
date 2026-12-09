using System.Globalization;
using System.Text.RegularExpressions;

namespace Ogooreck.Mcp;

internal static partial class DotnetTestOutput
{
    public const string LostDetails =
        "No TRX report option is offered by every test project of the run: --report-trx needs the Microsoft.Testing.Extensions.TrxReport package, and xUnit v3 offers --report-xunit-trx. So the results come from the dotnet test output: SlowestTests and the span of each test are missing, the passed and skipped tests are only counted, and each failed test has the name the test framework shows.";

    public static TestResults Read(string[] output)
    {
        var summary = output.SkipWhile(line => !line.StartsWith("Test run summary:", StringComparison.Ordinal))
            .Select(line => SummaryCount().Match(line)).Where(match => match.Success)
            .ToDictionary(match => match.Groups["name"].Value, match => int.Parse(match.Groups["count"].Value, CultureInfo.InvariantCulture));
        return new TestResults(
            new TestCounts(summary.GetValueOrDefault("total"), summary.GetValueOrDefault("succeeded"), summary.GetValueOrDefault("failed"),
                summary.GetValueOrDefault("skipped")),
            output.Select(line => RunningTests().Match(line)).Where(match => match.Success)
                .Select(match => match.Groups["framework"].Value).Distinct().Order().ToArray(),
            FailedTests(output).ToArray());
    }

    public static string[] FailuresOutsideTests(string[] output) =>
        FailedOutsideTest().Matches(string.Join('\n', [.. output, ""])).Select(failed => failed.Groups["message"].Value.TrimEnd())
            .Distinct().ToArray();

    private static IEnumerable<TrxResult> FailedTests(string[] output) =>
        FailedTest().Matches(string.Join('\n', [.. output, ""])).Select(failed => new TrxResult(failed.Groups["name"].Value,
            failed.Groups["framework"].Value, "Failed", failed.Groups["message"].Value.TrimEnd(), failed.Groups["stackTrace"].Value.TrimEnd(),
            default, TimeSpan.Zero));

    [GeneratedRegex(@"^(?<name>total|succeeded|failed|skipped): (?<count>\d+)$")]
    private static partial Regex SummaryCount();

    [GeneratedRegex(@"^Running tests from .+ \((?<framework>[^|()]+)\|[^)]*\)$")]
    private static partial Regex RunningTests();

    [GeneratedRegex(@"^failed (?<name>.+) \([^()\n]*\)\nfrom .+ \((?<framework>[^|()\n]+)\|[^)\n]*\)\n(?<message>(?:(?!at |--- |failed |.+ \[\+\d+/x\d+/\?\d+\]).+\n)*)(?<stackTrace>(?:(?:at |--- ).*\n)*)",
        RegexOptions.Multiline)]
    private static partial Regex FailedTest();

    [GeneratedRegex(@"^failed [^\n]+(?<! \(\d[^()\n]*\))\nfrom .+ \([^|()\n]+\|[^)\n]*\)\n(?<message>(?:(?!at |--- |failed |.+ \[\+\d+/x\d+/\?\d+\]).+\n)+)",
        RegexOptions.Multiline)]
    private static partial Regex FailedOutsideTest();
}

internal sealed record TestResults(TestCounts Counts, string[] Frameworks, TrxResult[] Tests);

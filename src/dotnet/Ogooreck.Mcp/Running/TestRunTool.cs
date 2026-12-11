using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ModelContextProtocol.Server;

namespace Ogooreck.Mcp;

[McpServerToolType]
public sealed partial class TestRunTool(CollectedSpans collected, SpanForwarding forwarding, SourceFiles sources, TimeProvider clock)
{
    private const int OutputTailLines = 30;
    private const int SlowestTestsShown = 10;

    [McpServerTool(Name = "ogooreck_test_run", Title = "Run tests", ReadOnly = false, Destructive = false, OpenWorld = false,
        UseStructuredContent = true)]
    [Description("""
        Runs the tests of a .NET test project and collects the spans of the tests, Ogooreck and the tested app.
        Returns the status ("passed", "failed", or "hung" when hangTimeout stopped it), test counts, target frameworks, slowest tests with SpanSeconds (the part covered by spans carrying test.case.name), build errors and warnings, errors outside tests in RunErrors, code coverage when asked, SpansFile and ResultsDirectory, and each failed test (grouping identical setup/external failures under FailedTheSameWay) with the file, line and span id of its Ogooreck runs.
        Runs VSTest projects in VSTest mode and Microsoft.Testing.Platform projects in Microsoft.Testing.Platform mode regardless of the repository's global.json, reading TRX reports (--logger trx, --report-trx, or --report-xunit-trx) or falling back to "dotnet test output" with LostDetails.
        Adds a span per test under the dotnet test span with test.case.name, test.framework and test.case.result.status so ogooreck_concurrent_spans and ogooreck_critical_path cover every test.
        Sets OTEL_EXPORTER_OTLP_ENDPOINT, which makes Ogooreck export spans and listen to every ActivitySource; if a test passes here and fails in CI, run plain dotnet test too.
        """)]
    public async Task<TestRunResult> TestRun(
        [Description("Path to the test project (.csproj or .fsproj) or its folder, or to a solution (.slnx or .sln), relative to the working directory. A solution runs in Microsoft.Testing.Platform mode (selected in global.json).")] string project,
        [Description("Extra arguments for dotnet test, for example [\"--framework\", \"net11.0\", \"--filter\", \"FullyQualifiedName~CartTests\"] (VSTest), [\"--filter-class\", \"*CartTests\"] (xUnit v3 MTP), or [\"--treenode-filter\", \"/*/*/CartTests/*\"] (TUnit/MSTest). Pass \"--no-build\" when unchanged.")] string[]? arguments = null,
        [Description("Maximum attempts: 1 by default, unlimited when repeatFor is set. Stops at the first failure or run error.")] int? repeat = null,
        [Description("Seconds to keep repeating while tests pass, for example 600. Stops at the first failure or once this time has passed.")] double? repeatFor = null,
        [Description("Case-insensitive regex matched against failed test name and message so repeated runs stop only on a matching failure.")] string? repeatUntil = null,
        [Description("Seconds without a new non-wait-state span after the first Ogooreck span before stopping the run as \"hung\", reporting RunningWhenAborted and NeverEnded (with WaitState). Set above the longest single step; pass runner hang options in arguments for tests without Ogooreck runs.")] double? hangTimeout = null,
        [Description("Assembly name to collect coverlet coverage for (e.g. \"Ogooreck\"), or omit and pass \"--coverlet\" in arguments on MTP to collect every library configured by testconfig.json. Pass [\"--configuration\", \"Release\"] to match Release coverage checks.")] string? coverage = null,
        [Description("Repository path substring filter for coverage files, for example \"src/dotnet/Ogooreck/API/Telemetry/\".")] string? coverageFiles = null,
        [Description("Maximum files listed in UncoveredLines and PartlyCoveredBranches.")] int coverageTop = 25,
        [Description("Order of listed coverage files: \"uncovered\" puts most uncovered first; \"file\" orders by path.")] CoverageSort coverageSort = CoverageSort.Uncovered,
        CancellationToken ct = default)
    {
        var path = Path.GetFullPath(project);
        sources.RootAt(path);
        using var activity = McpTracing.Source.StartActivity("test_run")!;
        activity.SetTag("ogooreck.mcp.project", path);
        activity.SetTag("ogooreck.mcp.arguments", arguments ?? []);

        var runs = repeat ?? (repeatFor is null ? 1 : int.MaxValue);
        var repeating = clock.GetTimestamp();
        var outliers = new DurationOutliers();
        for (var attempt = 1; ; attempt++)
        {
            var (result, ran) = await RunOnce(path, arguments ?? [], hangTimeout, coverage, coverageFiles, coverageTop, coverageSort, attempt, ct);
            outliers.Record(ran);
            if (!Stops(result, repeatUntil) && attempt < runs
                && (repeatFor is null || clock.GetElapsedTime(repeating) < TimeSpan.FromSeconds(repeatFor.Value)))
                continue;

            RecordOutcome(activity, result, attempt);
            return result with { DurationOutliers = outliers.Detect() };
        }
    }

    private async Task<(TestRunResult Result, TrxResult[] Ran)> RunOnce(string path, string[] arguments, double? hangTimeout, string? coverage,
        string? coverageFiles, int coverageTop, CoverageSort coverageSort, int attempt, CancellationToken ct)
    {
        var spans = new CollectedSpans();
        await using var receiver = SpanReceiver.Start(spans, forwarding.To);
        var results = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ogooreck-results", RunName()));
        var started = clock.GetTimestamp();
        var process = await new TestRunner(receiver, spans, clock).Run(path, arguments, results.FullName, hangTimeout, coverage, ct);
        var seconds = clock.GetElapsedTime(started).TotalSeconds;

        var trx = TrxResults.Read(results.FullName);
        var reported = ReadReportedResults(process, trx);
        var ran = AttachTestSpans(spans, trx, process.Span);
        var tree = new SpanTree(spans.All());
        var failedTests = GroupFailedTests(reported.Tests, tree);
        var buildErrors = BuildDiagnostics.Errors(process.Output, sources);
        var runErrors = ReadRunErrors(process, results.FullName, reported, buildErrors);

        var result = new TestRunResult
        {
            Status = StatusOf(process, failedTests, runErrors),
            ExitCode = process.ExitCode,
            Runner = process.Runner,
            ResultsFrom = process.ResultsFrom,
            LostDetails = process.ResultsFrom == TestRunner.DotnetTestOutput ? DotnetTestOutput.LostDetails : null,
            Seconds = seconds,
            Attempts = attempt,
            Tests = reported.Counts,
            Frameworks = reported.Frameworks,
            FailedTests = failedTests,
            SlowestTests = SlowestTests(ran, tree),
            DurationOutliers = [],
            BuildErrors = buildErrors,
            BuildWarnings = BuildDiagnostics.Warnings(process.Output, sources),
            RunErrors = runErrors,
            Spans = tree.Spans.Count,
            SpansFile = await JsonFiles.Write(SpansFile(), tree.Spans, ct),
            OutputTail = OutputTailOf(process, failedTests, buildErrors),
            RunningWhenAborted = tree.TestsRunningUnderSpansThatNeverEnded(),
            NeverEnded = NeverEndedSpans(tree),
            Coverage = CoverageReports.Read(results.FullName, coverage, coverageFiles, coverageTop, coverageSort, sources),
            ResultsDirectory = results.FullName
        };
        return (result, ran.Select(item => item.Test).ToArray());
    }

    private (TrxResult Test, CollectedSpan Span)[] AttachTestSpans(CollectedSpans spans, IReadOnlyList<TrxResult> trx, CollectedSpan dotnetTest)
    {
        var ran = trx.Where(test => !test.Skipped).Select(test => (Test: test, Span: SpanOf(test, dotnetTest))).ToArray();
        spans.Add(ran.Select(test => test.Span));
        collected.Replace(spans.All());
        return ran;
    }

    private FailedTest[] GroupFailedTests(TrxResult[] tests, SpanTree tree)
    {
        var failedRuns = tree.Runs.Where(run => run.Error is not null).ToLookup(SpanTree.TestOf);
        return tests.Where(test => test.Failed)
            .GroupBy(test => (test.Message, ThrownAt: ThrownAt(test)))
            .Select(sameFailure => (First: sameFailure.MinBy(test => test.Name, StringComparer.Ordinal)!,
                Names: sameFailure.Select(test => test.Name).Distinct().Order(StringComparer.Ordinal).ToArray()))
            .Select(sameFailure => new FailedTest(sameFailure.First.Name, sameFailure.First.Message, sameFailure.First.StackTrace,
                sameFailure.Names.SelectMany(name => failedRuns[name])
                    .Select(run => new FailedRun(sources.Location(run), run.Error!, run.SpanId)).ToArray(),
                sameFailure.Names[1..]))
            .ToArray();
    }

    private static TestResults ReadReportedResults(TestProcess process, IReadOnlyList<TrxResult> trx) =>
        process.ResultsFrom == TestRunner.DotnetTestOutput
            ? DotnetTestOutput.Read(process.Output)
            : new TestResults(
                new TestCounts(trx.Count, trx.Count(test => test.Passed), trx.Count(test => test.Failed), trx.Count(test => test.Skipped)),
                trx.Select(test => test.Framework).Distinct().Order().ToArray(),
                [.. trx]);

    private static string[] ReadRunErrors(TestProcess process, string resultsDirectory, TestResults reported, BuildError[] buildErrors) =>
        [
            .. TrxResults.RunErrors(resultsDirectory),
            .. DotnetTestOutput.FailuresOutsideTests(process.Output),
            .. reported.Counts.Total == 0 && !process.Hung && buildErrors.Length == 0 ? ["No test ran."] : Array.Empty<string>()
        ];

    private static string StatusOf(TestProcess process, FailedTest[] failedTests, string[] runErrors) =>
        process.Hung ? "hung"
        : process.ExitCode != 0 || failedTests.Length > 0 || runErrors.Length > 0 ? "failed"
        : "passed";

    private static SlowTest[] SlowestTests((TrxResult Test, CollectedSpan Span)[] ran, SpanTree tree) =>
        ran.OrderByDescending(test => test.Test.Duration)
            .Take(SlowestTestsShown)
            .Select(test => new SlowTest(test.Test.Name, test.Test.Framework, test.Test.Duration.TotalSeconds,
                tree.CoveredBySpansOf(test.Span).TotalSeconds))
            .ToArray();

    private static string[] OutputTailOf(TestProcess process, FailedTest[] failedTests, BuildError[] buildErrors) =>
        process.ExitCode != 0 && failedTests.Length == 0 && buildErrors.Length == 0
            ? process.Output.Where(line => line.Length > 0).TakeLast(OutputTailLines).ToArray()
            : [];

    private static NeverEndedSpan[] NeverEndedSpans(SpanTree tree) =>
        tree.OgooreckSpansUnderSpansThatNeverEnded()
            .Select(children => new NeverEndedSpan(children.First().TraceId, children.Key,
                children.Select(child => child.Name).ToArray(),
                children.LastOrDefault(child => child.Attributes.ContainsKey("ogooreck.wait.progress"))
                    ?.Attribute("ogooreck.wait.progress")))
            .ToArray();

    private static bool Stops(TestRunResult result, string? repeatUntil) =>
        result.FailedTests.Length == 0
            ? result.ExitCode != 0
            : repeatUntil is null || result.FailedTests.Any(test =>
                Regex.IsMatch($"{test.Name}\n{test.Message}", repeatUntil, RegexOptions.IgnoreCase));

    private static void RecordOutcome(Activity activity, TestRunResult result, int attempts)
    {
        activity.SetTag("process.exit.code", result.ExitCode);
        activity.SetTag("ogooreck.mcp.attempts", attempts);
        if (result.FailedTests.Length > 0 || result.ExitCode != 0)
            activity.SetStatus(ActivityStatusCode.Error,
                $"{result.FailedTests.Length} failed tests, exit code {result.ExitCode}");
    }

    private static string ThrownAt(TrxResult test)
    {
        var top = test.StackTrace.Split('\n').Select(line => line.Trim()).FirstOrDefault(line => line.StartsWith("at ", StringComparison.Ordinal));
        return top is null || top.StartsWith($"at {test.Name.Split('(')[0]}(", StringComparison.Ordinal) ? test.Name : top;
    }

    private string SpansFile() =>
        Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ogooreck-spans")).FullName, $"{RunName()}.json");

    private string RunName() => $"{clock.GetUtcNow():yyyyMMdd-HHmmss}-{Guid.NewGuid():N}";

    private static CollectedSpan SpanOf(TrxResult test, CollectedSpan dotnetTest) =>
        new("Ogooreck.Mcp", "", McpTracing.Source.Name, dotnetTest.TraceId, ActivitySpanId.CreateRandom().ToHexString(),
            dotnetTest.SpanId, test.Name, "internal", test.Start, test.Start + test.Duration,
            null,
            new Dictionary<string, JsonNode>
            {
                ["test.case.name"] = test.Name,
                ["test.framework"] = test.Framework,
                ["test.case.result.status"] = test.Passed ? "pass" : "fail"
            });
}

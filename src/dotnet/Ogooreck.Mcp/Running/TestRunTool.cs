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
    [Description("Runs the tests of a .NET test project and collects the spans of the tests, Ogooreck and the tested app. Returns the status, \"failed\" when a test failed, the run ended with an error or the runner reported an error outside the tests, such as a fixture whose cleanup threw after its tests passed, with the runner's text in RunErrors, or no test ran, with \"No test ran.\" in RunErrors, and \"hung\" when hangTimeout stopped it; the test counts, the slowest tests, each with SpanSeconds, the part of its time that the spans carrying its name in test.case.name cover, such as its Ogooreck runs, so the rest is time that no span explains, such as waiting for a lock or work without spans, which ogooreck_critical_path shows; the target frameworks the tests ran on, the JSON file in SpansFile that holds the spans of the run, for ogooreck_import_spans, the folder in ResultsDirectory that keeps the TRX and coverage reports of the run as the test frameworks and coverlet wrote them, to read what they reported, such as a failure without a stack trace or the lines a library's coverage missed, the code coverage of each library when asked, and each failed test with its message and the source location and span id of its Ogooreck runs, to pass to ogooreck_concurrent_spans. Tests that failed with the same message, thrown from the same place outside the tests themselves, such as all tests of an app that doesn't start, are listed once: under the first of them by name, with its stack trace, the others in FailedTheSameWay and the runs of all of them. Every project runs with dotnet test in the mode it needs, whatever the repository's global.json selects: a Microsoft.Testing.Platform project in the Microsoft.Testing.Platform mode, a VSTest project in the VSTest mode, chosen for this run only, without changing the repository's global.json. The results come from a TRX report, named in ResultsFrom: the VSTest TRX logger, or on Microsoft.Testing.Platform the TRX option that every test project of the run offers, --report-trx from the Microsoft.Testing.Extensions.TrxReport extension or --report-xunit-trx from xUnit v3, so no project needs an extra package. When no such option exists, ResultsFrom is \"dotnet test output\": the status, the counts and the failed tests come from the dotnet test output, and LostDetails says what is missing. As with dotnet test, a project with several target frameworks runs on each of them unless --framework picks one. Each test that ran also gets a span under the dotnet test span that ran it, named after the test, timed from the test results and with its target framework in test.framework, so ogooreck_concurrent_spans shows what ran during any test, also one that doesn't use Ogooreck, and ogooreck_critical_path follows the run through its tests. Then call ogooreck_test_spans, ogooreck_find_spans, ogooreck_concurrent_spans, ogooreck_slowest_steps, ogooreck_critical_path or ogooreck_export_spans. The run sets OTEL_EXPORTER_OTLP_ENDPOINT, which makes Ogooreck in the test project export its spans and listen to every ActivitySource. Code that behaves differently when its ActivitySource has a listener can then pass here and fail in a plain dotnet test, so if a test passes here but fails in CI, run it with plain dotnet test too.")]
    public async Task<TestRunResult> TestRun(
        [Description("Path to the test project (.csproj or .fsproj) or its folder, or to a solution (.slnx or .sln), relative to the working directory. A solution runs all its test projects in one dotnet test --solution, in the Microsoft.Testing.Platform mode that its global.json must select; prefer it to one call per project.")] string project,
        [Description("Extra arguments for dotnet test, passed as given, for example [\"--framework\", \"net11.0\", \"--filter\", \"FullyQualifiedName~CartTests\"] for a VSTest project. On Microsoft.Testing.Platform the filter depends on the test framework: [\"--filter-class\", \"*CartTests\"] or [\"--filter-method\", \"*PlacingAnOrder*\"] for xUnit v3, [\"--treenode-filter\", \"/*/*/CartTests/*\"] for TUnit and MSTest. Run only the tests you need. Pass \"--no-build\" when the project is already built and unchanged, to skip its build and restore.")] string[]? arguments = null,
        [Description("How many times to run the tests at most: 1 by default, and no limit when repeatFor is set. The runs stop at the first one that has a failed test or ends with an error, and its spans are kept. Use it to catch a flaky test.")] int? repeat = null,
        [Description("Seconds to keep running the tests while they pass, for example 600. The runs stop at the first failure, or at the first run that ends once this time has passed. Use it to catch a flaky test when you don't know how many runs it needs.")] double? repeatFor = null,
        [Description("Regular expression, matched ignoring case against the name and the message of each failed test, for example \"TimeoutException\". The repeated runs then stop only at a run with a matching failure, so another flaky failure doesn't end the search; a run that ends with an error and no failed test still stops them.")] string? repeatUntil = null,
        [Description("Seconds without a new span from the tests, counted from their first Ogooreck span, before the run is stopped as hung, for example 0.5, for a VSTest or Microsoft.Testing.Platform project or solution. Ogooreck sends spans every 50 ms. The result then has the status \"hung\", names in RunningWhenAborted the tests whose Ogooreck spans were under a span that never ended, and lists those spans in NeverEnded. A step that takes longer than this without an inner span ending, such as the first request to a cold app, counts as hung too, so set it above the longest such step. Tests without Ogooreck runs are never stopped by it: pass the runner's own hang options in arguments for them, [\"--blame-hang-timeout\", \"30s\"] for VSTest or [\"--hangdump\", \"--hangdump-timeout\", \"30s\"] for Microsoft.Testing.Platform. Use it when a test hangs.")] double? hangTimeout = null,
        [Description("Name of a library assembly, for example \"Ogooreck\", to collect its code coverage with coverlet: the test project needs coverlet.collector for VSTest, or coverlet.MTP for Microsoft.Testing.Platform. To collect instead the coverage that each test project's own coverlet settings configure, such as a testconfig.json, leave this out and pass \"--coverlet\" in arguments on Microsoft.Testing.Platform: Coverage then lists every library in the reports. Each entry of Coverage has the covered and valid lines and branches, the uncovered lines of each file as ranges, and the lines with partly covered branches of each file, listing at most coverageTop files, in the order coverageSort sets, with the number of all such files in UncoveredFiles and PartlyCoveredFiles, leaving out the code generated under obj/, as the build's coverage check does. A Debug build has more lines and branches than a Release one, so pass [\"--configuration\", \"Release\"] in arguments to count what a Release build's check counts. Lines.Valid is 0 when the tests never loaded the library. Use it to find the code that no test reaches.")] string? coverage = null,
        [Description("Text that the repository path of a file must contain for coverage to count and list it, for example \"src/dotnet/Ogooreck/API/Telemetry/\". Use it to see the coverage of one folder or file.")] string? coverageFiles = null,
        [Description("How many files coverage lists at most, in UncoveredLines and in PartlyCoveredBranches.")] int coverageTop = 25,
        [Description("How coverage orders the files it lists: \"uncovered\" puts the files with the most uncovered lines, or the most lines with partly covered branches, first; \"file\" orders them by path.")] CoverageSort coverageSort = CoverageSort.Uncovered,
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

            activity.SetTag("process.exit.code", result.ExitCode);
            activity.SetTag("ogooreck.mcp.attempts", attempt);
            if (result.FailedTests.Length > 0 || result.ExitCode != 0)
                activity.SetStatus(ActivityStatusCode.Error,
                    $"{result.FailedTests.Length} failed tests, exit code {result.ExitCode}");
            return result with { DurationOutliers = outliers.Detect() };
        }
    }

    private static bool Stops(TestRunResult result, string? repeatUntil) =>
        result.FailedTests.Length == 0
            ? result.ExitCode != 0
            : repeatUntil is null || result.FailedTests.Any(test =>
                Regex.IsMatch($"{test.Name}\n{test.Message}", repeatUntil, RegexOptions.IgnoreCase));

    private async Task<(TestRunResult Result, TrxResult[] Ran)> RunOnce(string path, string[] arguments, double? hangTimeout, string? coverage,
        string? coverageFiles, int coverageTop, CoverageSort coverageSort, int attempt, CancellationToken ct)
    {
        var spans = new CollectedSpans();
        await using var receiver = SpanReceiver.Start(spans, forwarding.To);
        var results = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ogooreck-results", RunName()));
        var started = clock.GetTimestamp();
        var process = await new TestRunner(receiver, spans, clock).Run(path, arguments, results.FullName, hangTimeout, coverage, ct);
        var trx = TrxResults.Read(results.FullName);
        var reported = process.ResultsFrom == TestRunner.DotnetTestOutput
            ? DotnetTestOutput.Read(process.Output)
            : new TestResults(new TestCounts(trx.Count, trx.Count(test => test.Passed), trx.Count(test => test.Failed), trx.Count(test => test.Skipped)),
                trx.Select(test => test.Framework).Distinct().Order().ToArray(), [.. trx]);
        var tests = reported.Tests;
        var ran = trx.Where(test => !test.Skipped).Select(test => (Test: test, Span: SpanOf(test, process.Span))).ToArray();
        spans.Add(ran.Select(test => test.Span));
        collected.Replace(spans.All());
        var tree = new SpanTree(spans.All());
        var failedRuns = tree.Runs.Where(run => run.Error is not null).ToLookup(SpanTree.TestOf);
        var failedTests = tests.Where(test => test.Failed)
            .GroupBy(test => (test.Message, ThrownAt: ThrownAt(test)))
            .Select(sameFailure => (First: sameFailure.MinBy(test => test.Name, StringComparer.Ordinal)!,
                Names: sameFailure.Select(test => test.Name).Distinct().Order(StringComparer.Ordinal).ToArray()))
            .Select(sameFailure => new FailedTest(sameFailure.First.Name, sameFailure.First.Message, sameFailure.First.StackTrace,
                sameFailure.Names.SelectMany(name => failedRuns[name])
                    .Select(run => new FailedRun(sources.Location(run), run.Error!, run.SpanId)).ToArray(),
                sameFailure.Names[1..]))
            .ToArray();
        var buildErrors = BuildDiagnostics.Errors(process.Output, sources);
        var buildWarnings = BuildDiagnostics.Warnings(process.Output, sources);
        string[] runErrors = [.. TrxResults.RunErrors(results.FullName), .. DotnetTestOutput.FailuresOutsideTests(process.Output), .. reported.Counts.Total == 0 && !process.Hung && buildErrors.Length == 0 ? ["No test ran."] : Array.Empty<string>()];

        var result = new TestRunResult(
            process.Hung ? "hung" : process.ExitCode != 0 || failedTests.Length > 0 || runErrors.Length > 0 ? "failed" : "passed",
            process.ExitCode,
            process.Runner,
            process.ResultsFrom,
            process.ResultsFrom == TestRunner.DotnetTestOutput ? DotnetTestOutput.LostDetails : null,
            clock.GetElapsedTime(started).TotalSeconds,
            attempt,
            reported.Counts,
            reported.Frameworks,
            failedTests,
            ran.OrderByDescending(test => test.Test.Duration).Take(SlowestTestsShown)
                .Select(test => new SlowTest(test.Test.Name, test.Test.Framework, test.Test.Duration.TotalSeconds,
                    tree.CoveredBySpansOf(test.Span).TotalSeconds))
                .ToArray(),
            [],
            buildErrors,
            buildWarnings,
            runErrors,
            tree.Spans.Count,
            await JsonFiles.Write(SpansFile(), tree.Spans, ct),
            process.ExitCode != 0 && failedTests.Length == 0 && buildErrors.Length == 0
                ? process.Output.Where(line => line.Length > 0).TakeLast(OutputTailLines).ToArray()
                : [],
            tree.TestsRunningUnderSpansThatNeverEnded(),
            tree.OgooreckSpansUnderSpansThatNeverEnded()
                .Select(children => new NeverEndedSpan(children.First().TraceId, children.Key,
                    children.Select(child => child.Name).ToArray(),
                    children.LastOrDefault(child => child.Attributes.ContainsKey("ogooreck.wait.progress"))
                        ?.Attribute("ogooreck.wait.progress")))
                .ToArray(),
            CoverageReports.Read(results.FullName, coverage, coverageFiles, coverageTop, coverageSort, sources),
            results.FullName);
        return (result, ran.Select(item => item.Test).ToArray());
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

public sealed record TestRunResult(string Status, int ExitCode, string Runner, string ResultsFrom, string? LostDetails, double Seconds, int Attempts, TestCounts Tests, string[] Frameworks,
    FailedTest[] FailedTests, SlowTest[] SlowestTests, DurationOutlier[] DurationOutliers, BuildError[] BuildErrors, BuildWarning[] BuildWarnings, string[] RunErrors, int Spans, string SpansFile, string[] OutputTail, string[] RunningWhenAborted, NeverEndedSpan[] NeverEnded,
    Coverage[] Coverage, string ResultsDirectory);

public sealed record TestCounts(int Total, int Passed, int Failed, int Skipped);

public sealed record FailedTest(string Name, string? Message, string StackTrace, FailedRun[] Runs, string[] FailedTheSameWay);

public sealed record FailedRun(string Location, string Error, string SpanId);

public sealed record SlowTest(string Name, string Framework, double Seconds, double SpanSeconds);

public sealed record DurationOutlier(string Name, string Framework, double MinSeconds, double MedianSeconds, double MaxSeconds, double Ratio);

public sealed record BuildError(string Location, string Code, string Message);

public sealed record BuildWarning(string Location, string Code, string Message, int Count);

public sealed record NeverEndedSpan(string TraceId, string SpanId, string[] EndedChildren, string? WaitState = null);

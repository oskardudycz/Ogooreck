# MCP improvement proposals

These are proposals from the publish/append development run, not implemented changes. The first priorities are suite runs with an explicit framework, structured cleanup errors, persistent runs and artifacts, and coverage that uses the same rules as CI.

## 1. Run a suite with an explicit framework

Extend `ogooreck_test_run` to accept exactly one of `project`, `solution`, or `projects`. Keep existing single-project calls working. Add first-class `framework` and `configuration` inputs instead of requiring them inside raw arguments.

Example proposed call:

```json
{
  "solution": "src/dotnet/Ogooreck.slnx",
  "framework": "net11.0",
  "configuration": "Release"
}
```

- Inspect solution membership and each project's test runner and target frameworks before execution. The current runner inspects project properties with MSBuild; that operation cannot be applied directly to a solution.
- Require an explicit framework when a suite has multiple target frameworks. Support `framework: "all"` only as an explicit choice. Reject conflicting framework options in raw arguments.
- Build once, then execute the selected tests without rebuilding. Group execution by compatible runners, handling VSTest and Microsoft.Testing.Platform within one logical suite run.
- Return the selected and excluded projects, exclusion reasons, resolved SDK version, requested and actual frameworks, commands, and per-project results alongside suite totals.
- Keep fixture projects in the solution for builds and IDE navigation. A shared suite definition should mark an intentional failure/hang fixture as build-only; solution membership must not determine whether it runs as a top-level test suite or contributes coverage.
- Handle runner-specific timeout capabilities explicitly. A mixed suite must not silently drop a requested timeout or reject the entire suite only after starting tests.

Acceptance checks: one call runs the configured suite on .NET 11 only; a mixed-runner suite aggregates correctly; fixture dependencies build without executing their intentional failures as top-level tests; unsupported framework selections fail before test execution.

## 2. Return structured errors outside test bodies

Add `status` and `runErrors` to the result. Test counts alone do not describe whether execution succeeded: assertions can pass and fixture cleanup can still fail.

Each run error should contain:

- `phase`: `build`, `discovery`, `setup`, `test`, `cleanup`, or `process`.
- `scope`: `test`, `class`, `collection`, `assembly`, or `process`, when known.
- `project`, `framework`, optional `testName` and `fixtureType`.
- Exception type, message, stack trace, and nested exceptions where available.
- `traceId` and `spanId` when a corresponding span exists.
- Evidence location: result file, diagnostic file, or output artifact with line references.

Read run-level diagnostics as well as individual test results. Use runner-native structured data where available; preserve unclassified process errors and their raw evidence rather than guessing a cleanup phase from arbitrary log text.

An assembly with all test bodies passing but failed cleanup must have `status: "failed"`, retain its passing test counts, and report the cleanup error separately. A nonzero exit without structured diagnostics must still produce an explicit process error.

Acceptance checks: fixtures covering test failure, class/assembly cleanup failure after passing assertions, discovery failure, process crash, and cancellation. Distinguish missing telemetry from a known absence of related spans.

## 3. Preserve runs and their artifacts

Assign `runId` before execution. Persist each run in its own directory instead of deleting result files and replacing the only in-memory span collection.

Persist:

- Request, resolved execution plan, project/framework identities, commands, timestamps, and completion status.
- Structured results and full stdout/stderr, separately.
- Original TRX or other runner reports, collected spans, coverage reports, and available hang diagnostics.
- Separate attempt directories for `repeat`, preserving earlier attempts as well as the first failure.

Return an artifact manifest containing artifact kind, path, project, framework, and attempt. Write metadata atomically so an interrupted run can be recognized after restart. Store the repository root with each run so later queries resolve source locations correctly.

Add optional `runId` to every span, diagram, export, and coverage query. Omission selects the latest run for compatibility. Importing CI spans should create a new persisted run and return its ID rather than overwrite another run.

Add `ogooreck_list_runs` and `ogooreck_run_status`. Make retention configurable and provide explicit pruning; querying a missing or expired ID must report that clearly. Initially serialize run execution unless separate receivers can guarantee that late spans cannot leak into the next run.

Acceptance checks: run A remains queryable after run B and a server restart; imports preserve existing runs; failed and cancelled runs retain diagnostics; repeat attempts do not overwrite each other.

## 4. Make CI coverage reproducible through MCP

The build currently uses Coverlet with library-specific test groups and merged reports. MCP uses Microsoft's collector and its own aggregation. These can count branches differently; matching percentages cannot be promised by relabeling a result.

Introduce one repository-owned suite/coverage definition consumed by both the build and MCP. It should declare test projects, build-only fixtures, each library's contributing test projects, collector settings, exclusions, merge rules, and line/branch thresholds. Keep this optional for other repositories and retain ordinary single-project runs.

Add a coverage mode that executes that shared definition using the same Coverlet version and settings as CI. Preserve the existing Microsoft collector mode for projects that use it, but name the provider in every result. Do not claim CI parity for an unsupported runner/provider combination.

Coverage results should include provider/version, framework, library, contributing projects, completeness, covered/total line and branch counts, thresholds, threshold outcome, and links to raw and merged reports. Missing reports or an unloaded library must not look like successful zero-line coverage. A filtered test run must be marked partial and cannot certify the full CI threshold.

Reuse the build's actual merging and threshold logic. Do not approximate branch merging by taking the largest covered-branch count for a source line: different projects can cover different branches on that line. Keep reports isolated by framework and serialize executions that would instrument the same binaries.

Acceptance checks: build and MCP produce identical covered/total line and branch counts from the same reports; only declared projects contribute to a library; complementary branch hits merge correctly; frameworks remain separate; partial or missing coverage cannot report full verification.

## 5. Make results directly actionable

Include project, framework, attempt, trace ID, span ID, and source location in each failed-test reference. Return a compact failure summary with the failed step, exception, unfinished spans, and artifact references, so the next inspection does not require rediscovering the identifiers.

Once persistent runs exist, support background execution with `ogooreck_run_status` and `ogooreck_cancel_run`. A background start returns its run ID immediately; cancellation stops owned child processes and retains partial artifacts. Status should distinguish building, discovering, running tests, cleanup, collecting coverage, and completion when the runner supplies that information.

## Delivery order

1. Suite planning, explicit framework selection, and mixed-runner execution.
2. Structured errors and an overall outcome independent of passing assertion counts.
3. Persistent run IDs, artifacts, and run-scoped queries.
4. Shared CI coverage definition, collection, merging, and verification.
5. Background execution and richer failure summaries on top of the run model.

Each step should have integration tests through the MCP protocol using small fixture projects. No separate external trace collector is needed for local MCP runs: reuse the server's OTLP receiver.

## Verified while moving the tests to Microsoft.Testing.Platform (2026-11-28)

Each item below is something that slowed down a real investigation, with the change to an existing tool that would have helped. No new tools.

### A. `ogooreck_test_run` can't run a solution

Seen: agents call `ogooreck_test_run` once per project, because `project` takes one `.csproj` or folder, and `TestRunner.RunnerOf` reads the runner with `dotnet msbuild <project> -getProperty`, which doesn't work for a solution. The full run that failed in Aspire (DCP start timed out after 2 minutes while 14 test modules ran in parallel) could only be investigated from the build log, because the build exports no spans locally.

Change: let `project` also take a `.slnx` or `.sln`. In Microsoft.Testing.Platform mode, run `dotnet test --solution`, which already writes one TRX per module to `--results-directory`, and read them all. This is item 1 above, reduced to the case seen. A solution mixes runners only when the repository's `global.json` doesn't select one, and then `dotnet test` refuses it anyway, so mixed-runner planning isn't needed for it.

### B. Coverage says "never loaded" when coverlet excluded the library

Seen: with no `testconfig.json`, coverlet.MTP's default excludes contain `[Ogooreck]*` (found with `--diagnostic`: "Excluded module: .../Ogooreck.dll"), so the coverage of a library the tests did load came back as `Lines.Valid: 0`, which the tool description explains as "the tests never loaded the library".

Change: when the reports have no lines for the library, return the modules they do have, for example `Modules: ["Ogooreck.Sample.Api.dll"]`, so the result tells "excluded" apart from "never loaded". The description then says to add a `testconfig.json` include.

### C. Coverage from the MCP server and from the build count differently (fixed)

Seen, and fixed in this change: the server used Microsoft's collector and took the largest branch count per line, and the build used coverlet and summed hits per branch. Both now use coverlet and the same merge, which is a narrower version of item 4 above. The repository-wide suite definition isn't needed: each test project names its library in `CoveredLibrary`, and `Coverage/<library>.testconfig.json` keeps the report to that library.

### D. The filter example in `ogooreck_test_run` doesn't work for xUnit v3

Seen: the `arguments` description gives `--treenode-filter "/*/*/CartTests/*"` as the filter "for a Microsoft.Testing.Platform project". Every xUnit project here runs on Microsoft.Testing.Platform now, and xUnit v3 rejects it: `dotnet test --project Ogooreck.BusinessLogic.Tests --framework net11.0 --treenode-filter '/*/*/BankAccountTests/*'` exits with 5 and "Unknown option '--treenode-filter'". `--filter-class '*BankAccountTests'` runs the 3 tests. `--treenode-filter` belongs to TUnit and MSTest.

Change: name the filter per framework in the description: `--filter-class`, `--filter-method` or `--filter-query` for xUnit v3, `--treenode-filter` for TUnit and MSTest. The tool already reads the project's runner, so it could also return the framework's filter options when the run ends with "Unknown option".

### E. A failing custom `Read(...)` doesn't say which message it read

Seen: two tests derived their plugin from the shared `Messaging.Kafka` and `Messaging.RabbitMQ`, so their `Read(...)` also got other tests' messages, such as the RabbitMQ catch-up probes, which have no `traceparent` header. The failure was a bare `NullReferenceException` inside the test's lambda, called from `RecordingSource.For`, with nothing about the message that broke it.

Change: this is a general troubleshooting aid in Ogooreck, not in the MCP server. When a recorder's read function throws, wrap the exception with the recorder and a short description of the message (for Kafka the topic and header names, for RabbitMQ the exchange and routing key). The span of the expectation then carries it too, so `ogooreck_find_spans` finds it.

## Status after the second pass (2026-11-28)

Done, each with tests through the MCP protocol:

- Proposal 1 and item A: `project` takes a `.slnx` or `.sln`, which runs as one `dotnet test --solution` in the Microsoft.Testing.Platform mode its `global.json` selects, and is an error outside that mode. Both MCP fixtures are in `Ogooreck.slnx` with `<Build Project="false" />`, so the solution's build and test run leave them out; the MCP tests build them through their project references.
- Proposal 2, reduced: the result has `status` and `runErrors`, the text of each TRX `RunInfo` whose outcome is `Error`. Verified with xUnit on VSTest: a class fixture whose `DisposeAsync` throws after its test passed gives exit code 1, one passed test and the run error. What Microsoft.Testing.Platform writes for the same case is not verified yet.
- Proposal 3, opt in: `ogooreck_import_spans` reads a `.json` file that `ogooreck_export_spans` wrote, so a run can be kept and read again. No run ids and no files unless asked.
- Proposal 5: failed runs and found spans carry their span id, and `ogooreck_concurrent_spans` matches its pattern against the span id too. Background runs use the MCP Tasks extension of the C# SDK (`ModelContextProtocol.Extensions.Tasks`, SEP-2663) with a 50 ms poll interval, instead of a status tool of our own.
- Item D: the `arguments` description names the filters per test framework.
- `repeatFor` (seconds) and `repeatUntil` (a regular expression for the failure to stop at) next to `repeat`.
- Coverage in Debug counts more lines and branches than the build's Release check (636 lines and 190 branches against 550 and 190 for `Ogooreck.Mcp`); the `coverage` description and AGENTS.md say to pass `--configuration Release`.

Dropped:

- Item B: the MCP server passes `--coverlet-include [<library>]*`, so a report only ever has the library it asked for, and an excluded library and one never loaded both give a report without modules. Listing the modules tells them apart in neither case.
- Item E stays open: it belongs to Ogooreck's recorders, not to the MCP server.

Open:

- `hangTimeout` can't go below the time VSTest needs to start the test host and discover the tests: its blame timer counts inactivity from the test host's start, so with 1 second it aborts before the test starts and names no test (the spans of that run have no Ogooreck span). A hang timeout measured from the test's own spans, in the MCP server, would work below 100 ms and on Microsoft.Testing.Platform too.
- The MCP tests take about 80 seconds, some over 20 seconds each, far from under 1 second per test.

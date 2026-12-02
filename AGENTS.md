# Ogooreck

Sneaky testing library for readable, self-documenting Given / When / Then tests. See `README.md` for what it does. Project structure, setup, code style, and the tests, coverage, and documentation sections follow `CONTRIBUTING.md`. Keep them in sync with that file.

## Project structure

The repository groups source by language:

```
src/
└── dotnet/   the .NET package
```

Each package is a separate build with its own CI workflow in `.github/workflows` (`<language>-ci.yml`), which runs only when that package changes. There is no root build: build and test one package at a time, from inside its folder.

### .NET package structure

```
src/dotnet/
├── Ogooreck.slnx                                the solution
├── global.json                                  the SDK, and Microsoft.Testing.Platform as the dotnet test runner
├── Directory.Build.props                        nullable, warnings as errors, implicit usings; coverlet, TRX and hang dumps for test projects
├── Coverage/                                    coverlet settings per library: <library>.testconfig.json
├── .config/dotnet-tools.json                    local tools: MarkdownSnippets, Fantomas
├── build.sh, build.cmd, build.ps1               run the build program below
├── Ogooreck.Build/                              build targets (Bullseye): compile, verify-format, test, pack, docs
├── Ogooreck/                                    the library, published to NuGet as Ogooreck
├── Ogooreck.Wolverine/                          the Wolverine plugin, published to NuGet as Ogooreck.Wolverine
├── Ogooreck.Marten/                             the Marten plugin, published to NuGet as Ogooreck.Marten
├── Ogooreck.Kafka/                              the Kafka plugin, published to NuGet as Ogooreck.Kafka
├── Ogooreck.RabbitMQ/                           the RabbitMQ plugin, published to NuGet as Ogooreck.RabbitMQ
├── Ogooreck.Mcp/                                MCP server that runs .NET tests and explains them with their spans, packed as the ogooreck-mcp dotnet tool
├── Ogooreck.Mcp.Tests/                          MCP server tests, run against the fixture below over stdio
├── Ogooreck.Mcp.Fixture/                        VSTest project the MCP tests run: passing, failing, skipped, hanging and failed-cleanup scenarios; in the solution, but its build and test run leave it out
├── Ogooreck.Mcp.SameAssemblyNameFixture/        copy of the TUnit project under the same assembly name, for solutions whose projects share one; left out of the solution build the same way
├── Ogooreck.Mcp.TestingPlatformFixture/         TUnit project the MCP tests run on Microsoft.Testing.Platform; left out of the solution build the same way
├── Ogooreck.Mcp.TimestampedTrxFixture/          MSTest project with a TRX report extension that names reports by time; left out of the solution build the same way
├── Ogooreck.Mcp.TimestampedTrxSameAssemblyNameFixture/ copy of the MSTest project under the same assembly name, whose tests run at other speeds; left out of the solution build the same way
├── Ogooreck.Mcp.XunitFixture/                   xUnit v3 project without the TRX report extension that the MCP tests run on Microsoft.Testing.Platform; left out of the solution build the same way
├── Ogooreck.Tests/                              library tests
├── Ogooreck.Sample.Api/                         sample API used by the API tests
├── Ogooreck.Api.Tests/                          API testing samples
├── Ogooreck.Sample.Wolverine/                   sample Wolverine shop (in-memory, local queues) used by the messaging tests; its cart decider is the one the business logic samples test
├── Ogooreck.Wolverine.Tests/                    messaging samples: recorded messages, catch-up, actions and publishing
├── Ogooreck.Wolverine.FSharp.Tests/             F# messaging sample: the same scenario written in F#
├── Ogooreck.Sample.Aspire.Api/                  sample API hosted by Aspire, exporting traces and metrics over OTLP and producing to Kafka
├── Ogooreck.Sample.Aspire.AppHost/              Aspire app host with the API and Kafka
├── Ogooreck.Aspire.Tests/                       out-of-process samples: OtlpReceiver, ExpectTrace and ExpectMetric over OTLP (need Docker)
├── Ogooreck.Sample.Kafka/                       sample app that publishes to Kafka, used by the broker-side recording tests
├── Ogooreck.Kafka.Tests/                        Kafka samples (Testcontainers, needs Docker): messages without catch-up, causation
├── Ogooreck.Sample.Marten/                      sample Marten app (PostgreSQL) used by the appended events tests
├── Ogooreck.Marten.Tests/                       Marten samples (Testcontainers, needs Docker): appended events, projection catch-up
├── Ogooreck.NUnit.Tests/                        NUnit sample: one passing and one failing scenario
├── Ogooreck.MSTest.Tests/                       MSTest sample: one passing and one failing scenario
├── Ogooreck.TUnit.Tests/                        TUnit sample: one passing and one failing scenario
├── Ogooreck.BusinessLogic.Tests/                C# business logic testing samples, on the Wolverine sample shop's cart
└── Ogooreck.BusinessLogic.FSharp.Tests/         F# business logic testing samples
```

### Adding another language

Each language gets its own package folder, for example `src/jvm`, with:

- its own build, run from inside that folder,
- `.github/workflows/<language>-ci.yml` that runs only on changes in `src/<language>/**`, and `<language>-release.yml` that publishes on `<language>-X.Y.Z` tags,
- a dev container in `.devcontainer/<language>/` and a dev container workflow,
- a folder entry in `ogooreck.code-workspace`, and recommended extensions in `.vscode/extensions.json`,
- a section in `CONTRIBUTING.md` and in this file.

The agent change-check hooks already recognize a Gradle build (a folder with `gradlew`) as a package. [Strictland](https://github.com/event-driven-io/strictland) has the same layout with a JVM package in `src/jvm`, so use it as the reference for the Gradle build, the JVM dev container and the JVM workflows.

## Setup

### .NET

The **.NET** package is located in [`src/dotnet`](./src/dotnet). It needs the .NET 11 SDK and the ASP.NET Core 10 runtime, because the packages target .NET 10 and 11. `./build.sh test` runs the tests on .NET 11, `--framework net10.0` runs them on .NET 10, and CI runs both. The dev container in `.devcontainer/dotnet` ships with both.

#### Everyday commands

All from [`src/dotnet`](./src/dotnet):

```shell
./build.sh test                      # verify formatting, compile and run all tests on .NET 11
./build.sh test --framework net10.0  # the same on .NET 10; CI runs both, in parallel jobs
./build.sh test --no-build           # the same without building the tests; only when they are built in Release from the current code
dotnet build Ogooreck.slnx           # compile only - the fast inner loop
dotnet test Ogooreck.slnx            # run the tests
dotnet format Ogooreck.slnx          # format C# by hand, if you ever need to
dotnet fantomas .                    # format F# by hand, if you ever need to
./build.sh fix                       # apply the C# and F# formatting fixes
./build.sh agent-check               # apply the formatting fixes, then compile; the stop hook runs it
./build.sh pack                      # build the NuGet package into artifacts/
./build.sh test-skill                # pack, then install the package's skill with dotnet-package-skills, as CI does
./build.sh docs                      # regenerate README.md from mdsource/
```

### Additional commands

Run from `src/dotnet`:

```shell
dotnet test Ogooreck.Tests/Ogooreck.Tests.csproj --filter 'FullyQualifiedName~HttpExpectationsTests' # run one test class
```

## Code style

### .NET code style

The `.editorconfig` is the single source of truth for style. `dotnet format` applies it to C#, and Fantomas to F#. F# lines stay within 80 characters, because MarkdownSnippets rejects longer lines in README samples. The stop hook runs both in each package you edited (see "Verification"), and the pre-commit hook in `.githooks` runs them on the staged files. The build turns the pre-commit hook on (`Directory.Build.props`, skipped when `CI=true`), and `./build.sh test` fails on unformatted code (`dotnet format --verify-no-changes`, `dotnet fantomas --check .`).

The build treats warnings as errors and enables nullable reference types for all projects (`src/dotnet/Directory.Build.props`), so annotate nullable references explicitly.

### Code organization

Group code by feature, not by technical role. A reader should find a feature, its tests and its helpers by following the same folder names.

- **Libraries.** Each feature gets a folder: `Ogooreck/API/Plugins`, `API/Steps`, `API/Responses`, `API/Hosts`, `API/Messages` and `API/Telemetry`, with the engine that runs a scenario in `API/Running`. The plugin packages do the same, for example `Ogooreck.Kafka/Decorating`, `Ogooreck.Kafka/Consuming` and `Ogooreck.Kafka/Publishing`, or `Ogooreck.Marten/Appending`. `Ogooreck.Mcp` has one folder per tool (`Running`, `SlowestSteps`, `FindingSpans`, `ScenarioDiagrams`, `ExportingSpans`), each holding the tool and the records it returns, and keeps what the tools share in `Spans`. A library keeps one namespace across its folders (`Ogooreck.API`, `Ogooreck.Kafka`, `Ogooreck.Mcp`), so moving a file never changes the public API.
- **Samples.** A sample app is split into modules, then slices: `Carts/`, then `Carts/GettingCart/`. A module's `Configuration.cs` registers its services and maps its endpoints, and `Program.cs` only composes the modules. Code that knows nothing about the business, such as broker options or a publisher, lives in `Core/`. The messages an app puts on the bus live together in `Events/ShopEvents.cs`, grouped by module, never one file per event. Keep small types, such as a request, a command or a view, in the file of the slice that uses them. Namespaces follow the folders, and a class never shares its name with its module (the store of `Carts` is `CartStore`).
- **Tests.** A test project mirrors the folders of the code it tests, and its namespaces follow its folders: the tests of `Ogooreck/API/Plugins` live in `Ogooreck.Tests/API/Plugins`, and the MCP tests of `Ogooreck.Mcp/SlowestSteps` in `Ogooreck.Mcp.Tests/SlowestSteps`. Tests of a package's root type sit at the test project's root and are named after it, for example `WolverinePluginTests`.
- **Test helpers.** A helper used by one test class sits next to it, or inside it when it's small. A helper shared by several test classes goes to a `Fixtures/` folder in the closest folder that covers all its users, for example `API/Messages/Fixtures`. A helper shared across folders, such as the app under test or the requests of a sample, goes to the project's root `Fixtures/`. Name a helper file after what it holds: `ShopEvents.cs` for test events, `KafkaBroker.cs` for the broker fixture.

## Tests, coverage, and documentation

Alongside formatting, `./build.sh test` checks two more things: full test coverage and a documented public API. Both run in CI, so a change that drops either won't go green. The existing tests and comments show what's expected.

### Tests and the README

Tests use xUnit v3, and the F# samples add FsCheck properties. Each test reads as a Given / When / Then scenario through Ogooreck's own API, the same way calling code uses it. What goes in each part, and why, is in the README's [How to test with Given / When / Then](./README.md#how-to-test-with-given--when--then): the samples follow it, because readers copy them. The sample test projects are both tests and documentation.

`README.md` is generated. Its code samples come from the sample tests through MarkdownSnippets, so edit `mdsource/README.source.md` and the tests, never `README.md` directly. The build regenerates `README.md`, and so does `./build.sh docs`.

### 100% line and branch coverage

`./build.sh test` requires 100% line and branch coverage of the `Ogooreck`, `Ogooreck.Wolverine`, `Ogooreck.Marten`, `Ogooreck.Kafka` and `Ogooreck.RabbitMQ` libraries and of the `Ogooreck.Mcp` server, each from its own test projects: `Ogooreck` from `Ogooreck.Tests`, `Ogooreck.Api.Tests`, `Ogooreck.BusinessLogic.Tests`, `Ogooreck.BusinessLogic.FSharp.Tests`, `Ogooreck.NUnit.Tests`, `Ogooreck.MSTest.Tests`, `Ogooreck.TUnit.Tests` and `Ogooreck.Aspire.Tests`, `Ogooreck.Wolverine` from `Ogooreck.Wolverine.Tests` and `Ogooreck.Wolverine.FSharp.Tests`, and each other library from the test project of the same name. A plug library's tests don't count for `Ogooreck`, so a library can't rely on another's tests. [coverlet](https://github.com/coverlet-coverage/coverlet) (`coverlet.MTP`) collects the coverage in every test project. Each test project names the library it covers in `CoveredLibrary`, and `src/dotnet/Coverage/<library>.testconfig.json` keeps its report to that library. The build program runs the tests through the MCP server's `ogooreck_test_run` with `--coverlet`, which sums the reports per library, and checks the result in [`Program.cs`](./src/dotnet/Ogooreck.Build/Program.cs). This does more than confirm the tests run the code they're meant to. It also surfaces code no test can reach. A branch you can't cover is often one that can't execute: a null check on a value that's never null, or a `default` case the type already rules out. When that's the case, the better fix is usually to remove the branch, not to write a test that only satisfies the check. So treat a coverage gap as a question about the code first, and the test second. To see a library's gaps without the full build, run its test project through the MCP server's `ogooreck_test_run` with `coverage` set to the library name and `--configuration Release` in `arguments`. It uses coverlet with the project's `testconfig.json` and merges the reports the same way, so in Release it counts what the build counts; a Debug build has more lines and branches.

We reach the coverage from the outside in. Tests drive the public API the same way calling code does: `Spec.Given(...).When(...).Then(...)`. The internals are covered because real usage runs through them, not because a test reaches into an internal method. Tests written this way survive refactors and read as examples of the API. [`ShoppingCartTests`](./src/dotnet/Ogooreck.BusinessLogic.Tests/Deciders/ShoppingCartTests.cs) is a good place to start for business logic, and [`CausationTests`](./src/dotnet/Ogooreck.Api.Tests/API/Messages/CausationTests.cs) for API specifications.

### Documented public API

The public API is what other code is written against. Its documentation carries the intent a signature can't: what a type is for, when you'd reach for it, how the pieces fit. That's why we document all of it.

The build treats the missing XML documentation warning (`CS1591`) as an error, so every public and protected member of the `Ogooreck`, `Ogooreck.Wolverine`, `Ogooreck.Marten`, `Ogooreck.Kafka` and `Ogooreck.RabbitMQ` libraries needs a `<summary>` comment or the build fails. Don't suppress the warning. Each comment is written for the reader calling the member. It opens with what the thing is and why you'd reach for it, then shows a short `<example><code>` taken from a real test where that helps. It doesn't restate the signature. The members already documented, such as `ExpectTrace` or `ExpectCausation`, are the easiest guide to the tone.

Writing the comment also tells you something about the API. A member you can't describe in a plain sentence is often one whose design is worth a second look while it's still new.

## Agent skills

Shared skills live in `.agents/skills/<name>/SKILL.md`. That file is the canonical body, so edit the skill there.

Codex and OpenCode read `.agents/skills/` directly. Claude Code lists the skills in `.claude/skills/<name>/SKILL.md` with their descriptions, and the agent decides whether to load one; nothing loads it by itself. A skill that agents must follow without being asked, such as `ogooreck-tests`, gets a thin pointer there; the others get a pointer in `.claude/commands/<name>.md`, which runs as a `/name` command. OpenCode also gets a pointer in `.opencode/commands/<name>.md`, which exposes the skill as a `/name` slash command.

When adding a skill, write the body in `.agents/skills/` with `name` and `description` in the front matter, then add both pointer files.

The `ogooreck-tests` skill ships in the Ogooreck package, so its body is `src/dotnet/Ogooreck/skills/ogooreck-tests/SKILL.source.md`, which the build turns into `SKILL.md` next to it. `.agents/skills/ogooreck-tests/SKILL.md`, `.claude/skills/ogooreck-tests/SKILL.md` and `.opencode/commands/ogooreck-tests.md` only point to it. Follow that skill whenever you write or fix an Ogooreck test in this repository, the samples included.

See `.agents/README.md` for how skills and the change-check hooks work. Run the hook tests from the repository root with `node --test .agents/hooks/*.spec.ts .opencode/plugins/*.spec.ts`.

### Before changing a test

Load the `ogooreck-tests` skill before you change a file in a `*.Tests` project or an `Ogooreck.Sample.*` app. This includes renames, find-and-replace and scripted edits across many tests, and changes to app behaviour that tests cover. After the change, read each changed test against the skill:

- Given builds all the state the When needs. An empty `Given()` is only for the initial state, never for a run that relies on an earlier run.
- The test has one When, and it's a scenario the app allows.
- Then checks exactly what the When caused.
- The name follows the skill's `Scenario_Outcome` rule. In the sample tests, the reader knows the shop: `CheckingOutACheckedOutCart_IsAConflict`. In the library tests, the reader is a developer writing tests with Ogooreck: `ExpectingFewerMessagesThanTheAppPublished_FailsListingAllOfThem`.

## Verification

The completion hook formats and compiles each package edited in the session: `./build.sh agent-check` in a .NET package (a folder with `*.slnx`, today `src/dotnet`), and `./gradlew spotlessApply` and `./gradlew testClasses` in a Gradle build (a folder with `gradlew`).

Use `./build.sh agent-check` to apply formatting fixes, then compile.

For documentation or agent-configuration changes, validate only the changed files and configuration. The package build is not required.

Run tests through the Ogooreck MCP server's `ogooreck_test_run`, not with plain `dotnet test`, so every run leaves spans to explain a failure or a slow test, and so we use the tool the way its users do. While changing library code, run the smallest relevant set of tests covering the affected behavior. `ogooreck_test_run` builds the projects before it runs them, as `dotnet test` does, so each run tests the latest code. Pass `--no-build` only on purpose and say why, for example to run again a project you have just run and haven't changed since. Never run `dotnet build` first and then the tests with `--no-build`. Before reporting a development phase as complete, run the whole suite through `ogooreck_test_run` on `Ogooreck.slnx` with `["--configuration", "Release", "--framework", "net11.0", "--coverlet", "--max-parallel-test-modules", "4"]` and a `coverageTop` that lists every gap, so the spans and each library's coverage of that run land in the tools you investigate with. Each library needs 100% line and branch coverage from that run. Run `./build.sh agent-check docs` to apply the formatting fixes, compile and regenerate `README.md` and the skill. When the run fails, investigate from its spans, as below; don't run the suite again to get them. Don't run `./build.sh test` locally: it starts an MCP server of its own, so the spans of its run never reach your tools. It is the command CI runs. It verifies the formatting, regenerates `README.md` and the skill, builds the MCP server into a folder of its own, so that building the tests doesn't overwrite the server while it runs, then runs the whole suite through that server's `ogooreck_test_run` on `Ogooreck.slnx`, which builds the tests first, checks each library's coverage from that run and saves the run's spans to `results/spans.json`. `./build.sh test --no-build` runs the tests without building them, so pass it only when they are already built in Release from the current code. If a build is interrupted, ask before running it again.

Report which verification commands were run, whether they passed, and why any relevant checks were skipped. Give the status precisely: what is done and verified, what failed and with which message, and what hasn't run yet. Don't call a phase complete while any part of it is failing or not verified.

### Investigating a failing or hanging test

Start from the spans, not from the code. Ogooreck exists to explain test runs with telemetry, so use it on its own tests:

1. Run the failing test project through the Ogooreck MCP server (`Ogooreck.Mcp`, the `ogooreck-mcp` tool), not with plain `dotnet test`. The repository registers it as `ogooreck` for Claude Code in `.mcp.json`, for Codex in `.codex/config.toml` (Codex loads it once the project is trusted) and for OpenCode in `opencode.json`. Call `ogooreck_test_run`, on one test project or on `Ogooreck.slnx` for all of them in one call, then `ogooreck_test_spans` for the span tree of the test, `ogooreck_concurrent_spans` for what ran at the same time as a span (pass the span id of the failed run), `ogooreck_find_spans`, `ogooreck_slowest_steps` or `ogooreck_export_spans`, which `ogooreck_import_spans` reads back. For a flaky test, pass `repeat` or `repeatFor`, so the tests run until the first failure, and `repeatUntil` to stop only at the failure you are after. For a hang, pass `hangTimeout`, for example 0.5: the run stops once the tests have sent no span for that many seconds after their first Ogooreck span, and it names the test that was running and the Ogooreck spans whose parent never ended. For a slow run or test, `SpanSeconds` in the slowest tests says how much of each test its spans cover, and `ogooreck_critical_path` shows what the time went on, with the time no span covers, such as a build or a wait for a lock. A gap there means missing telemetry: add a span for that work before guessing.
2. Read what the spans show: which step ran, which spans overlap it, which span failed, and which spans are missing. A test that has no Ogooreck span at all hung before its first step.
3. A test can pass through the MCP server and fail in a plain `dotnet test`. The MCP server sets `OTEL_EXPORTER_OTLP_ENDPOINT`, which makes Ogooreck export the spans and listen to every `ActivitySource`, and that can hide a bug in code that depends on having a listener. So when a test fails only without the MCP server, reproduce it with plain `dotnet test`.
4. State the cause with that evidence, for example "the `catch-up` span after `GET /orders` overlaps 14 `publish OrderPlaced` spans of other tests". Then write the failing test and the fix.

For a failed CI run, start from that run's spans: the .NET CI workflow sends the spans of every test to an OpenTelemetry Collector, through the MCP server that `./build.sh test` runs the tests with, and, when the job fails or is cancelled, uploads them as the `spans-<framework>` artifact, for example `spans-net11.0`. Download it with `gh run download <run id> --name spans-net11.0`, then call `ogooreck_import_spans` with `spans.pb`, and the other tools read the spans of that run. The Dev Container CI workflow uploads its run's `results/spans.json` as `spans-devcontainer`, which `ogooreck_import_spans` reads the same way. A test that hangs fails the run after 5 minutes (`--hangdump-timeout`), and the log names the test that was running.

Read the code and the logs only after that, to explain what the spans show. If a run has no spans that explain the failure, say so, and say what telemetry was missing.

## Working rules

- Use Git worktrees only when explicitly requested by the user.
- Use simple, direct, straightforward language (STE English). Keep explanations concise, example-based, and focused on the problem. Simplify without oversimplifying.
- If a requirement or intended behavior is unclear, ask instead of assuming.
- Do not monkey-patch globals, prototypes, or third-party modules. If a change appears to require monkey-patching, stop and ask first.
- Prefer simple, easily removable code over premature abstractions. Do not introduce a new abstraction unless explicitly requested.
- Do not use comments inside the code unless asked. If you want to do it, review code and make it self-explanatory instead. XML documentation on the public API is the exception.
- Use a test-first approach for behavior changes. Name tests after observable behavior from the usage perspective, not implementation details.
- Treat questions, design discussions, and requests for opinions as read-only. Wait for explicit approval before editing files or running mutating commands.
- Never reverse a decision already agreed to (a requirement, a behaviour, a test that guards it) unless explicitly approved by that specific reversal. Ask user and explain tradeoffs.
- Plan to use subagents, when available, for independent, non-sequential work that can usefully run in parallel, such as research, repository exploration, focused implementation, verification, and review. Keep user interaction, cross-cutting decisions, and final synthesis in the main context. Ask for that usage before sending them. Don't start subagents with inherit context. Give subagents sufficient context and require concrete, evidence-backed findings so important details are not lost.
- Do not commit, push, open or edit pull requests, create branches or tags, rebase, reset, or otherwise modify Git history unless the user explicitly asks or a skill being run says so.
- Never add co-author lines (such as `Co-Authored-By`) or "Generated with" footers to commits and pull requests.
- Write commit messages and pull request descriptions for their reader, as the Emmett pull requests are written (for example event-driven-io/emmett#459 and #462). Start with what the reader or the library's user faced before, described as it was, with a concrete example. Then say what they get now, with a short usage snippet when the change has one, and what is left for later, with its issue. Write plain prose. Use a list only for separate cases, and a plain `Breaking changes:` line instead of headers; add headers only when a long description needs them. Say what the tests check when that tells the reader which behaviour is kept. Leave out process notes, such as what was verified, test counts or how the work was done. Link the issue it fixes (`Fixes #123`). Title it in the past tense with what the reader gets, for example "Ensured that a workflow with a separate inbox decides each input once".
- Explain, do not advocate. No overhype, filler words such as "robust", "seamless" or "comprehensive", or strawman: describe the previous state and the alternatives as they are, not exaggerated to make the change look better.
- Do not add manual line breaks inside Markdown paragraphs. Keep each paragraph on a single line and let the renderer or editor wrap it.

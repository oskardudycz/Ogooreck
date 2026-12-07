# Ogooreck for coding agents

[Ogooreck](../README.md) · [Business logic](business-logic.md) · [API](api-testing.md) · [Messaging](messaging.md) · [Telemetry](telemetry.md) · [Given / When / Then](given-when-then.md) · **Agents** · [Reference](reference.md)

An agent that only sees a test's output has little to go on when the test fails, hangs or runs slowly. The Ogooreck MCP server runs the tests for the agent and gives it the spans of each test, with the app's spans under each step, so the agent can see what happened instead of guessing from the code.

## Set up the MCP server

Install it as a dotnet tool:

```shell
dotnet tool install --global Ogooreck.Mcp
```

The MCP server reads TRX results to get the runner's outcomes, skipped tests, timings and failures outside a test, such as fixture cleanup errors. Spans explain what happened during the tests; they do not replace the runner's results.

The test projects need no extra package for this. VSTest has a TRX logger built in. On Microsoft.Testing.Platform, the server asks the test projects which TRX option they offer, with `dotnet test --help`, and passes `--report-trx` when they use the `Microsoft.Testing.Extensions.TrxReport` extension (MSTest, NUnit and TUnit bring it), or `--report-xunit-trx`, which xUnit v3 offers by itself. When no TRX option is offered by every project of the run, for example in a solution that mixes xUnit v3 without the extension and TUnit, the server reads the status, the counts and the failed tests from the `dotnet test` output, and the result says in `LostDetails` what is missing: the slowest tests, the span of each test, and the names of the passed and skipped tests. `ResultsFrom` names the source of the results. The server supplies the reporting flags for both runners; no reporting flags or file paths belong in the test code.

Then add the server to your agent's configuration, for example `.mcp.json` for Claude Code:

```json
{
  "mcpServers": {
    "ogooreck": { "command": "ogooreck-mcp" }
  }
}
```

The same for Codex in `.codex/config.toml`:

```toml
[mcp_servers.ogooreck]
command = "ogooreck-mcp"
```

And for OpenCode in `opencode.json`:

```json
{
  "$schema": "https://opencode.ai/config.json",
  "mcp": {
    "ogooreck": { "type": "local", "command": ["ogooreck-mcp"], "enabled": true }
  }
}
```

The server sets `OTEL_EXPORTER_OTLP_ENDPOINT` for the test run and receives the spans that Ogooreck [exports by itself](telemetry.md#see-your-test-runs-as-traces), so a test project with the app in process needs no setup. An app in its own process needs its export pointed at the tests, as described [there](telemetry.md#see-your-test-runs-as-traces).

## Find why a test fails

Start from the failure message and the spans. `ogooreck_test_run` runs a test project, or a whole solution, and returns each failed test with its message, the file and line of its When step, and the span id of its run. Tests that failed with the same message, thrown from the same place, come as one entry, with the other tests in `FailedTheSameWay`, so an app that doesn't start shows up as one failure, not one copy per test.

- **A failing test.** The message names the step, such as `When request POST /carts/{id}/checkout`, what it expected and what it found. `ogooreck_test_spans` shows the span tree of the test, so you see which request, handler or catch-up went wrong. `ogooreck_scenario_diagram` draws the steps and the messages they caused.
- **A flaky test.** Run it with `repeat` or `repeatFor` until it fails, and with `repeatUntil` to stop only at the failure you're after. `ogooreck_concurrent_spans`, given the span id of the failed run, lists what ran at the same time, in other tests too. Shared data, the real clock, two copies of the app on one consumer group, and a message without `traceparent` are the usual causes; [deterministic test data](given-when-then.md#deterministic-test-data) avoids most of them.
- **A hanging test.** Run it with `hangTimeout`, for example 0.5. The run stops once the tests have sent no span for that many seconds, and names the test that was running and the spans that never ended. A test without any Ogooreck span hung before its first step.
- **A slow test or run.** `ogooreck_test_run` lists the slowest tests, each with `SpanSeconds`, the part of its time its spans cover. `ogooreck_critical_path` shows the chain of spans that set the time, and the time no span covers, such as a build or a wait for a lock. `ogooreck_slowest_steps` lists the slowest steps, catch-ups, app starts and expectations. The usual causes are an app started for each test class instead of one shared fixture, a catch-up waiting for a consumer's next poll, and work without spans.
- **A test that passes here and fails in CI.** While Ogooreck exports spans it listens to every `ActivitySource`, which can change how some code behaves, so run the test with plain `dotnet test` too. For the CI run itself, read the spans its Collector wrote with `ogooreck_import_spans`, as [described here](telemetry.md#keep-the-traces-of-a-ci-run).

The [reference](reference.md#mcp-server-tools) lists all the tools.

## Teach agents to write Ogooreck tests

The Ogooreck package ships an [agent skill](https://agentskills.io), `skills/ogooreck-tests/SKILL.md`, that teaches agents to write and debug Ogooreck tests, with the samples from these docs. NuGet's [`dotnet-package-skills`](https://github.com/NuGet/Client.Tools/tree/main/dotnet-package-skills) tool copies the skills of your project's packages to where agents read them. Run it in the test project that references Ogooreck:

```shell
dotnet tool install --global dotnet-package-skills --prerelease
dotnet-package-skills install --destination .claude/skills
dotnet-package-skills install
```

The first `install` is for Claude Code, which reads `.claude/skills`; the second copies to `.agents/skills`, which Codex and OpenCode read. Run `install` again after you upgrade Ogooreck, so the skill matches the version you use.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Ogooreck.Assertions;

namespace Ogooreck.API;

/// <summary>The Given steps and the When step of a scenario.</summary>
public sealed class WhenApiSpecificationBuilder
{
    private const string WhenPhase = "When";

    private readonly Lazy<StartedHost> host;
    private readonly SpecificationSettings settings;
    private readonly TestStep[] given;
    private readonly TestStep when;
    private readonly TestCaller caller;
    private readonly IRunApp[] others;
    private readonly RunApps apps;

    internal WhenApiSpecificationBuilder(Lazy<StartedHost> host, SpecificationSettings settings, TestStep[] given,
        TestStep when, TestCaller caller)
    {
        this.host = host;
        this.settings = settings;
        this.given = given;
        this.when = when;
        this.caller = caller;
        others = [.. given.Append(when).Select(OnStep.AppOf).OfType<IRunApp>().Where(app => app.Settings != settings).Distinct()];
        apps = new RunApps(settings, [.. others.Select(app => app.Settings)]);
    }

    /// <summary>Runs the steps, then the expectations in order. The first failing expectation fails the test.</summary>
    /// <example>
    /// <code>
    /// await api.Given(PlaceOrder(cartId)).When(GetCart(cartId)).Then(ExpectResponse(OK));
    /// </code>
    /// </example>
    public Task Then(params Expectation[] expectations) => Then(expectations, CancellationToken.None);

    /// <summary>Runs the steps, then the expectations in order. Cancelling <paramref name="ct"/> ends with <see cref="OperationCanceledException"/>.</summary>
    /// <example>
    /// <code>
    /// await api.Given(PlaceOrder(cartId)).When(GetCart(cartId)).Then([ExpectResponse(OK)], ct);
    /// </code>
    /// </example>
    public async Task Then(Expectation[] expectations, CancellationToken ct)
    {
        if (SpecificationSettings.RunningStep is { } outerStep)
            throw new AssertionException(
                $"A Given/When/Then run started inside {outerStep}. Use On(otherApp, step) to run a step on another app in the same scenario.");
        using var run = Diagnostics.Start("Ogooreck Given/When/Then", Diagnostics.Runs)
            .Tag("code.function.name", caller.Test)
            .Tag(Diagnostics.TestCaseName, caller.Test)
            .Tag("code.file.path", caller.File)
            .Tag("code.line.number", caller.Line);
        SpecificationSettings.Running = settings;
        try
        {
            await Then(expectations, run, ct);
            run.Passed();
        }
        catch (Exception exception)
        {
            run.Fail(exception);
            throw;
        }
    }

    private async Task Then(Expectation[] expectations, Diagnostics run, CancellationToken ct)
    {
        for (var index = 0; index < given.Length; index++)
            if (given[index] is EventuallyStep)
                throw new AssertionException(
                    $"Given step {index + 1} {given[index].Kind}: Eventually(...) is allowed only as the When step; use the request without Eventually in Given.");

        var responses = new List<HttpResponseMessage>();
        var steps = new List<RecordedStep>();
        var telemetry = new TestTelemetry(settings);
        var (firstPhase, firstStep) = given.Length > 0 ? ("Given step 1", given[0]) : (WhenPhase, when);
        ThrowIfCancelledBefore(firstPhase, ct);
        var started = await Before(run, $"{firstPhase} {firstStep.Kind}", ct);
        await StartOthers(run, $"{firstPhase} {firstStep.Kind}", ct);

        var scenario = new List<string>();
        if (given.Length > 0)
        {
            using var givenSpan = Diagnostics.Start("Given", null, run);
            for (var index = 0; index < given.Length; index++)
            {
                var step = given[index];
                var phase = $"Given step {index + 1}";
                var (response, where, _, _) = await Run(step, phase, started, responses, steps, telemetry, [], _ => false, _ => [], givenSpan, ct);

                if (response is not null && !step.MayFail && (int)response.StatusCode >= 400)
                    throw new AssertionException(
                        $"{where} failed with {ApiSpecification.Describe(response.StatusCode)}, but a Given request must succeed; wrap it in Attempt(...) if it may fail. Body: {await response.Content.ReadAsStringAsync(ct)}");
                scenario.Add($"  {index + 1}. {where[(phase.Length + 1)..]}");
            }
        }

        try
        {
            await WhenThen(expectations, run, started, responses, steps, telemetry, ct);
        }
        catch (AssertionException failure) when (scenario.Count > 0 || failure.Message.Contains('\n'))
        {
            var lines = failure.Message.ReplaceLineEndings().Split(Environment.NewLine);
            var details = lines.Skip(1).Select(line => line.Length == 0 ? line : $"  {line}");
            string[] given = scenario.Count > 0 ? ["Given:", .. scenario] : [];
            var message = string.Join(Environment.NewLine, [.. given, lines[0], .. details]);
            throw failure.InnerException is { } cause ? new AssertionException(message, cause) : new AssertionException(message);
        }
    }

    private async Task WhenThen(Expectation[] expectations, Diagnostics run, StartedHost started,
        List<HttpResponseMessage> responses, List<RecordedStep> steps, TestTelemetry telemetry, CancellationToken ct)
    {
        await telemetry.TakeBaseline(ct);

        var eventually = when is EventuallyStep;
        var responseExpectations = eventually ? expectations.Where(expectation => expectation.ChecksResponse).ToArray() : [];
        var expectedFailures = expectations.Select(expectation => expectation.ExpectsFailure).OfType<Func<ConsumerReport, bool>>().ToArray();
        var (whenResponse, whenWhere, whenTraceId, whenCatchUp) = await Run(when, WhenPhase, started, responses, steps, telemetry, responseExpectations,
            report => expectedFailures.Any(expected => expected(report)), where => telemetry.CatchUpsFor(expectations, where), run, ct);
        var outcome = new Outcome(whenResponse, whenWhere, when.Kind, settings.Json ?? started.Json, whenTraceId,
            apps.Recordings, telemetry, settings.Deadline, settings.Clock, ct)
        {
            Failures = whenCatchUp.Failures,
            Skips = whenCatchUp.Skips,
            Context = ThenContext(responses, steps, whenTraceId, settings.Json ?? started.Json, ct)
        };

        using var then = Diagnostics.Start("Then", null, run);
        for (var index = 0; index < expectations.Length; index++)
        {
            if (ct.IsCancellationRequested)
                throw new OperationCanceledException(
                    $"Then was cancelled before expectation {index + 1} of {expectations.Length} ran.", ct);
            if (eventually && expectations[index].ChecksResponse)
                continue;
            using (Diagnostics.Start($"expectation {index + 1}", Diagnostics.Expectations, then))
                await expectations[index].Verify(outcome);
        }
    }

    private StepContext ThenContext(IEnumerable<HttpResponseMessage> responses, IEnumerable<RecordedStep> steps, ActivityTraceId traceId,
        JsonSerializerOptions json, CancellationToken ct) =>
        new(responses.ToArray(), steps.ToArray(), "Then", $"00-{traceId}-{ActivitySpanId.CreateRandom()}-01", settings.Publishing,
            settings.AppendingToStream, json, settings.Clock, ct);

    private Task<StartedHost> Before(Diagnostics run, string firstStep, CancellationToken ct) =>
        StartApp(host, settings, run, firstStep, ct);

    private async Task StartOthers(Diagnostics run, string firstStep, CancellationToken ct)
    {
        foreach (var other in others)
            await StartApp(other.Host, other.Settings, run, firstStep, ct);
    }

    private static async Task<StartedHost> StartApp(Lazy<StartedHost> appHost, SpecificationSettings appSettings,
        Diagnostics run, string firstStep, CancellationToken ct)
    {
        if (appHost.IsValueCreated && appSettings.Started)
            return appHost.Value;

        using var before = Diagnostics.Start("Before", Diagnostics.Starts, run);
        StartedHost started;
        if (appHost.IsValueCreated)
            started = appHost.Value;
        else
            using (var startingApp = Diagnostics.Start("start app", null, before))
                try
                {
                    started = appHost.Value;
                }
                catch (Exception exception)
                {
                    startingApp.Fail(exception);
                    throw;
                }
        await appSettings.EnsureStarted(firstStep, appSettings.Json ?? started.Json, before, ct);
        return started;
    }

    private static void ThrowIfCancelledBefore(string phase, CancellationToken ct)
    {
        if (ct.IsCancellationRequested)
            throw new OperationCanceledException(
                $"Then was cancelled before {(phase == WhenPhase ? "the When step" : phase)} started.", ct);
    }

    private async Task<(HttpResponseMessage? Response, string Where, ActivityTraceId TraceId, StepCatchUp CatchUp)> Run(TestStep step,
        string phase, StartedHost started, List<HttpResponseMessage> responses, List<RecordedStep> steps, TestTelemetry telemetry,
        Expectation[] responseExpectations, Func<ConsumerReport, bool> expectedFailure, Func<Func<string>, IEnumerable<ICatchUp>> stepCatchUps,
        Diagnostics parent, CancellationToken ct)
    {
        ThrowIfCancelledBefore(phase, ct);

        var phaseTag = phase == WhenPhase ? "when" : "given";

        var traceId = default(ActivityTraceId);
        HttpRequestMessage? lastRequest = null;
        StepHandler? sending = null;
        HttpResponseMessage? response = null;
        var recorded = new RecordedStep(phase, apps.Recordings, telemetry, settings.Clock);
        string Where() => WhereOf(phase, step, sending?.LastRequest ?? lastRequest);
        using var catchUp = new StepCatchUp(settings, apps, settings.Json ?? started.Json, expectedFailure, Where, ct);

        async Task<HttpResponseMessage?> Send(CancellationToken token)
        {
            traceId = ActivityTraceId.CreateRandom();
            telemetry.Add(traceId);
            recorded.TraceId = traceId;
            var traceparent = $"00-{traceId}-{ActivitySpanId.CreateRandom()}-01";
            var app = OnStep.AppOf(step);
            var stepHost = app?.Host.Value ?? started;
            var stepSettings = app?.Settings ?? settings;
            var (client, handler) = stepHost.CreateStepClient(traceparent, recorded, token);
            sending = handler;
            using (client)
            {
                SpecificationSettings.RunningStep = $"{phase} {step.Kind}";
                try
                {
                    return await step.Run(client,
                        new StepContext(responses.ToArray(), steps.ToArray(), $"{phase} {step.Kind}", traceparent, stepSettings.Publishing,
                            stepSettings.AppendingToStream, stepSettings.Json ?? stepHost.Json, settings.Clock, token),
                        token);
                }
                finally
                {
                    SpecificationSettings.RunningStep = null;
                    lastRequest = handler.LastRequest;
                }
            }
        }

        async Task<HttpResponseMessage?> SendEventually(CancellationToken token)
        {
            var firstAttempt = settings.Clock.GetTimestamp();
            for (var attempt = 1; ; attempt++)
            {
                var sent = (await Send(token))!;
                token.ThrowIfCancellationRequested();
                var attemptOutcome = new Outcome(sent, Where(), step.Kind, settings.Json ?? started.Json, traceId,
                    apps.Recordings, telemetry, settings.Deadline, settings.Clock, ct)
                {
                    Context = ThenContext([.. responses, sent], [.. steps, recorded], traceId, settings.Json ?? started.Json, ct)
                };
                var failure = await ResponseFailureOf(responseExpectations, attemptOutcome);
                if (failure is null)
                    return sent;
                token.ThrowIfCancellationRequested();
                if (settings.Clock.GetElapsedTime(firstAttempt) >= settings.Deadline)
                    throw new AssertionException(
                        $"{Where()}: the response expectations still failed when the deadline of {settings.Deadline} passed, after {attempt} attempts. Last response: {ApiSpecification.Describe(sent.StatusCode)}. Body: {await sent.Content.ReadAsStringAsync(token)}. The last failure: {failure.Message}",
                        failure);
                await Task.Delay(Waiting.PollInterval, settings.Clock, token);
            }
        }

        try
        {
            using var span = Diagnostics.Start(phase, null, parent, phaseTag);
            using (Diagnostics.Measure(Diagnostics.Steps, phaseTag))
                try
                {
                    await catchUp.RunStep(async token =>
                        response = step is EventuallyStep ? await SendEventually(token) : await Send(token), Where);
                }
                finally
                {
                    span.Rename(Where()).Tag("ogooreck.step.trace_id", traceId.ToString());
                }

            if (response is not null)
                responses.Add(response);
            steps.Add(recorded);

            using (var catchingUp = Diagnostics.Start("catch-up", Diagnostics.CatchUps, span, phaseTag))
                try
                {
                    await catchingUp.Within(() => catchUp.AfterStep(Where(), [.. stepCatchUps(Where)]));
                    if (catchUp.Skipped is { Length: > 0 } skipped)
                        catchingUp.Tag("ogooreck.catch_up.skipped", skipped);
                }
                catch (Exception exception) when (!ct.IsCancellationRequested)
                {
                    catchingUp.Fail(exception);
                    throw;
                }
            return (response, Where(), traceId, catchUp);
        }
        catch (Exception exception) when (ct.IsCancellationRequested)
        {
            var message = catchUp.StepFinished
                ? $"Then was cancelled while waiting for catch-up after the {Where()}."
                : $"Then was cancelled while the {Where()} was running.";
            if (exception is not OperationCanceledException)
                message += $" The step also failed: {exception.Message}";
            throw new OperationCanceledException(message, exception, ct);
        }
    }

    private static async Task<Exception?> ResponseFailureOf(Expectation[] responseExpectations, Outcome outcome)
    {
        foreach (var expectation in responseExpectations)
        {
            try
            {
                await expectation.Verify(outcome);
            }
            catch (Exception exception) when (!outcome.CancellationToken.IsCancellationRequested)
            {
                return exception;
            }
        }

        return null;
    }

    private static string WhereOf(string phase, TestStep step, HttpRequestMessage? request) =>
        request is null ? $"{phase} {step.Kind}" : $"{phase} {step.Kind} {ApiSpecification.Describe(request)}";
}

internal readonly record struct TestCaller(string Test, string File, int Line)
{
    public static TestCaller Of(StackFrame caller, string method, string file, int line)
    {
        var type = caller.GetMethod()!.DeclaringType!;
        while (type.DeclaringType is not null && type.IsDefined(typeof(CompilerGeneratedAttribute), false))
            type = type.DeclaringType;
        return new($"{type.FullName}.{method}", file, line);
    }
}

namespace Ogooreck.API;

internal interface IRunApp
{
    public Lazy<StartedHost> Host { get; }

    public SpecificationSettings Settings { get; }
}

internal sealed class OnStep(IRunApp app, TestStep step): TestStep
{
    public IRunApp App => app;

    internal override bool MayFail => step.MayFail;

    internal override string Kind => step.Kind;

    internal override Task<HttpResponseMessage?> Run(HttpClient client, StepContext context, CancellationToken ct) =>
        step.Run(client, context, ct);

    public static IRunApp? AppOf(TestStep step) =>
        step switch
        {
            OnStep on => on.App,
            AttemptStep attempt => AppOf(attempt.Step),
            WithoutCatchUpStep without => AppOf(without.Step),
            _ => null
        };
}

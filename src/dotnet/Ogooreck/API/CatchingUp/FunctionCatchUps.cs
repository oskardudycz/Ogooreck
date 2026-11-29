namespace Ogooreck.API;

internal sealed class FunctionCatchUp(Func<CancellationToken, Task> catchUp): ICatchUp
{
    public Task CatchUp(CatchUpContext context) => catchUp(context.Token);
}

internal sealed class FunctionTracker(Func<Func<CancellationToken, Task>, CancellationToken, Task> aroundStep): IStepTracker
{
    public Task Track(Func<CancellationToken, Task> step, CatchUpContext context) => aroundStep(step, context.Token);
}

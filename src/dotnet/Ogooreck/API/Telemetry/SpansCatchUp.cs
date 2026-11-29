namespace Ogooreck.API;

internal sealed class SpansCatchUp(InProcessTelemetry source, TestTelemetry telemetry, Func<string> where): ICatchUp
{
    public async Task CatchUp(CatchUpContext context)
    {
        var consumer = $"spans of the {where()}";
        while (true)
        {
            var changed = source.Changed;
            var open = source.Open().Where(span => telemetry.Traces(span.TraceId)).Select(span => span.Name).ToList();
            if (open.Count == 0)
            {
                context.CaughtUp(consumer);
                return;
            }

            context.NotCaughtUp(consumer, $"{open.Count} open: {string.Join(", ", open)}");
            await changed.WaitAsync(context.Token);
        }
    }
}

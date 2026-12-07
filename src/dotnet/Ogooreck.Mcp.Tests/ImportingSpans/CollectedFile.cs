using Ogooreck.Mcp.Tests.Fixtures;
using Xunit;

namespace Ogooreck.Mcp.Tests.ImportingSpans;

public sealed class CollectedFile: IAsyncLifetime
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("ogooreck-mcp-collected-");

    public string Path => System.IO.Path.Combine(directory.FullName, "collected.pb");

    public async ValueTask InitializeAsync() =>
        await File.WriteAllBytesAsync(Path, await Collector.SpansOfAFixtureRunAnd(SpanWithAMapAttributeAndAnEvent),
            TestContext.Current.CancellationToken);

    public ValueTask DisposeAsync()
    {
        directory.Delete(true);
        return default;
    }

    private const string SpanWithAMapAttributeAndAnEvent = """
        {"resourceSpans":[{"scopeSpans":[{"scope":{"name":"own"},"spans":[{
          "traceId":"5b8efff798038103d269b633813fc60c","spanId":"eee19b7ec3c1b174","name":"own map work","kind":1,
          "startTimeUnixNano":"1000","endTimeUnixNano":"2000",
          "events":[{"timeUnixNano":"1500","name":"own step","droppedAttributesCount":1,
            "attributes":[{"key":"own.step","value":{"stringValue":"first"}}]}],
          "attributes":[
            {"key":"own.map","value":{"kvlistValue":{"values":[{"key":"a","value":{"stringValue":"b"}}]}}},
            {"key":"own.name","value":{"stringValue":"kept"}}]}]}]}]}
        """;
}

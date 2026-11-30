using Ogooreck.API;
using Xunit;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Tests.API.Plugins;

public class AppendingPluginTests
{
    private readonly CancellationToken ct = TestContext.Current.CancellationToken;

    private static ApiSpecification Api() => For(() => Task.FromResult(new Uri("http://localhost")));

    [Fact]
    public async Task AppendingThroughAPlugin_SavesTheEvents()
    {
        var events = new List<object>();
        await using var api = Api().Use(new Appender("first", events));

        await api.Given().When(AppendToStream("cart", "opened")).Then([], ct);

        Assert.Equal(["first", "opened"], events);
    }

    [Fact]
    public async Task ReplacingAnAppendingPlugin_ReplacesItsAppendFunction()
    {
        var events = new List<object>();
        var first = new Appender("first", events);
        await using var api = Api().Use(first).Use(new Appender("replacement", events, first.Origin));

        await api.Given().When(AppendToStream("cart", "opened")).Then([], ct);

        Assert.Equal(["replacement", "opened"], events);
    }

    [Fact]
    public async Task AppendingThroughASecondPlugin_Fails()
    {
        var events = new List<object>();
        await using var api = Api().Use(new Appender("first", events));

        var error = Assert.Throws<InvalidOperationException>(() => api.Use(new Appender("second", events)));

        Assert.Contains("Appender already did", error.Message);
    }

    [Fact]
    public async Task AppendingThroughAPluginAfterADirectFunction_Fails()
    {
        await using var api = Api().AppendingToStream((_, _) => Task.CompletedTask);

        var error = Assert.Throws<InvalidOperationException>(() => api.Use(new Appender("plugin", [])));

        Assert.Contains("a direct AppendingToStream(...) call already did", error.Message);
    }

    private sealed class Appender(string name, List<object> events, object? origin = null): IDerivedPlugin
    {
        public object Origin { get; } = origin ?? new object();

        public void Register(SpecificationPluginRegistration registration) => registration.AppendingToStream((request, _) =>
        {
            events.Add(name);
            events.AddRange(request.Events);
            return Task.CompletedTask;
        });
    }
}

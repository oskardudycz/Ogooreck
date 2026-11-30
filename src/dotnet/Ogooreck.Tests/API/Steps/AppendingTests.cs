using System.Diagnostics;
using Ogooreck.API;
using Ogooreck.Assertions;
using Xunit;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Tests.API.Steps;

public class AppendingTests
{
    private readonly CancellationToken ct = TestContext.Current.CancellationToken;

    private static ApiSpecification Api() => For(() => Task.FromResult(new Uri("http://localhost")));

    [Fact]
    public async Task AppendingWithoutAnAppendFunction_FailsSayingHowToConfigureIt()
    {
        await using var api = Api();

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given().When(AppendToStream(Guid.NewGuid(), "event")).Then([], ct));

        Assert.Equal(
            "When append to stream: AppendToStream(...) needs an append function, but none is configured; configure it with AppendingToStream((request, ct) => ...).",
            error.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AppendingEvents_PassesTheStreamEventsAndTraceToTheStore(bool stringId)
    {
        AppendToStreamRequest? appended = null;
        string? traceparent = null;
        await using var api = Api().AppendingToStream((request, token) =>
        {
            token.ThrowIfCancellationRequested();
            appended = request;
            traceparent = Activity.Current!.Id;
            return Task.CompletedTask;
        });
        var id = Guid.NewGuid();
        var step = stringId ? AppendToStream(id.ToString(), "opened", "confirmed") : AppendToStream(id, "opened", "confirmed");

        await api.Given().When(step).Then([], ct);

        Assert.Equal(stringId ? (object)id.ToString() : id, appended!.StreamId);
        Assert.Equal(["opened", "confirmed"], appended.Events);
        Assert.Equal(appended.Traceparent.Split('-')[1], traceparent!.Split('-')[1]);
    }

    [Fact]
    public async Task AppendingInGivenAndWhen_RunsInOrderWithSeparateTraces()
    {
        var requests = new List<AppendToStreamRequest>();
        await using var api = Api().AppendingToStream((request, _) =>
        {
            requests.Add(request);
            return Task.CompletedTask;
        });
        var id = Guid.NewGuid();

        await api.Given(AppendToStream(id, "opened"))
            .When(AppendToStream(id, "confirmed"))
            .Then([], ct);

        Assert.Equal(["opened"], requests[0].Events);
        Assert.Equal(["confirmed"], requests[1].Events);
        Assert.NotEqual(requests[0].Traceparent.Split('-')[1], requests[1].Traceparent.Split('-')[1]);
    }

    [Fact]
    public async Task AppendThatFails_StopsTheScenario()
    {
        var whenRan = false;
        await using var api = Api().AppendingToStream((_, _) => throw new InvalidOperationException("store unavailable"));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            api.Given(AppendToStream("cart", "opened"))
                .When(Action(_ =>
                {
                    whenRan = true;
                    return Task.CompletedTask;
                }))
                .Then([], ct));

        Assert.Equal("store unavailable", error.Message);
        Assert.False(whenRan);
    }

    [Fact]
    public async Task SettingASecondAppendFunction_Fails()
    {
        await using var api = Api().AppendingToStream((_, _) => Task.CompletedTask);

        var error = Assert.Throws<InvalidOperationException>(() => api.AppendingToStream((_, _) => Task.CompletedTask));

        Assert.Contains("a specification has one append function", error.Message);
    }

    [Fact]
    public async Task SettingTheAppendFunctionAfterTheFirstStep_Fails()
    {
        await using var api = Api();
        await api.Given().When(Action(_ => Task.CompletedTask)).Then([], ct);

        var error = Assert.Throws<InvalidOperationException>(() => api.AppendingToStream((_, _) => Task.CompletedTask));

        Assert.Contains("configuration must happen before the first step", error.Message);
    }
}

using Ogooreck.API;
using Xunit;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Api.Tests.API.Steps;

public class AppendingTests
{
    private readonly CancellationToken ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task With_InheritsTheAppendFunctionAndCanReplaceItForTheVariantOnly()
    {
        var appended = new List<string>();
        await using var api = For<Program>().AppendingToStream((_, _) =>
        {
            appended.Add("app");
            return Task.CompletedTask;
        });
        await using var inherited = api.With(spec => spec);
        await using var replaced = api.With(spec => spec.AppendingToStream((_, _) =>
        {
            appended.Add("variant");
            return Task.CompletedTask;
        }));

        await inherited.Given().When(AppendToStream("cart", "opened")).Then([], ct);
        await replaced.Given().When(AppendToStream("cart", "opened")).Then([], ct);
        await api.Given().When(AppendToStream("cart", "opened")).Then([], ct);

        Assert.Equal(["app", "variant", "app"], appended);
    }

    [Fact]
    public async Task WithNewApp_KeepsTheAppendFunction()
    {
        var appended = new List<object>();
        await using var api = For<Program>().AppendingToStream((request, _) =>
        {
            appended.AddRange(request.Events);
            return Task.CompletedTask;
        });
        await using var separate = api.WithNewApp(spec => spec);

        await separate.Given().When(AppendToStream("cart", "opened")).Then([], ct);

        Assert.Equal(["opened"], appended);
    }

    [Fact]
    public async Task ASecondAppendFunction_IsRejected()
    {
        await using var api = For<Program>().AppendingToStream((_, _) => Task.CompletedTask);

        Assert.Throws<InvalidOperationException>(() => api.AppendingToStream((_, _) => Task.CompletedTask));
    }

    [Fact]
    public async Task AppendingAfterTheFirstStep_IsRejected()
    {
        await using var api = For<Program>();
        await api.Given().When(Action(_ => Task.CompletedTask)).Then([], ct);

        Assert.Throws<InvalidOperationException>(() => api.AppendingToStream((_, _) => Task.CompletedTask));
    }
}

using System.Net.Http.Json;
#region ApiUsings

using Ogooreck.API;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.API.ApiSpecification;

#endregion

namespace Ogooreck.Api.Tests.API.Responses;

public class Tests: IClassFixture<ApiSpecification<Program>>
{
    private readonly ApiSpecification<Program> API;
    public Tests(ApiSpecification<Program> api) => API = api;

    [Fact]
    public Task ListingProducts_RespondsWithOk()
    {
        var ct = TestContext.Current.CancellationToken;

        return API.Given()
            .When(Request(client => client.GetAsync("/api/products", ct)))
            .Then([ExpectResponse(OK)], ct);
    }


    [Fact]
    public Task RegisteringAProduct_RespondsWithCreated()
    {
        var ct = TestContext.Current.CancellationToken;

        return API.Given()
            .When(Request(client => client.PostAsJsonAsync("/api/products",
                new RegisterProductRequest("abc-123", "Ogooreck"), ct)))
            .Then([ExpectResponse(Created,
                Location(l => l.StartsWith("/api/products/")))], ct);
    }

    [Fact]
    public Task ReadingARegisteredProductThroughAClassFixture_ShowsIt() =>
        API.Given(Request(client => client.PostAsJsonAsync("/api/products",
                new RegisterProductRequest("xunit-v3", "Product"), TestContext.Current.CancellationToken)))
            .When(Request((client, ctx) => client.GetAsync($"/api/products/{ctx.CreatedId<Guid>()}", TestContext.Current.CancellationToken)))
            .Then([ExpectResponse(OK, Body(new { sku = "xunit-v3", name = "Product" }))],
                TestContext.Current.CancellationToken);

    [Fact]
    public async Task RegisteringAProductWithoutJsonConfiguration_UsesTheDefaults()
    {
        var api = API;

        await api.Given(Request(client => client.PostAsJsonAsync("/api/products",
                new RegisterProductRequest("json-default", "Default"), TestContext.Current.CancellationToken)))
            .When(Request((client, ctx) => client.GetAsync($"/api/products/{ctx.CreatedId<Guid>()}", TestContext.Current.CancellationToken)))
            .Then([ExpectResponse(OK, Body(new { sku = "json-default", name = "Default" }))], TestContext.Current.CancellationToken);
    }
}

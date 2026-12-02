using System.Net.Http.Json;
using Ogooreck.API;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Mcp.XunitFixture;

public class ProductTests
{
    [Fact]
    public async Task RegisteringAProduct_RespondsWithCreated()
    {
        await using var api = For<Program>();

        await api.Given()
            .When(RegisterProduct())
            .Then([ExpectResponse(Created)], TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task RegisteringAProduct_RespondsWithOk()
    {
        await using var api = For<Program>();

        await api.Given()
            .When(RegisterProduct())
            .Then([ExpectResponse(OK)], TestContext.Current.CancellationToken);
    }

    private static TestStep RegisterProduct() =>
        Request(client => client.PostAsJsonAsync("/api/products",
            new RegisterProductRequest($"xunit-{Guid.NewGuid()}", "Ogooreck"), TestContext.Current.CancellationToken));
}

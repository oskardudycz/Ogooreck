using Microsoft.AspNetCore.Hosting;
using Ogooreck.API;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Mcp.Fixture;

public class AppThatDoesNotStartTests
{
    [Fact(Explicit = true)]
    public async Task ReadingTheProducts_RespondsWithOk()
    {
        await using var api = AppThatDoesNotStart();

        await api.Given()
            .When(Get("/api/products"))
            .Then([ExpectResponse(OK)], TestContext.Current.CancellationToken);
    }

    [Fact(Explicit = true)]
    public async Task ReadingTheProductsTwice_RespondsWithOk()
    {
        await using var api = AppThatDoesNotStart();

        await api.Given(Get("/api/products"))
            .When(Get("/api/products"))
            .Then([ExpectResponse(OK)], TestContext.Current.CancellationToken);
    }

    private static ApiSpecification<Program> AppThatDoesNotStart() =>
        For<Program>(factory => factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(_ => throw new InvalidOperationException("No connection string named 'products'."))));
}

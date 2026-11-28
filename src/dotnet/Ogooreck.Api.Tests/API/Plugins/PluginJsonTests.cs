using System.Text.Json;
using Ogooreck.API;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.Api.Tests.Fixtures.ShopRequests;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Api.Tests.API.Plugins;

public class PluginJsonTests
{
    private readonly CancellationToken ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task PluginSerializingWithTheRegistrationsJson_UsesTheAppsRequestOptions()
    {
        var read = new List<JsonSerializerOptions>();
        await using var api = new ApiSpecification<Program>().Use(ReadingJson(read));

        await api.Given().When(GetCart(Guid.NewGuid())).Then([ExpectResponse(NotFound)], ct);

        Assert.Equal("\"Open\"", JsonSerializer.Serialize(CartStatus.Open, Assert.Single(read)));
    }

    [Fact]
    public async Task PluginSerializingWithTheRegistrationsJson_UsesTheSpecificationsJson_WhenItIsSet()
    {
        var read = new List<JsonSerializerOptions>();
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
        await using var api = new ApiSpecification<Program>().Use(ReadingJson(read)).Json(options);

        await api.Given().When(GetCart(Guid.NewGuid())).Then([ExpectResponse(NotFound)], ct);

        Assert.Same(options, Assert.Single(read));
    }

    private static JsonReadingPlugin ReadingJson(List<JsonSerializerOptions> read) => new(read);

    private sealed class JsonReadingPlugin(List<JsonSerializerOptions> read): ISpecificationPlugin
    {
        public void Register(SpecificationPluginRegistration registration) =>
            registration.CatchUp(_ =>
            {
                read.Add(registration.Json);
                return Task.CompletedTask;
            });
    }
}

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Ogooreck.API;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.Api.Tests.Fixtures.ShopRequests;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Api.Tests.API.Telemetry;

public class AppOwnExportTests
{
    private readonly CancellationToken ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task HostThatReplacesTheAppsFactory_StartsTheAppWithItsOwnExportSetLikeTheDefaultHost()
    {
        var settings = new List<string?>();
        await using var defaultHost = new ApiSpecification<Program>().Use(new ReadingTheExportSetting(settings));
        await using var replacedHost = new ReplacedFactoryApi(new ReadingTheExportSetting(settings));

        await defaultHost.Given().When(GetCart(Guid.NewGuid())).Then([ExpectResponse(NotFound)], ct);
        await replacedHost.Given().When(GetCart(Guid.NewGuid())).Then([ExpectResponse(NotFound)], ct);

        Assert.Equal(2, settings.Count);
        Assert.NotNull(settings[0]);
        Assert.Equal(settings[0], settings[1]);
    }

    private sealed class ReplacedFactoryApi(ISpecificationPlugin plugin)
        : ApiSpecification<Program>(_ => new WebApplicationFactory<Program>(), spec => spec.Use(plugin));

    private sealed class ReadingTheExportSetting(List<string?> settings): ISpecificationPlugin
    {
        public void Register(SpecificationPluginRegistration registration) =>
            registration.CatchUp(_ =>
            {
                settings.Add(registration.AppServices.GetRequiredService<IConfiguration>()["OTEL_SDK_DISABLED"]);
                return Task.CompletedTask;
            });
    }
}

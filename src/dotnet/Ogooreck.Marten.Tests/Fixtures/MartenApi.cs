using Marten;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Ogooreck.API;

namespace Ogooreck.Marten.Tests.Fixtures;

public class MartenApi: ApiSpecification<Program>
{
    private MartenApi(PostgresDatabase database, bool asyncDaemon, ISpecificationPlugin plugin, Action<StoreOptions>? configure) : base(
        HostFor(database.ConnectionString, asyncDaemon, configure), spec => spec.Use(plugin))
    { }

    public MartenApi(PostgresDatabase database) : this(database, asyncDaemon: true, EventStore.Marten, null) { }

    public static MartenApi WithoutDaemon(PostgresDatabase database) =>
        new(database, asyncDaemon: false, EventStore.Marten, null);

    public static MartenApi WithProjections(PostgresDatabase database, Action<StoreOptions> configure, MartenPlugin? plugin = null) =>
        new(database, asyncDaemon: true, plugin ?? EventStore.Marten, configure);

    private static Func<WebApplicationFactory<Program>, WebApplicationFactory<Program>> HostFor(string connectionString,
        bool asyncDaemon, Action<StoreOptions>? configure)
    {
        var schema = $"shop_{Guid.NewGuid():N}";
        return factory => factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Marten", connectionString);
            builder.UseSetting("Marten:Schema", schema);
            builder.UseSetting("Marten:AsyncDaemon", asyncDaemon.ToString());
            if (configure is not null)
                builder.ConfigureTestServices(services => services.ConfigureMarten(configure));
        });
    }
}

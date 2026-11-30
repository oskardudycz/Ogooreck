using JasperFx.Events;
using Marten;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Ogooreck.API;
using Ogooreck.Marten.Tests.Fixtures;
using Ogooreck.Sample.Marten.Events;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.API.ApiSpecification;
using static Ogooreck.Marten.Tests.Fixtures.ShopRequests;

namespace Ogooreck.Marten.Tests.Appending;

public class EventSetupTests(ShopApi shop, PostgresDatabase database): IClassFixture<ShopApi>
{
    private readonly Guid cartId = Guid.NewGuid();
    private readonly CancellationToken ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task AppendingThroughTheAppsOwnEventStore_KeepsTheMartenPluginRecording()
    {
        await using var api = shop.WithNewApp(
            factory => factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                services.AddScoped<IStreamAppender>(provider =>
                    new GiftAppender(provider.GetRequiredService<IDocumentStore>(), cartId)))),
            spec => spec);

        await api.Given(AppendToStream(cartId, new ProductAdded(cartId, "socks")))
            .When(GetCart(cartId))
            .Then([
                ExpectResponse(OK, Body(new { products = new[] { "socks", "gift" } }))
            ], ct);
    }

    [Fact]
    public Task AppendingEventsInGiven_LeavesThemOutOfTheWhenStepsEvents() =>
        shop.Given(AppendToStream(cartId, new ProductAdded(cartId, "socks")))
            .When(GetCart(cartId))
            .Then([ExpectNothingAppended()], ct);

    #region MartenAppendSetup

    [Fact]
    public Task AppendingProductsInGiven_ShowsThemInTheCartProjection() =>
        shop.Given(AppendToStream(cartId,
                new ProductAdded(cartId, "socks"),
                new ProductAdded(cartId, "shoes")))
            .When(GetCart(cartId))
            .Then([
                ExpectResponse(OK,
                    Body(new { products = new[] { "socks", "shoes" } }))
            ], ct);

    [Fact]
    public Task CheckingOutAfterAppendingAProduct_AppendsOnlyItsOwnEvents() =>
        shop.Given(AppendToStream(cartId, new ProductAdded(cartId, "socks")))
            .When(CheckOut(cartId))
            .Then([
                ExpectAppended(new CartConfirmed(cartId), new OrderPlaced(cartId))
            ], ct);

    #endregion

    [Fact]
    public async Task AppendingThroughACustomAppender_KeepsRecordingAndProjectionCatchUp()
    {
        await using var api = shop.With(spec => spec
            .AppendingToStreamWith<IDocumentStore>(async (store, request, token) =>
            {
                await using var session = store.LightweightSession();
                session.SetHeader("traceparent", request.Traceparent);
                session.Events.Append((Guid)request.StreamId, request.Events);
                session.Events.Append((Guid)request.StreamId,
                    new ProductAdded(cartId, "gift"));
                await session.SaveChangesAsync(token);
            }));

        await api.Given(AppendToStream(cartId, new ProductAdded(cartId, "socks")))
            .When(GetCart(cartId))
            .Then([
                ExpectResponse(OK,
                    Body(new { products = new[] { "socks", "gift" } }))
            ], ct);
    }

    [Fact]
    public Task AppendingEventsInWhen_RecordsThemInOrder() =>
        shop.Given()
            .When(AppendToStream(cartId,
                new ProductAdded(cartId, "socks"),
                new ProductAdded(cartId, "shoes")))
            .Then([ExpectAppended(
                new ProductAdded(cartId, "socks"),
                new ProductAdded(cartId, "shoes"))], ct);

    [Fact]
    public Task AppendingToAnExistingStream_ExtendsItsProjection() =>
        shop.Given(
                AppendToStream(cartId, new ProductAdded(cartId, "socks")),
                AppendToStream(cartId, new ProductAdded(cartId, "shoes")))
            .When(GetCart(cartId))
            .Then([ExpectResponse(OK,
                Body(new { products = new[] { "socks", "shoes" } }))], ct);

    [Fact]
    public async Task AppendingToAStringStream_RecordsTheEvents()
    {
        await using var api = For<Program>(factory => factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:Marten", database.ConnectionString)
            .UseSetting("Marten:Schema", $"shop_{Guid.NewGuid():N}")
            .UseSetting("Marten:AsyncDaemon", "false")
            .ConfigureServices(services => services.ConfigureMarten(options =>
            {
                options.Projections.All.Clear();
                options.Events.StreamIdentity = StreamIdentity.AsString;
            })))).Use(EventStore.Marten);

        await api.Given(AppendToStream("cart-123", new ProductAdded(cartId, "socks")))
            .When(AppendToStream("cart-123", new ProductAdded(cartId, "shoes")))
            .Then([ExpectAppended(new ProductAdded(cartId, "shoes"))], ct);
    }

    private sealed class GiftAppender(IDocumentStore store, Guid cartId): IStreamAppender
    {
        public async Task AppendToStream(AppendToStreamRequest request, CancellationToken ct)
        {
            await using var session = store.LightweightSession();
            session.SetHeader("traceparent", request.Traceparent);
            session.Events.Append((Guid)request.StreamId, request.Events);
            session.Events.Append((Guid)request.StreamId, new ProductAdded(cartId, "gift"));
            await session.SaveChangesAsync(ct);
        }
    }
}

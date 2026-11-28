using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Ogooreck.API;
using Xunit;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Api.Tests.API.Steps;

public class CustomPublishingAndAppendingTests
{
    private readonly CancellationToken ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task PublishingWith_GivesEachBatchItsOwnAsyncScope()
    {
        var seen = new List<(Guid Publisher, PublishRequest Request)>();
        var disposed = new List<Guid>();
        await using var api = For<Program>(factory => factory.WithWebHostBuilder(builder =>
                builder.ConfigureServices(services => services.AddScoped(_ => new AppPublisher(seen, disposed)))))
            .PublishingWith<AppPublisher>((publisher, request, token) => publisher.Publish(request, token));

        await api.Given(Publish("opened", "confirmed"))
            .When(Publish("shipped"))
            .Then([], ct);

        Assert.Equal(["opened", "confirmed"], seen[0].Request.Messages);
        Assert.Equal(["shipped"], seen[1].Request.Messages);
        Assert.NotEqual(seen[0].Publisher, seen[1].Publisher);
        Assert.Equal(seen.Select(item => item.Publisher), disposed);
    }

    [Fact]
    public async Task PublishingWith_AMessagePublisherFromTheAppsServices_PublishesEachBatchThroughIt()
    {
        var seen = new List<(Guid Publisher, PublishRequest Request)>();
        var disposed = new List<Guid>();
        await using var api = For<Program>(factory => factory.WithWebHostBuilder(builder =>
                builder.ConfigureServices(services => services.AddScoped<IMessagePublisher>(_ => new AppPublisher(seen, disposed)))))
            .PublishingWith<IMessagePublisher>();

        await api.Given(Publish("opened"))
            .When(Publish("shipped"))
            .Then([], ct);

        Assert.Equal(["opened"], seen[0].Request.Messages);
        Assert.Equal(["shipped"], seen[1].Request.Messages);
        Assert.Equal(seen.Select(item => item.Publisher), disposed);
    }

    [Fact]
    public async Task AppendingToStreamWith_CanReplaceTheAppenderWithoutChangingTheRunningApp()
    {
        var seen = new List<AppendToStreamRequest>();
        var original = new List<object>();
        var disposed = 0;
        await using var app = For<Program>(factory => factory.WithWebHostBuilder(builder =>
                builder.ConfigureServices(services => services.AddScoped<IStreamAppender>(_ => new AppAppender(seen, () => disposed++)))))
            .AppendingToStream((request, _) =>
            {
                original.AddRange(request.Events);
                return Task.CompletedTask;
            });
        await using var api = app.With(spec => spec
            .AppendingToStreamWith<IStreamAppender>());

        await api.Given().When(AppendToStream("cart", "opened", "confirmed")).Then([], ct);
        await app.Given().When(AppendToStream("cart", "shipped")).Then([], ct);

        Assert.Equal(["opened", "confirmed"], Assert.Single(seen).Events);
        Assert.Equal("cart", seen[0].StreamId);
        Assert.Equal(["shipped"], original);
        Assert.Equal(1, disposed);
    }

    private sealed class AppPublisher(List<(Guid Publisher, PublishRequest Request)> seen, List<Guid> disposed)
        : IMessagePublisher, IAsyncDisposable
    {
        private readonly Guid id = Guid.NewGuid();

        public Task Publish(PublishRequest request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            seen.Add((id, request));
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            disposed.Add(id);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class AppAppender(List<AppendToStreamRequest> seen, Action disposed): IStreamAppender, IAsyncDisposable
    {
        public Task AppendToStream(AppendToStreamRequest request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            seen.Add(request);
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            disposed();
            return ValueTask.CompletedTask;
        }
    }
}

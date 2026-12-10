using System.Threading.Channels;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Ogooreck.Api.Tests.API.Messages.Fixtures;
using Ogooreck.API;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.Api.Tests.Fixtures.ShopRequests;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Api.Tests.API.Steps;

public class StepOnAnotherAppTests
{
    private readonly Guid cartId = Guid.NewGuid();
    private readonly CancellationToken ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task GivenStepOnAnotherApp_ChangesThatAppOnly()
    {
        await using var carts = new ApiSpecification<Program>();
        await using var orders = new ApiSpecification<Program>();

        await carts.Given(On(orders, AddProduct(cartId, "socks")))
            .When(GetCart(cartId))
            .Then([ExpectResponse(NotFound)], ct);
    }

    [Fact]
    public async Task WhenStepOnAnotherApp_RespondsFromThatApp()
    {
        #region OnAnotherApp
        await using var carts = new ApiSpecification<Program>();
        await using var orders = new ApiSpecification<Program>();

        await carts.Given(On(orders, AddProduct(cartId, "socks")))
            .When(On(orders, CheckOut(cartId)))
            .Then([ExpectResponse(Created)], ct);
        #endregion
    }

    [Fact]
    public async Task WhenStepOnAnotherAppOutOfProcess_RespondsFromThatApp()
    {
        await using var factory = new WebApplicationFactory<Program>();
        await using var carts = new ApiSpecification<Program>();
        await using var orders = For(() => Task.FromResult(factory.Server.BaseAddress), factory.Server.CreateHandler);

        await carts.Given(On(orders, AddProduct(cartId, "socks")))
            .When(On(orders, CheckOut(cartId)))
            .Then([ExpectResponse(Created)], ct);
    }

    [Fact]
    public async Task AnotherAppOfAnEarlierRun_KeepsItsState()
    {
        await using var carts = new ApiSpecification<Program>();
        await using var orders = new ApiSpecification<Program>();

        await carts.Given().When(On(orders, AddProduct(cartId, "socks"))).Then([ExpectResponse(OK)], ct);

        await carts.Given().When(On(orders, CheckOut(cartId))).Then([ExpectResponse(Created)], ct);
    }

    [Fact]
    public async Task ExpectingATraceOfAWhenStepOnAnotherApp_FindsTheSpansOfThatApp()
    {
        await using var carts = new ApiSpecification<Program>();
        await using var orders = new ApiSpecification<Program>();

        await carts.Given(On(orders, AddProduct(cartId, "socks")))
            .When(On(orders, CheckOut(cartId)))
            .Then([ExpectTrace(Span("POST /carts/{id}/checkout", Span("publish OrderPlaced")))], ct);
    }

    [Fact]
    public async Task GivenStepOnAnotherAppThatFails_FailsTheGivenStep()
    {
        await using var carts = new ApiSpecification<Program>();
        await using var orders = new ApiSpecification<Program>();

        var error = await Assert.ThrowsAsync<Ogooreck.Assertions.AssertionException>(() =>
            carts.Given(On(orders, CheckOut(cartId))).When(GetCart(cartId)).Then([ExpectResponse(NotFound)], ct));

        Assert.StartsWith($"Given step 1 request POST /carts/{cartId}/checkout failed with 404 NotFound", error.Message);
    }

    [Fact]
    public async Task MessageThatAnotherAppOfTheRunHandles_CountsTheMetricItRecords()
    {
        var expiries = Channel.CreateUnbounded<string>();
        var progress = new CartExpiries();
        await using var carts = new ApiSpecification<Program>().Use(new SharedExpiries(expiries, progress, handles: false));
        await using var orders = new ApiSpecification<Program>().Use(new SharedExpiries(expiries, progress, handles: true));

        await carts.Given(On(orders, Get("/instance")))
            .When(Post($"/carts/{cartId}/expiry"))
            .Then([
                ExpectResponse(Accepted),
                ExpectMetric("carts.expired", new Dictionary<string, string> { ["cart.id"] = cartId.ToString() }, 1)
            ], ct);
    }

    [Fact]
    public async Task TwoAppsOfTheRunSharingOnePlugin_RecordEachMessageAndEventOnce()
    {
        var plugin = new SharedRecorders();
        await using var carts = new ApiSpecification<Program>().Use(plugin);
        await using var orders = new ApiSpecification<Program>().Use(plugin);

        await carts.Given(On(orders, Get("/instance")))
            .When(Action(ctx =>
            {
                plugin.Published.Add(new Observed(new OrderPlaced(cartId), ctx.Traceparent));
                plugin.Appended.Add(new Observed(new CartClosed(cartId), ctx.Traceparent));
                return Task.CompletedTask;
            }))
            .Then([ExpectPublished(new OrderPlaced(cartId)), ExpectAppended(new CartClosed(cartId))], ct);
    }

    [Fact]
    public async Task StartingAGivenWhenThenInsideAnotherRunsStep_FailsPointingToOn()
    {
        await using var carts = new ApiSpecification<Program>();
        await using var orders = new ApiSpecification<Program>();

        var error = await Assert.ThrowsAsync<Ogooreck.Assertions.AssertionException>(() =>
            carts.Given(Action(ctx => orders.Given(AddProduct(cartId, "socks")).When(GetCart(cartId)).Then([ExpectResponse(OK)], ctx.CancellationToken)))
                .When(GetCart(cartId))
                .Then([ExpectResponse(NotFound)], ct));

        Assert.Contains("Given step 1 action", error.Message);
        Assert.Contains("On(otherApp, step)", error.Message);
    }

    private sealed class SharedExpiries(Channel<string> expiries, CartExpiries progress, bool handles): ISpecificationPlugin
    {
        public void Register(SpecificationPluginRegistration registration)
        {
            registration.Services(services =>
            {
                services.AddSingleton(expiries);
                services.AddSingleton(progress);
                if (!handles)
                    services.Remove(services.Single(service => service.ImplementationType == typeof(CartExpiryWorker)));
            });
            if (handles)
                registration.CatchUp(progress.AllHandled);
        }
    }

    private sealed class SharedRecorders: ISpecificationPlugin
    {
        public Recorded<Observed> Published { get; } = new();

        public Recorded<Observed> Appended { get; } = new();

        public void Register(SpecificationPluginRegistration registration) =>
            registration.Recording(Published, observed => observed, _ => Task.CompletedTask)
                .Appending(Appended, observed => observed, _ => Task.CompletedTask);
    }
}

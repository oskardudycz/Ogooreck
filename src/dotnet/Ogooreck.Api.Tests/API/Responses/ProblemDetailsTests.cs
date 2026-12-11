using Microsoft.AspNetCore.Mvc;
using Ogooreck.API;
using Ogooreck.Assertions;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.Api.Tests.Fixtures.ShopRequests;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Api.Tests.API.Responses;

public class ProblemDetailsTests(ApiSpecification<Program> api): IClassFixture<ApiSpecification<Program>>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly Guid cartId = Guid.NewGuid();

    [Fact]
    public Task AddingABlankProduct_ReturnsAValidationProblem() =>
        api.Given()
            .When(AddProduct(cartId, ""))
            .Then([
                ExpectError(
                    BadRequest,
                    new ValidationProblemDetails(new Dictionary<string, string[]> { ["product"] = ["Product is required"] })
                    {
                        Detail = "Provide a product name.",
                        Type = "https://example.com/problems/invalid-product",
                        Instance = $"/carts/{cartId}/products"
                    })
            ], Ct);

    [Fact]
    public Task AddingAProductToAClosedCart_MatchesProblemDetails() =>
        api.Given(AddProduct(cartId, "socks"), CheckOut(cartId))
            .When(AddProduct(cartId, "shoes"))
            .Then([ExpectError(Conflict, new ProblemDetails { Title = "Cart already closed" })], Ct);

    [Fact]
    public async Task ExpectingSuccessWhenTheApiReturnsProblemDetails_ShowsTheProblemInTheError()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given()
                .When(AddProduct(cartId, ""))
                .Then([ExpectResponse(OK)], Ct));

        Assert.Contains("Problem: One or more validation errors occurred. — Provide a product name. — errors: product: Product is required.", error.Message);
    }

    [Fact]
    public async Task FailingAGivenStepWithProblemDetails_ShowsTheProblemInTheError()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(AddProduct(cartId, ""))
                .When(GetCart(cartId))
                .Then([ExpectResponse(OK)], Ct));

        Assert.Contains("Problem: One or more validation errors occurred. — Provide a product name. — errors: product: Product is required.", error.Message);
    }
}

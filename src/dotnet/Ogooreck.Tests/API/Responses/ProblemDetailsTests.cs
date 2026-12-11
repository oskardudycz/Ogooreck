using System.Net;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Time.Testing;
using Ogooreck.API;
using Ogooreck.Assertions;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Tests.API.Responses;

public class ProblemDetailsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ApiSpecification Api() => For(() => Task.FromResult(new Uri("http://localhost")));

    private static TestStep Respond(HttpStatusCode status, string body, string? mediaType = "application/problem+json") =>
        Request(_ => Task.FromResult(new HttpResponseMessage(status)
        {
            Content = mediaType is null ? new ByteArrayContent(Encoding.UTF8.GetBytes(body)) : new StringContent(body, Encoding.UTF8, mediaType)
        }));

    [Fact]
    public Task ExpectingProblemDetailsMatchingStatusFieldsAndExtensions_Passes() =>
        Api().Given()
            .When(Respond(Conflict, """{"type":"urn:cart:closed","title":"Cart closed","status":409,"detail":"No changes allowed","instance":"/carts/1","cartId":"c-1"}"""))
            .Then([
                ExpectError(Conflict, new ProblemDetails
                {
                    Type = "urn:cart:closed",
                    Title = "Cart closed",
                    Status = 409,
                    Detail = "No changes allowed",
                    Instance = "/carts/1",
                    Extensions = { ["cartId"] = "c-1" }
                })
            ], Ct);

    [Fact]
    public Task ExpectingProblemDetailsWithoutStatusField_Passes() =>
        Api().Given()
            .When(Respond(BadRequest, """{"title":"Invalid"}"""))
            .Then([ExpectError(BadRequest, new ProblemDetails { Title = "Invalid" })], Ct);

    [Fact]
    public Task ExpectingProblemDetailsWithNonNumericStatus_IgnoresNonNumericStatus() =>
        Api().Given()
            .When(Respond(BadRequest, """{"title":"Invalid","status":"bad"}"""))
            .Then([ExpectError(BadRequest, new ProblemDetails { Title = "Invalid" })], Ct);

    [Fact]
    public async Task ExpectingProblemDetailsFromNonProblemMediaType_FailsNamingContentType()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            Api().Given()
                .When(Respond(BadRequest, """{"title":"Invalid"}""", "application/json"))
                .Then([ExpectError(BadRequest, new ProblemDetails { Title = "Invalid" })], Ct));

        Assert.Contains("expected Content-Type <application/problem+json>, but found <application/json>", error.Message);
    }

    [Fact]
    public async Task ExpectingProblemDetailsWithoutContentType_FailsSayingNone()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            Api().Given()
                .When(Respond(BadRequest, """{"title":"Invalid"}""", mediaType: null))
                .Then([ExpectError(BadRequest, new ProblemDetails { Title = "Invalid" })], Ct));

        Assert.Contains("but found <(none)>", error.Message);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1, 2]")]
    public async Task ExpectingProblemDetailsFromNonObjectBody_Fails(string body)
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            Api().Given()
                .When(Respond(BadRequest, body))
                .Then([ExpectError(BadRequest, new ProblemDetails())], Ct));

        Assert.Contains("expected a JSON object", error.Message);
    }

    [Fact]
    public async Task ExpectingProblemDetailsWhoseStatusFieldDisagreesWithHttpStatus_Fails()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            Api().Given()
                .When(Respond(BadRequest, """{"title":"Oops","status":500}"""))
                .Then([ExpectError(BadRequest, new ProblemDetails { Title = "Oops" })], Ct));

        Assert.Contains("status field <500> does not match expected <400>", error.Message);
    }

    [Fact]
    public async Task ExpectingProblemDetailsWithDifferentOrMissingField_FailsNamingField()
    {
        var different = await Assert.ThrowsAsync<AssertionException>(() =>
            Api().Given()
                .When(Respond(Conflict, """{"title":"Closed"}"""))
                .Then([ExpectError(Conflict, new ProblemDetails { Title = "Open" })], Ct));
        Assert.Contains("title: expected <Open>, but found <Closed>", different.Message);

        var missing = await Assert.ThrowsAsync<AssertionException>(() =>
            Api().Given()
                .When(Respond(Conflict, """{"title":123}"""))
                .Then([ExpectError(Conflict, new ProblemDetails { Title = "Open" })], Ct));
        Assert.Contains("title: expected <Open>, but found <(missing)>", missing.Message);
    }

    [Theory]
    [InlineData("""{"title":"Bad"}""")]
    [InlineData("""{"title":"Bad","errors":[]}""")]
    public async Task ExpectingValidationErrorsWhenNoneArePresent_Fails(string body)
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            Api().Given()
                .When(Respond(BadRequest, body))
                .Then([ExpectError(BadRequest, new HttpValidationProblemDetails(new Dictionary<string, string[]> { ["name"] = ["required"] }) { Title = null })], Ct));

        Assert.Contains("expected an errors object, but found none", error.Message);
    }

    [Theory]
    [InlineData("""{"errors":{}}""")]
    [InlineData("""{"errors":{"name":"required"}}""")]
    public async Task ExpectingValidationErrorForMissingOrNonArrayField_Fails(string body)
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            Api().Given()
                .When(Respond(BadRequest, body))
                .Then([ExpectError(BadRequest, new HttpValidationProblemDetails(new Dictionary<string, string[]> { ["name"] = ["required"] }) { Title = null })], Ct));

        Assert.Contains("errors[name]: expected [required], but the field was missing", error.Message);
    }

    [Fact]
    public async Task ExpectingDifferentValidationErrorMessages_FailsShowingBoth()
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            Api().Given()
                .When(Respond(BadRequest, """{"errors":{"Name":["too short"]}}"""))
                .Then([ExpectError(BadRequest, new HttpValidationProblemDetails(new Dictionary<string, string[]> { ["name"] = ["required"] }) { Title = null })], Ct));

        Assert.Contains("errors[name]: expected [required], but found [too short]", error.Message);
    }

    [Fact]
    public Task ExpectingEmptyValidationProblemDetails_SkipsErrorsCheck() =>
        Api().Given()
            .When(Respond(BadRequest, """{"title":"Bad"}"""))
            .Then([ExpectError(BadRequest, new HttpValidationProblemDetails { Title = "Bad" })], Ct);

    [Theory]
    [InlineData("{}", "Body: {}")]
    [InlineData("[]", "Body: []")]
    [InlineData("not json", "Body: not json")]
    [InlineData("""{"errors":{}}""", "Body: {\"errors\":{}}")]
    [InlineData("""{"errors":123}""", "Body: {\"errors\":123}")]
    [InlineData("""{"errors":{"code":42}}""", "Problem: errors: code: 42. Body:")]
    public async Task FormattingStatusMismatchOnProblemDetailsEdgeCases_FormatsCleanly(string body, string expected)
    {
        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            Api().Given()
                .When(Respond(BadRequest, body))
                .Then([ExpectResponse(OK)], Ct));

        Assert.Contains(expected, error.Message);
    }

    [Fact]
    public async Task TimingOutEventuallyOnAProblemDetailsResponse_ShowsTheProblemInTheError()
    {
        var clock = new FakeTimeProvider();
        await using var spec = Api();
        spec.Clock(clock).Deadline(TimeSpan.FromSeconds(1));

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            spec.Given()
                .When(Eventually(Request(_ =>
                {
                    clock.Advance(TimeSpan.FromSeconds(1));
                    return Task.FromResult(new HttpResponseMessage(ServiceUnavailable)
                    {
                        Content = new StringContent("""{"title":"Busy","detail":"Try later"}""", Encoding.UTF8, "application/problem+json")
                    });
                })))
                .Then([ExpectResponse(OK)], Ct));

        Assert.Contains("Problem: Busy — Try later. Body:", error.Message);
    }

    [Fact]
    public async Task FormattingStatusMismatchOnNonProblemResponse_LeavesRawBody()
    {
        var json = await Assert.ThrowsAsync<AssertionException>(() =>
            Api().Given().When(Respond(BadRequest, """{"title":"Not problem"}""", "application/json")).Then([ExpectResponse(OK)], Ct));
        Assert.DoesNotContain("Problem:", json.Message);
        Assert.Contains("Body: {\"title\":\"Not problem\"}", json.Message);

        var none = await Assert.ThrowsAsync<AssertionException>(() =>
            Api().Given().When(Respond(BadRequest, "plain", mediaType: null)).Then([ExpectResponse(OK)], Ct));
        Assert.Contains("Body: plain", none.Message);
    }

    [Fact]
    public Task ExpectingAnErrorWithTheObsoleteObjectOverload_StillMatchesPartially()
    {
#pragma warning disable CS0618
        return Api().Given()
            .When(Respond(Conflict, """{"title":"Closed"}""", "application/json"))
            .Then([ExpectError(Conflict, (object)new { title = "Closed" })], Ct);
#pragma warning restore CS0618
    }
}

module CheckingOutTests

open System
open System.Net
open Ogooreck.Assertions
open Ogooreck.Sample.Wolverine.Events
open Shop
open Xunit
open type Ogooreck.API.ApiSpecification

// begin-snippet: FSharpApiTest
[<Fact>]
let ``checking out, confirms the cart and places the order`` () =
    task {
        use shop = new Shop()
        let cartId = Guid.NewGuid()

        do!
            shop
                .Given(addProduct cartId "socks")
                .When(checkOut cartId)
                .Then(
                    [| ExpectResponse(HttpStatusCode.Accepted)
                       ExpectPublished(
                           CartConfirmed(cartId, now),
                           OrderPlaced(
                               cartId,
                               Total = 7.5m,
                               Products = [ "socks" ]
                           )
                       ) |],
                    TestContext.Current.CancellationToken
                )
    }
// end-snippet

[<Fact>]
let ``expecting fewer messages than the app published, fails listing all of them``
    ()
    =
    task {
        use shop = new Shop()
        let cartId = Guid.NewGuid()

        let! error =
            Assert.ThrowsAsync<AssertionException>(fun () ->
                shop
                    .Given(addProduct cartId "socks")
                    .When(checkOut cartId)
                    .Then(
                        [| ExpectPublished(OrderPlaced(Guid.NewGuid())) |],
                        TestContext.Current.CancellationToken
                    ))

        Assert.Contains("1. OrderPlaced", error.Message)
    }

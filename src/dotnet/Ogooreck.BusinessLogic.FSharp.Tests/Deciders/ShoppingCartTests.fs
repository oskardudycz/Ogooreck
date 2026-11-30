// begin-snippet: FSharpShoppingCartDeciderTests
module ShoppingCartTests

open System
open Deciders.ShoppingCart
open Deciders.ShoppingCartDecider
open Ogooreck.BusinessLogic
open FsCheck.Xunit

let spec = Specification.For(decide, evolve, Initial)

let socksAdded cartId now =
    ProductAdded
        { CartId = cartId
          Product = "socks"
          UnitPrice = 7.5m
          AddedAt = now }

[<Property>]
let ``adding a product, adds it at its current price`` cartId now =
    spec
        .Given()
        .When(
            AddProduct
                { CartId = cartId
                  Product = "socks"
                  UnitPrice = 7.5m
                  Now = now }
        )
        .Then(socksAdded cartId now)
    |> ignore

[<Property>]
let ``confirming a cart with a product, confirms it`` cartId now =
    spec
        .Given(socksAdded cartId now)
        .When(ConfirmCart { CartId = cartId; Now = now })
        .Then(CartConfirmed { CartId = cartId; ConfirmedAt = now })
    |> ignore

[<Property>]
let ``adding a product to a confirmed cart, is rejected`` cartId now =
    spec
        .Given(
            socksAdded cartId now,
            CartConfirmed { CartId = cartId; ConfirmedAt = now }
        )
        .When(
            AddProduct
                { CartId = cartId
                  Product = "shoes"
                  UnitPrice = 49.9m
                  Now = now }
        )
        .ThenThrows<InvalidOperationException>()
    |> ignore
// end-snippet

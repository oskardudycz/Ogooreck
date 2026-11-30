module Deciders.ShoppingCart

open System
open ShoppingCartPrimitives

type ProductAdded =
    { CartId: CartId
      Product: string
      UnitPrice: decimal
      AddedAt: DateTimeOffset }

type ProductRemoved =
    { CartId: CartId
      Product: string
      RemovedAt: DateTimeOffset }

type CartConfirmed =
    { CartId: CartId
      ConfirmedAt: DateTimeOffset }

type Event =
    | ProductAdded of ProductAdded
    | ProductRemoved of ProductRemoved
    | CartConfirmed of CartConfirmed

type ShoppingCart =
    | Initial
    | Open of Products: string list
    | Confirmed

let evolve cart event : ShoppingCart =
    match cart, event with
    | Initial, ProductAdded added -> Open [ added.Product ]
    | Open products, ProductAdded added -> Open(products @ [ added.Product ])
    | Open products, ProductRemoved removed ->
        Open(
            products |> List.filter (fun product -> product <> removed.Product)
        )
    | Open _, CartConfirmed _ -> Confirmed
    | _ -> cart

module Deciders.ShoppingCartDecider

open System
open ShoppingCart
open ShoppingCartPrimitives

type AddProduct =
    { CartId: CartId
      Product: string
      UnitPrice: decimal
      Now: DateTimeOffset }

type RemoveProduct =
    { CartId: CartId
      Product: string
      Now: DateTimeOffset }

type ConfirmCart = { CartId: CartId; Now: DateTimeOffset }

type Command =
    | AddProduct of AddProduct
    | RemoveProduct of RemoveProduct
    | ConfirmCart of ConfirmCart

let decide command cart : Event =
    match command, cart with
    | _, Confirmed -> invalidOp "Cart already closed"
    | AddProduct command, _ ->
        ProductAdded
            { CartId = command.CartId
              Product = command.Product
              UnitPrice = command.UnitPrice
              AddedAt = command.Now }
    | RemoveProduct command, Open products when
        List.contains command.Product products
        ->
        ProductRemoved
            { CartId = command.CartId
              Product = command.Product
              RemovedAt = command.Now }
    | RemoveProduct command, _ ->
        invalidOp $"{command.Product} isn't in the cart"
    | ConfirmCart command, Open(_ :: _) ->
        CartConfirmed
            { CartId = command.CartId
              ConfirmedAt = command.Now }
    | ConfirmCart _, _ -> invalidOp "Cart is empty"

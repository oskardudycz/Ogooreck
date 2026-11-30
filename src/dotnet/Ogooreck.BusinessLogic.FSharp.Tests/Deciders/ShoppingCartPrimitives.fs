module Deciders.ShoppingCartPrimitives

open System
open FSharp.UMX

type CartId = Guid<cartId>
and [<Measure>] cartId

module CartId =
    let parse (value: Guid) : CartId = UMX.tag value
    let newId = Guid.NewGuid >> parse

module Shop

open System
open System.Net.Http.Json
open Microsoft.Extensions.DependencyInjection
open Microsoft.Extensions.Time.Testing
open Ogooreck.API
open Ogooreck.Wolverine
open Xunit
open type ApiSpecification

let wolverine = WolverinePlugin()

let now = DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.Zero)

let clock =
    { new ISpecificationPlugin with
        member _.Register registration =
            registration.Services(fun services ->
                services.AddSingleton<TimeProvider>(FakeTimeProvider now)
                |> ignore)
            |> ignore }

type Shop() =
    inherit
        ApiSpecification<Program>(fun spec ->
            spec.Use(wolverine).Use(clock).Deadline(TimeSpan.FromSeconds 30.0))

let addProduct cartId product =
    Request(fun client ->
        client.PostAsJsonAsync(
            $"/carts/{cartId}/products",
            {| product = product |},
            TestContext.Current.CancellationToken
        ))

let checkOut cartId =
    Request(fun client ->
        client.PostAsync(
            $"/carts/{cartId}/checkout",
            null,
            TestContext.Current.CancellationToken
        ))

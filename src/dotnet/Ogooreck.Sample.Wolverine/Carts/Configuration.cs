using Ogooreck.Sample.Wolverine.Carts.GettingCart;
using Ogooreck.Sample.Wolverine.Events;
using Wolverine;

namespace Ogooreck.Sample.Wolverine.Carts;

public record AddProductRequest(string Product);

public static class Configuration
{
    public static IServiceCollection AddCarts(this IServiceCollection services) =>
        services.AddSingleton<CartStore>().AddSingleton<CartViews>();

    public static IEndpointRouteBuilder MapCarts(this IEndpointRouteBuilder app)
    {
        app.MapPost("/carts/{cartId:guid}/products",
            async (Guid cartId, AddProductRequest request, CartStore carts, CartViews views, TimeProvider clock,
                IMessageBus bus) =>
            {
                var command = new ShoppingCart.Command.AddProduct(
                    cartId, request.Product, PriceList.Of(request.Product), clock.GetUtcNow());
                var productAdded = ShoppingCartDecider.Decide(command, carts.Get(cartId));
                carts.Append(cartId, productAdded);
                views.Changing();
                await bus.PublishAsync(productAdded);
                return Results.NoContent();
            });

        app.MapGet("/carts/{cartId:guid}", (Guid cartId, CartViews views) => views.Get(cartId));

        app.MapPost("/carts/{cartId:guid}/checkout",
            async (Guid cartId, CartStore carts, TimeProvider clock, IMessageBus bus) =>
            {
                var command = new ShoppingCart.Command.ConfirmCart(cartId, clock.GetUtcNow());
                CartEvent cartConfirmed;
                try
                {
                    cartConfirmed = ShoppingCartDecider.Decide(command, carts.Get(cartId));
                }
                catch (InvalidOperationException rejected)
                {
                    return Results.Problem(title: rejected.Message, statusCode: StatusCodes.Status400BadRequest);
                }

                carts.Append(cartId, cartConfirmed);
                await bus.PublishAsync(cartConfirmed);
                return Results.Accepted($"/orders/{cartId}");
            });

        return app;
    }
}

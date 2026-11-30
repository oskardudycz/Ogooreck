using Ogooreck.Sample.RabbitMQ.Core;
using Ogooreck.Sample.RabbitMQ.Events;
using Ogooreck.Sample.RabbitMQ.Shipping;

namespace Ogooreck.Sample.RabbitMQ.Orders;

public static class Configuration
{
    public static IServiceCollection AddOrders(this IServiceCollection services) =>
        services.AddSingleton<OrderStatuses>();

    public static IEndpointRouteBuilder MapOrders(this IEndpointRouteBuilder app)
    {
        app.MapPost("/carts/{cartId:guid}/orders", async (Guid cartId, EventPublisher events, OrderStatuses orders, ShippingFaults faults) =>
        {
            orders.Placed(cartId);
            await events.Publish(new OrderPlaced(cartId), EventPublisher.CurrentTraceparent(),
                toAMissingExchange: faults.PublishesToAMissingExchange(cartId));
            return Results.Accepted();
        });

        app.MapGet("/orders/{orderId:guid}", (Guid orderId, OrderStatuses orders) =>
            orders.StatusOf(orderId) is { } status ? Results.Ok(new { status }) : Results.NotFound());

        return app;
    }
}

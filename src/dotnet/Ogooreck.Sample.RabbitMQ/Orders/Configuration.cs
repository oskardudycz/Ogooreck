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
        app.MapPost("/carts/{cartId:guid}/checkout", async (Guid cartId, EventPublisher events, OrderStatuses orders, ShippingFaults faults) =>
        {
            var traceparent = EventPublisher.CurrentTraceparent();
            var toAMissingExchange = faults.PublishesToAMissingExchange(cartId);
            await events.Publish(new CartConfirmed(cartId), traceparent, toAMissingExchange: toAMissingExchange);
            orders.Placed(cartId);
            await events.Publish(new OrderPlaced(cartId), traceparent, toAMissingExchange: toAMissingExchange);
            return Results.Accepted();
        });

        app.MapGet("/orders/{orderId:guid}", (Guid orderId, OrderStatuses orders) =>
            orders.StatusOf(orderId) is { } status ? Results.Ok(new { status }) : Results.NotFound());

        return app;
    }
}

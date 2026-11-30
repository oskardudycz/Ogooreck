namespace Ogooreck.Sample.RabbitMQ.Events;

public record OrderPlaced(Guid CartId);

public record ShipOrder(Guid CartId);

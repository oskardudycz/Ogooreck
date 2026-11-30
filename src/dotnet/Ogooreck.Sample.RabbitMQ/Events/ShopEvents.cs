namespace Ogooreck.Sample.RabbitMQ.Events;

public record CartConfirmed(Guid CartId);

public record OrderPlaced(Guid CartId);

public record ShipOrder(Guid CartId);

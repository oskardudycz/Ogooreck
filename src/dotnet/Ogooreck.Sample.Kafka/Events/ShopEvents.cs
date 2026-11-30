namespace Ogooreck.Sample.Kafka.Events;

public record CartConfirmed(Guid CartId);

public record OrderPlaced(Guid CartId);

public record ShipOrder(Guid CartId);

public record OrderPaid(Guid OrderId);

public record StockChecked(string Product);

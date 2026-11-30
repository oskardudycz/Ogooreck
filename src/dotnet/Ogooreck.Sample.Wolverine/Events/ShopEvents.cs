namespace Ogooreck.Sample.Wolverine.Events;

public abstract record CartEvent;

public record ProductAdded(Guid CartId, string Product, decimal UnitPrice, DateTimeOffset AddedAt): CartEvent;

public record ProductRemoved(Guid CartId, string Product, DateTimeOffset RemovedAt): CartEvent;

public record CartConfirmed(Guid CartId, DateTimeOffset ConfirmedAt): CartEvent;

public record CartClosed(Guid CartId);

public record CartExpired(Guid CartId);

public record LateArrived(Guid CartId);

public record OrderPlaced(Guid CartId)
{
    public decimal Total { get; init; }
    public IReadOnlyList<string> Products { get; init; } = [];
}

public record OrderViewed(Guid OrderId);

public record OrderPaid(Guid OrderId);

public record ShipOrder(Guid CartId);

public record StockChecked(string Product);

public record Heartbeat(Guid Id);

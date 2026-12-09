namespace Ogooreck.Sample.Marten.Events;

public record ProductAdded(Guid CartId, string Product);

public record CartConfirmed(Guid CartId);

public record OrderPlaced(Guid CartId);

public record OrderShipped(Guid CartId);

public record OrderExpired(Guid CartId);

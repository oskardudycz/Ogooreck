using Wolverine;

namespace Ogooreck.Wolverine.Tests.Fixtures;

public record RejectedShipment(Guid CartId);

public record RetriedShipment(Guid CartId);

public record ExternalNotice(Guid CartId);

public record ScheduledReminder(Guid CartId);

public class WarehouseClosed(string message): Exception(message);

public static class FailingShipmentHandlers
{
    public static void Handle(RejectedShipment shipment) =>
        throw new InvalidOperationException($"Cart {shipment.CartId} can't be shipped.");

    public static void Handle(RetriedShipment shipment, Envelope envelope)
    {
        if (envelope.Attempts <= 4)
            throw new WarehouseClosed($"The warehouse of cart {shipment.CartId} is closed.");
    }

    public static void Handle(ScheduledReminder reminder)
    {
    }
}

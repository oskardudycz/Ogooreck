using JasperFx.Events.Daemon;
using JasperFx.Events.Projections;
using Marten;
using Marten.Events.Aggregation;
using Marten.Subscriptions;
using Ogooreck.Sample.Marten.Events;

namespace Ogooreck.Marten.Tests.Fixtures;

public class OrderStatus
{
    public Guid Id { get; set; }
}

public class OrderStatusProjection: SingleStreamProjection<OrderStatus, Guid>
{
    public OrderStatus Create(OrderPlaced placed) =>
        throw new InvalidOperationException($"The status of the order of cart {placed.CartId} can't be projected.");
}

public class HeldCart
{
    public Guid Id { get; set; }
}

public class HeldCartProjection(ManualResetEventSlim release): SingleStreamProjection<HeldCart, Guid>
{
    public HeldCart Create(ProductAdded added)
    {
        release.Wait();
        return new HeldCart { Id = added.CartId };
    }
}

public class HeldCartSubscription(ManualResetEventSlim release): SubscriptionBase
{
    public override Task<IChangeListener> ProcessEventsAsync(EventRange page, ISubscriptionController controller,
        IDocumentOperations operations, CancellationToken cancellationToken)
    {
        release.Wait(cancellationToken);
        return Task.FromResult<IChangeListener>(NullChangeListener.Instance);
    }
}

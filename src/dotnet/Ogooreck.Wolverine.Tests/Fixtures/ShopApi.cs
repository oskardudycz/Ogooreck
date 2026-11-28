using Ogooreck.API;

namespace Ogooreck.Wolverine.Tests.Fixtures;

#region WolverineShopApi

public class ShopApi: ApiSpecification<Program>
{
    public ShopApi() => Use(Messaging.Wolverine).Use(AppClock);

    public FakeClock AppClock { get; } = new();
}

#endregion

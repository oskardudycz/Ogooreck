using Ogooreck.API;

namespace Ogooreck.Wolverine.Tests.Fixtures;

#region WolverineShopApi

public class ShopApi: ApiSpecification<Program>
{
    public static readonly DateTimeOffset Now =
        new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);

    public ShopApi()
        : base(spec => spec
            .Use(Messaging.Wolverine)
            .Use(((ShopApi)spec).AppClock))
    { }

    public FakeClock AppClock { get; } = new(Now);
}

#endregion

namespace Ogooreck.Sample.Wolverine.Carts;

public static class PriceList
{
    private static readonly Dictionary<string, decimal> Prices = new() { ["socks"] = 7.5m, ["shoes"] = 49.9m };

    public static decimal Of(string product) => Prices.GetValueOrDefault(product);
}

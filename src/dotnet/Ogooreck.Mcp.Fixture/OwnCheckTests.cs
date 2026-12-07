using Xunit;

namespace Ogooreck.Mcp.Fixture;

public class OwnCheckTests
{
    [Fact(Explicit = true)]
    public void CheckingAnEmptyCatalog_FindsProducts() => Assert.Fail("found no products");

    [Fact(Explicit = true)]
    public void CheckingAnEmptyCategory_FindsProducts() => Assert.Fail("found no products");
}

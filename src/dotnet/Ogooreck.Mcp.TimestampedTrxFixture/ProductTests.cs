using Microsoft.VisualStudio.TestTools.UnitTesting;

[assembly: Parallelize(Scope = ExecutionScope.MethodLevel)]

namespace Ogooreck.Mcp.TimestampedTrxFixture;

[TestClass]
public class ProductTests
{
#if SAME_ASSEMBLY_NAME_COPY
    private static readonly TimeSpan PrefixDelay = TimeSpan.Zero;
    private static readonly TimeSpan SuffixDelay = TimeSpan.FromSeconds(3);
#else
    private static readonly TimeSpan PrefixDelay = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan SuffixDelay = TimeSpan.Zero;
#endif

    [TestMethod]
    public async Task NamingAProductBySku_TakesItsPrefix()
    {
        await Task.Delay(PrefixDelay);
        Assert.AreEqual("socks", "socks-42"[..5]);
    }

    [TestMethod]
    public async Task SizingAProductBySku_TakesItsSuffix()
    {
        await Task.Delay(SuffixDelay);
        Assert.AreEqual("42", "socks-42"[6..]);
    }
}

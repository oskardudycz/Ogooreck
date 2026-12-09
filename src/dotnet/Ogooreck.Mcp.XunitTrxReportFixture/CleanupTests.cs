using Xunit;

namespace Ogooreck.Mcp.XunitTrxReportFixture;

public sealed class FailingCleanup: IAsyncDisposable
{
    public ValueTask DisposeAsync() => throw new InvalidOperationException("the broker connection was already closed");
}

public class CleanupTests(FailingCleanup cleanup): IClassFixture<FailingCleanup>
{
    [Fact]
    public void RunningBeforeACleanupThatFails_Passes() => Assert.NotNull(cleanup);

    [Fact]
    public void RunningAlsoBeforeACleanupThatFails_Passes() => Assert.NotNull(cleanup);
}

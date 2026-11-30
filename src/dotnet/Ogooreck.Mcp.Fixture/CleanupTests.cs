using Xunit;

namespace Ogooreck.Mcp.Fixture;

public sealed class FailingCleanup: IAsyncDisposable
{
    public ValueTask DisposeAsync() => throw new InvalidOperationException("the broker connection was already closed");
}

public class CleanupTests(FailingCleanup cleanup): IClassFixture<FailingCleanup>
{
    [Fact(Explicit = true)]
    public void RunningBeforeACleanupThatFails_Passes() => Assert.NotNull(cleanup);
}

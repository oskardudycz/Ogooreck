using System.Collections.Concurrent;
using System.Reflection;
using Confluent.Kafka;
using Xunit;

namespace Ogooreck.Kafka.Tests.Decorating;

public class TrackedConsumerTests
{
    [Fact]
    public void RememberingMemberIdAfterConsumerDisposal_KeepsLastKnownIdWithoutTouchingDestroyedHandle()
    {
        var inner = StubConsumer.Create("member-1");
        var registry = new KafkaRegistry<string, string>();
        var own = new ConcurrentQueue<TrackedConsumer<string, string>>();
        var decorated = TrackedConsumer<string, string>.Decorate(inner, registry, attempts: 3, own);
        Assert.True(own.TryDequeue(out var tracked));

        decorated.Consume(TimeSpan.Zero);
        Assert.Equal("member-1", tracked.MemberId);

        decorated.Dispose();

        tracked.RememberMemberId();
        Assert.Equal("member-1", tracked.MemberId);
    }

    private class StubConsumer: DispatchProxy
    {
        private string memberId = "";
        private bool disposed;

        public static IConsumer<string, string> Create(string memberId)
        {
            var proxy = Create<IConsumer<string, string>, StubConsumer>();
            ((StubConsumer)(object)proxy).memberId = memberId;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod!.Name switch
            {
                nameof(IDisposable.Dispose) => Dispose(),
                $"get_{nameof(IConsumer<string, string>.MemberId)}" => disposed
                    ? throw new ObjectDisposedException("handle is destroyed")
                    : memberId,
                nameof(IConsumer<string, string>.Consume) => null,
                _ => throw new NotSupportedException(targetMethod.Name)
            };

        private object? Dispose()
        {
            disposed = true;
            return null;
        }
    }
}

using System.Reflection;
using System.Text;
using Confluent.Kafka;
using Ogooreck.API;
using Ogooreck.Kafka.Tests.Fixtures;
using Ogooreck.Sample.Kafka.Events;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.API.ApiSpecification;
using static Ogooreck.Kafka.Tests.Fixtures.ShopRequests;

namespace Ogooreck.Kafka.Tests.Decorating;

public class CrossAppPublishOrderTests(KafkaBroker broker)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AppBFinishingItsReactionBeforeAppAProduceResumes_StillRecordsInCausalOrder()
    {
        var cartId = Guid.NewGuid();
        var topic = await broker.NewTopic();
        var appBPublishedShipOrder = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sharedPlugin = KafkaPlugin.Decorating()
            .MessageTypes(typeof(CartConfirmed), typeof(OrderPlaced), typeof(ShipOrder));

        await using var appA = new KafkaApi(broker, AppSettings.Own(topic) with { Shipping = false },
            new ProducerWrapPlugin((method, args, call) =>
                method == nameof(IProducer<string, string>.ProduceAsync) && IsMessageType(args, typeof(OrderPlaced))
                    ? DelayAfter((Task<DeliveryResult<string, string>>)call()!, appBPublishedShipOrder.Task)
                    : call()),
            sharedPlugin);

        await using var appB = new KafkaApi(broker, AppSettings.Own(topic),
            sharedPlugin,
            new ProducerWrapPlugin((method, args, call) =>
                method == nameof(IProducer<string, string>.ProduceAsync) && IsMessageType(args, typeof(ShipOrder))
                    ? SignalAfter((Task<DeliveryResult<string, string>>)call()!, appBPublishedShipOrder)
                    : call()));

        await appA.Given(On(appB, GetCart(cartId)))
            .When(CheckOut(cartId))
            .Then([
                ExpectResponse(NoContent),
                ExpectPublishedIn(sharedPlugin.Published,
                    new CartConfirmed(cartId),
                    new OrderPlaced(cartId),
                    new ShipOrder(cartId))
            ], Ct);
    }

    private static bool IsMessageType(object?[] args, Type expected) =>
        args.Length > 1
        && args[1] is Message<string, string> message
        && message.Headers?.TryGetLastBytes("messageType", out var raw) == true
        && Encoding.UTF8.GetString(raw) == expected.FullName;

    private static async Task<DeliveryResult<string, string>> DelayAfter(Task<DeliveryResult<string, string>> producing, Task gate)
    {
        var result = await producing;
        await gate;
        return result;
    }

    private static async Task<DeliveryResult<string, string>> SignalAfter(Task<DeliveryResult<string, string>> producing,
        TaskCompletionSource signal)
    {
        var result = await producing;
        signal.TrySetResult();
        return result;
    }

    private sealed class ProducerWrapPlugin(Func<string, object?[], Func<object?>, object?> around): ISpecificationPlugin
    {
        public void Register(SpecificationPluginRegistration registration) =>
            registration.Services(services =>
                services.Decorate<IProducer<string, string>>(inner => ProducerInterceptor.Create(inner, around)));
    }

    private class ProducerInterceptor: DispatchProxy
    {
        private IProducer<string, string> inner = null!;
        private Func<string, object?[], Func<object?>, object?> around = null!;

        public static IProducer<string, string> Create(IProducer<string, string> inner,
            Func<string, object?[], Func<object?>, object?> around)
        {
            var proxy = Create<IProducer<string, string>, ProducerInterceptor>();
            var interceptor = (ProducerInterceptor)(object)proxy;
            interceptor.inner = inner;
            interceptor.around = around;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            around(targetMethod!.Name, args ?? [], () =>
                targetMethod.Invoke(inner, BindingFlags.DoNotWrapExceptions, null, args, null));
    }
}

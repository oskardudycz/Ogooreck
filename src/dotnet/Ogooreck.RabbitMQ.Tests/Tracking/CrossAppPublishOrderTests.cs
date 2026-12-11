using System.Reflection;
using Microsoft.AspNetCore.Mvc.Testing;
using Ogooreck.API;
using Ogooreck.RabbitMQ.Tests.Fixtures;
using Ogooreck.Sample.RabbitMQ.Events;
using RabbitMQ.Client;
using Xunit;
using static System.Net.HttpStatusCode;
using static Ogooreck.API.ApiSpecification;
using static Ogooreck.RabbitMQ.Tests.Fixtures.ShopRequests;

namespace Ogooreck.RabbitMQ.Tests.Tracking;

public class CrossAppPublishOrderTests(RabbitMQBroker broker)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AppBFinishingItsReactionBeforeAppAPublishResumes_StillRecordsInCausalOrder()
    {
        var cartId = Guid.NewGuid();
        var queues = QueueNames.Unique();
        var appBPublishedShipOrder = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sharedPlugin = RabbitMQPlugin.Decorating()
            .MessageTypes(typeof(CartConfirmed), typeof(OrderPlaced), typeof(ShipOrder));

        await using var appA = For<Program>(HostFor(queues, shipOrders: false))
            .Use(new ChannelWrapPlugin((inner, method, args, call) =>
                method == nameof(IChannel.BasicPublishAsync) && args[1]?.ToString() == nameof(OrderPlaced)
                    ? DelayAfter(call(), appBPublishedShipOrder.Task)
                    : call()))
            .Use(sharedPlugin);

        await using var appB = For<Program>(HostFor(queues, shipOrders: true))
            .Use(sharedPlugin)
            .Use(new ChannelWrapPlugin((inner, method, args, call) =>
                method == nameof(IChannel.BasicPublishAsync) && args[1]?.ToString() == nameof(ShipOrder)
                    ? SignalAfter(call(), appBPublishedShipOrder)
                    : call()));

        await appA.Given(On(appB, Get("/shipping")))
            .When(CheckOut(cartId))
            .Then([
                ExpectResponse(Accepted),
                ExpectPublishedIn(sharedPlugin.Published,
                    new CartConfirmed(cartId),
                    new OrderPlaced(cartId),
                    new ShipOrder(cartId))
            ], Ct);
    }

    private Func<WebApplicationFactory<Program>, WebApplicationFactory<Program>> HostFor(QueueNames queues, bool shipOrders) =>
        factory => factory.WithWebHostBuilder(builder => builder
            .UseSetting("RabbitMQ:ConnectionString", broker.ConnectionString)
            .UseSetting("RabbitMQ:Exchange", queues.Exchange)
            .UseSetting("RabbitMQ:ShippingQueue", queues.ShippingQueue)
            .UseSetting("RabbitMQ:ShipOrders", $"{shipOrders}"));

    private static ValueTask DelayAfter(object? result, Task gate) =>
        new(AwaitBoth(((ValueTask)result!).AsTask(), gate));

    private static async Task AwaitBoth(Task publish, Task gate)
    {
        await publish;
        await gate;
    }

    private static ValueTask SignalAfter(object? result, TaskCompletionSource signal) =>
        new(AwaitAndSignal(((ValueTask)result!).AsTask(), signal));

    private static async Task AwaitAndSignal(Task publish, TaskCompletionSource signal)
    {
        await publish;
        signal.TrySetResult();
    }

    private sealed class ChannelWrapPlugin(Func<IChannel, string, object?[], Func<object?>, object?> around): ISpecificationPlugin
    {
        public void Register(SpecificationPluginRegistration registration) =>
            registration.Services(services => services.Decorate<IConnection>(inner => ConnectionInterceptor.Create(inner, around)));
    }

    private class ConnectionInterceptor: DispatchProxy
    {
        private IConnection inner = null!;
        private Func<IChannel, string, object?[], Func<object?>, object?> around = null!;

        public static IConnection Create(IConnection inner, Func<IChannel, string, object?[], Func<object?>, object?> around)
        {
            var proxy = Create<IConnection, ConnectionInterceptor>();
            var interceptor = (ConnectionInterceptor)(object)proxy;
            interceptor.inner = inner;
            interceptor.around = around;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var result = targetMethod!.Invoke(inner, BindingFlags.DoNotWrapExceptions, null, args, null);
            return targetMethod.Name == nameof(IConnection.CreateChannelAsync)
                ? WrapChannel((Task<IChannel>)result!)
                : result;
        }

        private async Task<IChannel> WrapChannel(Task<IChannel> creating) =>
            ChannelInterceptor.Create(await creating, around);
    }

    private class ChannelInterceptor: DispatchProxy
    {
        private IChannel inner = null!;
        private Func<IChannel, string, object?[], Func<object?>, object?> around = null!;

        public static IChannel Create(IChannel inner, Func<IChannel, string, object?[], Func<object?>, object?> around)
        {
            var proxy = Create<IChannel, ChannelInterceptor>();
            var interceptor = (ChannelInterceptor)(object)proxy;
            interceptor.inner = inner;
            interceptor.around = around;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            around(inner, targetMethod!.Name, args ?? [], () =>
                targetMethod.Invoke(inner, BindingFlags.DoNotWrapExceptions, null, args, null));
    }
}

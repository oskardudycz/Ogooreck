using Microsoft.Extensions.DependencyInjection;
using Ogooreck.API;
using Xunit;

namespace Ogooreck.Tests.API.Messages;

public class DecorationTests
{
    public interface IGreeter
    {
        public string Greet(string name);
    }

    public sealed class Greeter: IGreeter
    {
        public string Greet(string name) => $"Hello {name}";
    }

    public sealed class Loud(IGreeter inner): IGreeter
    {
        public string Greet(string name) => inner.Greet(name).ToUpperInvariant();
    }

    public sealed class GreeterWithDependency(Prefix prefix): IGreeter
    {
        public string Greet(string name) => $"{prefix.Value} {name}";
    }

    public sealed record Prefix(string Value);

    public interface IShop
    {
        public void Close();

        public int Count();

        public List<string> Names();

        public Task OpenAsync(string name);

        public Task<int> PlaceAsync(string order);

        public ValueTask ShipAsync(string order);

        public ValueTask<int> ReturnAsync(string order);

        public Task BreakAsync(string name);
    }

    public sealed class Shop: IShop
    {
        public void Close() => throw new TimeZoneNotFoundException("closed for good");

        public int Count() => 3;

        public List<string> Names() => ["socks"];

        public async Task OpenAsync(string name) => await Task.Yield();

        public async Task<int> PlaceAsync(string order)
        {
            await Task.Yield();
            return order.Length;
        }

        public async ValueTask ShipAsync(string order) => await Task.Yield();

        public async ValueTask<int> ReturnAsync(string order)
        {
            await Task.Yield();
            return order.Length;
        }

        public async Task BreakAsync(string name)
        {
            await Task.Yield();
            throw new TimeZoneNotFoundException("the shop is on fire");
        }
    }

    public interface IOutbox
    {
        public Task SendAsync(string message);
    }

    public sealed class Outbox: IOutbox
    {
        public Dictionary<string, TaskCompletionSource> Deliveries { get; } = [];

        public Task SendAsync(string message)
        {
            var delivery = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Deliveries[message] = delivery;
            return delivery.Task;
        }
    }

    public interface ITracedOutbox
    {
        public Task SendAsync(string message, string traceparent);
    }

    public sealed class TracedOutbox: ITracedOutbox
    {
        public Dictionary<string, TaskCompletionSource> Deliveries { get; } = [];

        public Task SendAsync(string message, string traceparent)
        {
            var delivery = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Deliveries[message] = delivery;
            return delivery.Task;
        }
    }

    private static string GreetWith(IServiceCollection services, string name)
    {
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IGreeter>().Greet(name);
    }

    [Fact]
    public void DecoratingAService_WrapsTheUnkeyedRegistrationAndLeavesKeyedOnes()
    {
        var services = new ServiceCollection()
            .AddSingleton<IGreeter, Greeter>()
            .AddKeyedSingleton<IGreeter, Greeter>("quiet")
            .AddSingleton(new Prefix("Hi"));

        services.Decorate<IGreeter>(inner => new Loud(inner));

        using var provider = services.BuildServiceProvider();
        Assert.Equal("HELLO ANN", provider.GetRequiredService<IGreeter>().Greet("Ann"));
        Assert.Equal("Hello Ann", provider.GetRequiredKeyedService<IGreeter>("quiet").Greet("Ann"));
    }

    [Fact]
    public void DecoratingInstanceFactoryAndTypeRegistrations_KeepsTheirLifetime()
    {
        var instance = new ServiceCollection().AddSingleton<IGreeter>(new Greeter());
        var factory = new ServiceCollection().AddScoped<IGreeter>(_ => new Greeter());
        var type = new ServiceCollection().AddTransient<IGreeter, Greeter>();

        foreach (var services in new[] { instance, factory, type })
            services.Decorate<IGreeter>(inner => new Loud(inner));

        Assert.Equal("HELLO ANN", GreetWith(instance, "Ann"));
        Assert.Equal("HELLO ANN", GreetWith(factory, "Ann"));
        Assert.Equal("HELLO ANN", GreetWith(type, "Ann"));
        Assert.Equal([ServiceLifetime.Singleton, ServiceLifetime.Scoped, ServiceLifetime.Transient],
            new[] { instance, factory, type }.Select(services => services.Single().Lifetime));
    }

    [Fact]
    public void DecoratingAScopedService_KeepsItScoped()
    {
        var services = new ServiceCollection().AddScoped<IGreeter, Greeter>();
        services.Decorate<IGreeter>(inner => new Loud(inner));
        using var provider = services.BuildServiceProvider();

        using var first = provider.CreateScope();
        using var second = provider.CreateScope();

        Assert.Same(first.ServiceProvider.GetRequiredService<IGreeter>(), first.ServiceProvider.GetRequiredService<IGreeter>());
        Assert.NotSame(first.ServiceProvider.GetRequiredService<IGreeter>(), second.ServiceProvider.GetRequiredService<IGreeter>());
    }

    [Fact]
    public void DecoratingAService_ResolvesTheOriginalsDependenciesAndPassesTheProvider()
    {
        var services = new ServiceCollection().AddSingleton(new Prefix("Hi")).AddSingleton<IGreeter, GreeterWithDependency>();
        services.Decorate<IGreeter>((inner, provider) => provider.GetRequiredService<Prefix>().Value == "Hi" ? new Loud(inner) : inner);

        Assert.Equal("HI ANN", GreetWith(services, "Ann"));
    }

    [Fact]
    public void DecoratingAServiceRegisteredTwice_WrapsTheLastRegistration()
    {
        var services = new ServiceCollection()
            .AddSingleton<IGreeter, Greeter>()
            .AddKeyedSingleton<IGreeter>("later", new Greeter())
            .AddSingleton<IGreeter>(new GreeterWithDependency(new Prefix("Last")));

        services.Decorate<IGreeter>(inner => new Loud(inner));

        Assert.Equal("LAST ANN", GreetWith(services, "Ann"));
        Assert.Equal(typeof(Greeter), services[0].ImplementationType);
        Assert.Equal("later", services[1].ServiceKey);
    }

    [Fact]
    public void DecoratingAServiceThatIsNotRegistered_FailsNamingIt()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().Decorate<IGreeter>(inner => inner));

        Assert.Equal(
            "Decorate<IGreeter> found no registration of Ogooreck.Tests.API.Messages.DecorationTests+IGreeter: the app must register it for a plugin to decorate it.",
            error.Message);
    }

    [Fact]
    public async Task RecordingCalls_RecordsOnlySuccessfulOnesAndRethrowsTheOriginalException()
    {
        var recorded = new List<string>();
        var shop = CallRecorder.Wrap<IShop>(new Shop(), nameof(IShop.BreakAsync), args => recorded.Add((string)args[0]!));
        var syncRecorded = new List<string>();
        var syncShop = CallRecorder.Wrap<IShop>(new Shop(), nameof(IShop.Close), args => syncRecorded.Add("closed"));

        var asyncError = await Assert.ThrowsAsync<TimeZoneNotFoundException>(() => shop.BreakAsync("socks"));
        var syncError = Assert.Throws<TimeZoneNotFoundException>(syncShop.Close);

        Assert.Equal("the shop is on fire", asyncError.Message);
        Assert.Equal("closed for good", syncError.Message);
        Assert.Empty(recorded);
        Assert.Empty(syncRecorded);
    }

    [Fact]
    public async Task RecordingCallsOfTaskMethods_RecordsTheirArgumentsOnceWhenTheyComplete()
    {
        var recorded = new List<object?[]>();
        var shop = CallRecorder.Wrap<IShop>(new Shop(), nameof(IShop.OpenAsync), recorded.Add);

        await shop.OpenAsync("socks");
        var placed = await CallRecorder.Wrap<IShop>(new Shop(), nameof(IShop.PlaceAsync), recorded.Add).PlaceAsync("order-1");

        Assert.Equal(7, placed);
        Assert.Equal([["socks"], ["order-1"]], recorded);
    }

    [Fact]
    public async Task RecordingCallsOfValueTaskMethods_RecordsOnSuccessAndAwaitsOnce()
    {
        var recorded = new List<object?[]>();

        await CallRecorder.Wrap<IShop>(new Shop(), nameof(IShop.ShipAsync), recorded.Add).ShipAsync("order-1");
        var returned = await CallRecorder.Wrap<IShop>(new Shop(), nameof(IShop.ReturnAsync), recorded.Add).ReturnAsync("order-22");

        Assert.Equal(8, returned);
        Assert.Equal([["order-1"], ["order-22"]], recorded);
    }

    [Fact]
    public void RecordingCallsOfOtherMethods_ForwardsThemAndRecordsSynchronousOnesOnReturn()
    {
        var recorded = new List<object?[]>();
        var shop = CallRecorder.Wrap<IShop>(new Shop(), nameof(IShop.Count), recorded.Add);
        var names = CallRecorder.Wrap<IShop>(new Shop(), nameof(IShop.Count), recorded.Add);

        Assert.Equal(3, shop.Count());
        Assert.Equal(["socks"], names.Names());
        Assert.Single(recorded);
    }

    [Fact]
    public void RecordingACallReturningAGenericNonTask_RecordsItAsSynchronous()
    {
        var recorded = new List<object?[]>();
        var shop = CallRecorder.Wrap<IShop>(new Shop(), nameof(IShop.Names), recorded.Add);

        Assert.Equal(["socks"], shop.Names());
        Assert.Single(recorded);
    }

    [Fact]
    public async Task RecordingCallsThatCompleteOutOfOrder_RecordsThemInCallOrder()
    {
        var recorded = new List<object?[]>();
        var outbox = new Outbox();
        var recording = CallRecorder.Wrap<IOutbox>(outbox, nameof(IOutbox.SendAsync), recorded.Add);

        var orderPlaced = recording.SendAsync("OrderPlaced");
        var shipOrder = recording.SendAsync("ShipOrder");
        outbox.Deliveries["ShipOrder"].SetResult();
        await shipOrder;
        var beforeOrderPlaced = recorded.ToArray();
        outbox.Deliveries["OrderPlaced"].SetResult();
        await orderPlaced;

        Assert.Empty(beforeOrderPlaced);
        Assert.Equal([["OrderPlaced"], ["ShipOrder"]], recorded);
    }

    [Fact]
    public async Task RecordingCallsAfterOneThatFails_RecordsThemWithoutTheFailedOne()
    {
        var recorded = new List<object?[]>();
        var outbox = new Outbox();
        var recording = CallRecorder.Wrap<IOutbox>(outbox, nameof(IOutbox.SendAsync), recorded.Add);

        var orderPlaced = recording.SendAsync("OrderPlaced");
        var shipOrder = recording.SendAsync("ShipOrder");
        outbox.Deliveries["ShipOrder"].SetResult();
        await shipOrder;
        outbox.Deliveries["OrderPlaced"].SetException(new TimeZoneNotFoundException("broker is down"));
        var error = await Assert.ThrowsAsync<TimeZoneNotFoundException>(() => orderPlaced);

        Assert.Equal("broker is down", error.Message);
        Assert.Equal([["ShipOrder"]], recorded);
    }

    [Fact]
    public async Task RecordingCallsOfTwoServicesSharingACallOrder_RecordsThemInCallOrderAcrossBoth()
    {
        var recorded = new List<object?[]>();
        var order = new CallOrder();
        var publishing = new Outbox();
        var consuming = new Outbox();
        var publishingChannel = CallRecorder.Wrap<IOutbox>(publishing, nameof(IOutbox.SendAsync), recorded.Add, order);
        var consumingChannel = CallRecorder.Wrap<IOutbox>(consuming, nameof(IOutbox.SendAsync), recorded.Add, order);

        var orderPlaced = publishingChannel.SendAsync("OrderPlaced");
        var shipOrder = consumingChannel.SendAsync("ShipOrder");
        consuming.Deliveries["ShipOrder"].SetResult();
        await shipOrder;
        publishing.Deliveries["OrderPlaced"].SetResult();
        await orderPlaced;

        Assert.Equal([["OrderPlaced"], ["ShipOrder"]], recorded);
    }

    [Fact]
    public async Task RecordingACallMadeAfterAnUnfinishedCallOfAnotherTrace_RecordsItWithoutWaiting()
    {
        const string anotherTest = "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01";
        const string thisTest = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01";
        var recorded = new List<object?[]>();
        var outbox = new TracedOutbox();
        var recording = CallRecorder.Wrap<ITracedOutbox>(outbox, nameof(ITracedOutbox.SendAsync), recorded.Add,
            new CallOrder(arguments => (string?)arguments[1]));

        var orderShipped = recording.SendAsync("OrderShipped", anotherTest);
        var orderPlaced = recording.SendAsync("OrderPlaced", thisTest);
        outbox.Deliveries["OrderPlaced"].SetResult();
        await orderPlaced;
        var beforeOrderShipped = recorded.ToArray();
        outbox.Deliveries["OrderShipped"].SetResult();
        await orderShipped;

        Assert.Equal([["OrderPlaced", thisTest]], beforeOrderShipped);
        Assert.Equal([["OrderPlaced", thisTest], ["OrderShipped", anotherTest]], recorded);
    }

    [Fact]
    public async Task RecordingCallsOfOneTraceThatCompleteOutOfOrder_RecordsThemInCallOrder()
    {
        const string fromTheRequest = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01";
        const string fromAConsumer = "00-0af7651916cd43dd8448eb211c80319c-53995c3f42cd8ad8-01";
        var recorded = new List<object?[]>();
        var outbox = new TracedOutbox();
        var recording = CallRecorder.Wrap<ITracedOutbox>(outbox, nameof(ITracedOutbox.SendAsync), recorded.Add,
            new CallOrder(arguments => (string?)arguments[1]));

        var orderPlaced = recording.SendAsync("OrderPlaced", fromTheRequest);
        var shipOrder = recording.SendAsync("ShipOrder", fromAConsumer);
        outbox.Deliveries["ShipOrder"].SetResult();
        await shipOrder;
        var beforeOrderPlaced = recorded.ToArray();
        outbox.Deliveries["OrderPlaced"].SetResult();
        await orderPlaced;

        Assert.Empty(beforeOrderPlaced);
        Assert.Equal([["OrderPlaced", fromTheRequest], ["ShipOrder", fromAConsumer]], recorded);
    }

    [Fact]
    public async Task RecordingCallsOfTwoServicesSharingACallOrderWithPerServiceTraceparent_RecordsThemInCallOrder()
    {
        const string fromAppA = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01";
        const string fromAppB = "00-0af7651916cd43dd8448eb211c80319c-53995c3f42cd8ad8-01";
        var recorded = new List<object?[]>();
        var order = new CallOrder();
        var appAOutbox = new TracedOutbox();
        var appBOutbox = new TracedOutbox();
        var appA = CallRecorder.Wrap<ITracedOutbox>(appAOutbox, nameof(ITracedOutbox.SendAsync), recorded.Add, order,
            arguments => (string?)arguments[1]);
        var appB = CallRecorder.Wrap<ITracedOutbox>(appBOutbox, nameof(ITracedOutbox.SendAsync), recorded.Add, order,
            arguments => (string?)arguments[1]);

        var eventA = appA.SendAsync("EventA", fromAppA);
        var commandB = appB.SendAsync("CommandB", fromAppB);
        appBOutbox.Deliveries["CommandB"].SetResult();
        await commandB;
        var beforeEventA = recorded.ToArray();
        appAOutbox.Deliveries["EventA"].SetResult();
        await eventA;

        Assert.Empty(beforeEventA);
        Assert.Equal([["EventA", fromAppA], ["CommandB", fromAppB]], recorded);
    }
}

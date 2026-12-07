using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Ogooreck.API;
using Ogooreck.Assertions;
using Xunit;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.Tests.API.Plugins;

public class PluginTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ApiSpecification Api() => For(() => Task.FromResult(new Uri("http://localhost")));

    private static Task<PublishRequest> PublishedBy(ApiSpecification api)
    {
        var published = new TaskCompletionSource<PublishRequest>();
        api.Use(new PublishingPlugin((request, _) =>
        {
            published.SetResult(request);
            return Task.CompletedTask;
        }));
        return published.Task;
    }

    private sealed class PublishingPlugin(Func<PublishRequest, CancellationToken, Task> publish): ISpecificationPlugin
    {
        public void Register(SpecificationPluginRegistration registration) => registration.Publishing(publish);
    }

    private sealed class OtherPublishingPlugin(Func<PublishRequest, CancellationToken, Task> publish): ISpecificationPlugin
    {
        public void Register(SpecificationPluginRegistration registration) => registration.Publishing(publish);
    }

    private sealed class ServicesPlugin: ISpecificationPlugin
    {
        public void Register(SpecificationPluginRegistration registration) =>
            registration.Services(services => services.AddSingleton("registered"));
    }

    private sealed class DeadlinePlugin: ISpecificationPlugin
    {
        public TimeSpan Seen { get; private set; }

        public void Register(SpecificationPluginRegistration registration) =>
            registration.CatchUp(_ =>
            {
                Seen = registration.Deadline;
                return Task.CompletedTask;
            });
    }

    private sealed class AppServicesPlugin: ISpecificationPlugin
    {
        public Func<IServiceProvider> AppServices { get; private set; } = null!;

        public void Register(SpecificationPluginRegistration registration) => AppServices = () => registration.AppServices;
    }

    private sealed class StartingPlugin(string name, List<string> events, bool fails = false): ISpecificationPlugin
    {
        public void Register(SpecificationPluginRegistration registration) =>
            registration.Starting(_ =>
            {
                events.Add($"{name} starts");
                return fails ? throw new TimeZoneNotFoundException($"{name} is unreachable") : Task.CompletedTask;
            });
    }

    private sealed class StuckStartPlugin(FakeTimeProvider clock): ISpecificationPlugin
    {
        public int Starts { get; private set; }

        public void Register(SpecificationPluginRegistration registration) =>
            registration.Starting(new StuckStart(this, clock));

        private sealed class StuckStart(StuckStartPlugin plugin, FakeTimeProvider clock): ICatchUp
        {
            public async Task CatchUp(CatchUpContext context)
            {
                plugin.Starts++;
                context.NotCaughtUp("Kafka consumer group shop-shipping", "has no partitions assigned");
                clock.Advance(TimeSpan.FromSeconds(2));
                await new TaskCompletionSource().Task;
            }
        }
    }

    private sealed class SlowToStopStartPlugin(FakeTimeProvider clock): ISpecificationPlugin
    {
        public bool Stopped { get; private set; }

        public void Register(SpecificationPluginRegistration registration) =>
            registration.Starting(new SlowToStopStart(this, clock));

        private sealed class SlowToStopStart(SlowToStopStartPlugin plugin, FakeTimeProvider clock): ICatchUp
        {
            public async Task CatchUp(CatchUpContext context)
            {
                context.NotCaughtUp("Kafka consumer group shop-shipping", "has no partitions assigned");
                clock.Advance(TimeSpan.FromSeconds(1));
                try
                {
                    await Task.Delay(Timeout.Infinite, context.Token);
                }
                finally
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(50), CancellationToken.None);
                    plugin.Stopped = true;
                }
            }
        }
    }

    public record OrderPlaced(Guid CartId);

    private sealed class FailingStartPlugin(Guid cartId): ISpecificationPlugin
    {
        public void Register(SpecificationPluginRegistration registration) =>
            registration.Starting(new FailingStart(cartId));

        private sealed class FailingStart(Guid cartId): ICatchUp
        {
            public async Task CatchUp(CatchUpContext context)
            {
                context.Failed("Kafka consumer group shop-shipping", new Observed(new OrderPlaced(cartId), null),
                    new InvalidOperationException("the record can't be read"));
                await Task.Delay(Timeout.Infinite, context.Token);
            }
        }
    }

    private sealed class StuckStartFunctionPlugin(FakeTimeProvider clock): ISpecificationPlugin
    {
        public void Register(SpecificationPluginRegistration registration) =>
            registration.Starting(ct =>
            {
                clock.Advance(TimeSpan.FromSeconds(1));
                return Task.Delay(Timeout.Infinite, ct);
            });
    }

    private class OrderedPlugin(string name, List<string> events): ISpecificationPlugin
    {
        public virtual void Register(SpecificationPluginRegistration registration) =>
            registration.CatchUp(_ =>
            {
                events.Add(name);
                return Task.CompletedTask;
            });
    }

    private sealed class DerivedOrderedPlugin(OrderedPlugin origin, string name, List<string> events)
        : OrderedPlugin(name, events), IDerivedPlugin
    {
        public object Origin => origin;
    }

    [Fact]
    public async Task PublishingThroughASecondPlugin_FailsNamingBoth()
    {
        await using var api = Api();
        api.Use(new PublishingPlugin((_, _) => Task.CompletedTask));

        var error = Assert.Throws<InvalidOperationException>(() =>
            api.Use(new OtherPublishingPlugin((_, _) => Task.CompletedTask)));

        Assert.Equal(
            "OtherPublishingPlugin can't set the publish function, because PublishingPlugin already did: a specification has one publish function.",
            error.Message);
    }

    [Fact]
    public async Task PublishingDirectlyAfterAPlugin_FailsNamingBoth()
    {
        await using var api = Api();
        api.Use(new PublishingPlugin((_, _) => Task.CompletedTask));

        var error = Assert.Throws<InvalidOperationException>(() => api.Publishing((_, _) => Task.CompletedTask));

        Assert.Equal(
            "a direct Publishing(...) call can't set the publish function, because PublishingPlugin already did: a specification has one publish function.",
            error.Message);
    }

    [Fact]
    public async Task ReplacingAPublishingPluginWithOneMadeFromIt_PublishesThroughTheReplacement()
    {
        await using var api = Api();
        var first = new List<string>();
        var second = new List<string>();
        var original = new ReplaceablePublishingPlugin(first);
        api.Use(original).Use(original.With(second));

        await api.Given().When(Publish("payment")).Then([], Ct);

        Assert.Empty(first);
        Assert.Equal(["payment"], second);
    }

    private sealed class ReplaceablePublishingPlugin(List<string> into, ReplaceablePublishingPlugin? origin = null)
        : IDerivedPlugin
    {
        public object Origin => origin ?? this;

        public ReplaceablePublishingPlugin With(List<string> other) => new(other, (ReplaceablePublishingPlugin)Origin);

        public void Register(SpecificationPluginRegistration registration) =>
            registration.Publishing((request, _) =>
            {
                into.AddRange(request.Messages.Cast<string>());
                return Task.CompletedTask;
            });
    }

    [Fact]
    public async Task UsingAPluginWithServicesOutOfProcess_FailsNamingIt()
    {
        await using var api = Api();

        var error = Assert.Throws<InvalidOperationException>(() => api.Use(new ServicesPlugin()));

        Assert.StartsWith("Plugin ServicesPlugin calls Services(...), but decorating the app's services needs ApiSpecification<TProgram>",
            error.Message);
    }

    [Fact]
    public async Task ReadingTheAppsServicesOutOfProcess_FailsSayingItNeedsTheAppInProcess()
    {
        await using var api = Api();
        var plugin = new AppServicesPlugin();
        api.Use(plugin);

        var error = Assert.Throws<InvalidOperationException>(() => plugin.AppServices());

        Assert.StartsWith("AppServices needs ApiSpecification<TProgram>", error.Message);
    }

    [Fact]
    public async Task SettingTheDeadlineAfterThePlugin_GivesThePluginThatDeadline()
    {
        await using var api = Api();
        var plugin = new DeadlinePlugin();

        await api.Use(plugin).Deadline(TimeSpan.FromSeconds(7)).Given().When(Action(_ => Task.CompletedTask)).Then([], Ct);

        Assert.Equal(TimeSpan.FromSeconds(7), plugin.Seen);
    }

    [Fact]
    public async Task StartingPlugins_RunsEachOnceBeforeTheFirstStepInTheOrderAdded()
    {
        await using var api = Api();
        var events = new List<string>();
        api.Use(new StartingPlugin("first", events)).Use(new StartingPlugin("second", events));

        await api.Given(Action(_ =>
            {
                events.Add("step 1");
                return Task.CompletedTask;
            }))
            .When(Action(_ =>
            {
                events.Add("step 2");
                return Task.CompletedTask;
            }))
            .Then([], Ct);
        await api.Given().When(Action(_ => Task.CompletedTask)).Then([], Ct);

        Assert.Equal(["first starts", "second starts", "step 1", "step 2"], events);
    }

    [Fact]
    public async Task PluginStartThatFails_FailsEveryStepNamingThePlugin()
    {
        await using var api = Api();
        var events = new List<string>();
        api.Use(new StartingPlugin("broker", events, fails: true));

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given().When(Action(_ => Task.CompletedTask)).Then([], Ct));
        var again = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given().When(Action(_ => Task.CompletedTask)).Then([], Ct));

        Assert.Equal("When action: plugin StartingPlugin failed to start: broker is unreachable", error.Message);
        Assert.IsType<TimeZoneNotFoundException>(error.InnerException);
        Assert.Same(error, again);
        Assert.Equal(["broker starts"], events);
    }

    [Fact]
    public async Task PluginStartThatNeverEnds_FailsAtTheDeadlineWithItsProgress()
    {
        var clock = new FakeTimeProvider();
        await using var api = Api().Clock(clock).Deadline(TimeSpan.FromSeconds(1)).Use(new StuckStartPlugin(clock));

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given(Action(_ => Task.CompletedTask)).When(Action(_ => Task.CompletedTask)).Then([], Ct));

        Assert.Equal(
            "Given step 1 action: plugin StuckStartPlugin didn't start within 00:00:01. It kept running after Ogooreck cancelled it. Kafka consumer group shop-shipping: has no partitions assigned.",
            error.Message);
    }

    [Fact]
    public async Task PluginStartPastTheDeadline_FailsOnceItHasStopped()
    {
        var clock = new FakeTimeProvider();
        var plugin = new SlowToStopStartPlugin(clock);
        await using var api = Api().Clock(clock).Deadline(TimeSpan.FromSeconds(1)).Use(plugin);

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given().When(Action(_ => Task.CompletedTask)).Then([], Ct));

        Assert.True(plugin.Stopped);
        Assert.Equal(
            "When action: plugin SlowToStopStartPlugin didn't start within 00:00:01. Kafka consumer group shop-shipping: has no partitions assigned.",
            error.Message);
    }

    [Fact]
    public async Task PluginStartThatReachedTheDeadline_FailsTheNextStepTheSameWay()
    {
        var clock = new FakeTimeProvider();
        var plugin = new StuckStartPlugin(clock);
        await using var api = Api().Clock(clock).Deadline(TimeSpan.FromSeconds(1)).Use(plugin);

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given().When(Action(_ => Task.CompletedTask)).Then([], Ct));
        var again = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given().When(Action(_ => Task.CompletedTask)).Then([], Ct));

        Assert.Equal(error.Message, again.Message);
        Assert.Equal(1, plugin.Starts);
    }

    [Fact]
    public async Task PluginStartThatReportsAFailure_FailsTheFirstStepAtOnce()
    {
        var cartId = Guid.NewGuid();
        await using var api = Api().Clock(new FakeTimeProvider()).Use(new FailingStartPlugin(cartId));

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given().When(Action(_ => Task.CompletedTask)).Then([], Ct));

        Assert.Equal(
            $"When action: plugin FailingStartPlugin failed to start: Kafka consumer group shop-shipping failed on OrderPlaced {{\"cartId\":\"{cartId}\"}}: the record can't be read",
            error.Message);
    }

    [Fact]
    public async Task PluginStartFunctionThatNeverEnds_FailsAtTheDeadline()
    {
        var clock = new FakeTimeProvider();
        await using var api = Api().Clock(clock).Deadline(TimeSpan.FromSeconds(1)).Use(new StuckStartFunctionPlugin(clock));

        var error = await Assert.ThrowsAsync<AssertionException>(() =>
            api.Given().When(Action(_ => Task.CompletedTask)).Then([], Ct));

        Assert.Equal("When action: plugin StuckStartFunctionPlugin didn't start within 00:00:01.", error.Message);
    }

    [Fact]
    public async Task UsingAPluginMadeFromAnother_ReplacesItInPlace()
    {
        await using var api = Api();
        var events = new List<string>();
        var original = new OrderedPlugin("original", events);

        api.Use(original)
            .Use(new OrderedPlugin("other", events))
            .Use(new DerivedOrderedPlugin(original, "derived", events));
        await api.Given().When(Action(_ => Task.CompletedTask)).Then([], Ct);

        Assert.Equal(["derived", "other"], events);
    }

    [Fact]
    public async Task UsingTheOriginalAfterAPluginMadeFromIt_ReplacesThatPlugin()
    {
        await using var api = Api();
        var events = new List<string>();
        var original = new OrderedPlugin("original", events);

        api.Use(new DerivedOrderedPlugin(original, "derived", events)).Use(original);
        await api.Given().When(Action(_ => Task.CompletedTask)).Then([], Ct);

        Assert.Equal(["original"], events);
    }
}

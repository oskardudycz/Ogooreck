using System.Diagnostics;
using JasperFx.Events;
using JasperFx.Events.Daemon;
using JasperFx.Events.Projections;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using Ogooreck.API;

namespace Ogooreck.Marten;

internal sealed class ProjectionsCatchUp(SpecificationPluginRegistration registration, object origin, ShardSelection selection,
    Func<IEvent, Observed> read): ICatchUp
{
    public async Task CatchUp(CatchUpContext context)
    {
        var store = registration.AppServices.GetRequiredService<IDocumentStore>();
        var state = registration.AppServices.GetRequiredKeyedService<MartenState>(origin);
        var projections = ((StoreOptions)store.Options).Projections;
        var daemonRunning = projections.AsyncMode != DaemonMode.Disabled;
        using var waiting = MartenTracing.Source.StartActivity(ActivityKind.Internal,
            tags: [new("ogooreck.marten.daemon_running", daemonRunning)], name: "Marten wait for the async projections");
        if (!projections.HasAnyAsyncProjections())
            return;
        var target = state.Highest;
        if (!daemonRunning || target == 0)
            return;

        var projectionShards = store.Advanced.AllAsyncProjectionShardNames().Select(name => name.Identity).ToHashSet();
        var all = projections.AllShards().Select(shard => shard.Name).ToArray();
        var shards = (selection.Views.Length == 0 && selection.Names.Length == 0
                ? all
                : selection.Views.SelectMany(projections.AsyncShardsPublishingType).Concat(all.Where(name => selection.Names.Contains(name.Name))))
            .Where(name => !selection.Excluded.Contains(name.Name))
            .Select(name => name.Identity).ToHashSet();
        string ConsumerOf(string shard) =>
            projectionShards.Contains(shard) ? $"Marten projection {shard}" : $"Marten subscription {shard}";
        var tracker = store.Storage.Database.Tracker;
        var changes = new ShardChanges();
        using var subscription = tracker.Subscribe(changes);
        var failed = new HashSet<string>();
        while (true)
        {
            var changed = changes.Next();
            foreach (var deadLetter in state.TakeDeadLetters())
            {
                var shard = $"{deadLetter.ProjectionName}:{deadLetter.ShardName}";
                if (shards.Contains(shard))
                    context.Skipped(ConsumerOf(shard), read(state.EventAt(deadLetter.EventSequence)),
                        new InvalidOperationException(deadLetter.ExceptionMessage));
            }

            var current = shards.ToDictionary(shard => shard, shard => new ShardState(shard, 0));
            foreach (var shardState in tracker.CurrentStates().Where(shardState => shards.Contains(shardState.ShardName)))
                current[shardState.ShardName] = shardState;
            var behind = 0;
            foreach (var (shard, shardState) in current.Where(entry => !failed.Contains(entry.Key)))
            {
                if (shardState.Failure is { } failure)
                {
                    failed.Add(shard);
                    if (failure.Event is { } failedOn)
                        context.Failed(ConsumerOf(shard), read(state.EventAt(failedOn.Sequence)), shardState.Exception!);
                    else
                        context.Failed(ConsumerOf(shard), shardState.Exception!);
                }
                else if (shardState.Sequence >= target)
                    context.CaughtUp(ConsumerOf(shard));
                else
                {
                    behind++;
                    context.NotCaughtUp(ConsumerOf(shard), $"processed up to event {shardState.Sequence} of {target}");
                }
            }

            if (behind == 0)
                return;
            await changed.WaitAsync(context.Token);
        }
    }
}

internal sealed record ShardSelection(Type[] Views, string[] Names, string[] Excluded);

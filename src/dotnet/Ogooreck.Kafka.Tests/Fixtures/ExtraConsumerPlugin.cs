using Confluent.Kafka;
using Microsoft.Extensions.DependencyInjection;
using Ogooreck.API;

namespace Ogooreck.Kafka.Tests.Fixtures;

public sealed class ExtraConsumerPlugin(KafkaBroker broker, string groupId): ISpecificationPlugin
{
    public void Register(SpecificationPluginRegistration registration) =>
        registration.Services(services =>
            services.Insert(0, ServiceDescriptor.Transient<IConsumer<string, string>>(_ =>
                new ConsumerBuilder<string, string>(new ConsumerConfig
                {
                    BootstrapServers = broker.BootstrapServers,
                    GroupId = groupId,
                    AutoOffsetReset = AutoOffsetReset.Earliest
                }).Build())));
}

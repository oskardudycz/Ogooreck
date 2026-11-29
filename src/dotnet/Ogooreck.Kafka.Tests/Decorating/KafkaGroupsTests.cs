using Confluent.Kafka;
using Xunit;

namespace Ogooreck.Kafka.Tests.Decorating;

public class KafkaGroupsTests
{
    [Fact]
    public async Task DescribingNoGroups_AnswersWithoutAskingTheBroker()
    {
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = "localhost:1" }).Build();

        var groups = await KafkaGroups.Describe(admin, [], TimeSpan.FromSeconds(30));

        Assert.Empty(groups);
    }
}

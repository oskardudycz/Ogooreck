using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Ogooreck.API;
using Ogooreck.RabbitMQ.Tests.Fixtures;
using RabbitMQ.Client;
using Xunit;
using static Ogooreck.API.ApiSpecification;

namespace Ogooreck.RabbitMQ.Tests.CatchingUp;

public sealed class TestQueue(RabbitMQApi app)
{
    private readonly CancellationToken ct = TestContext.Current.CancellationToken;

    public string Name { get; } = $"test-{Guid.NewGuid():N}";

    public TestStep Consumed(Func<IChannel, ulong, int, Task> handle) =>
        Action(async _ =>
        {
            var connection = app.Services.Provider.GetRequiredService<IConnection>();
            var channel = await connection.CreateChannelAsync(cancellationToken: ct);
            await channel.QueueDeclareAsync(Name, durable: true, exclusive: false, autoDelete: true, cancellationToken: ct);
            await channel.BasicConsumeAsync(Name, false, new Handler(channel, handle), ct);
        });

    public TestStep Published(object message, Task? handlerStarted = null) =>
        Action(async _ =>
        {
            var connection = app.Services.Provider.GetRequiredService<IConnection>();
            await using var publishing = await connection.CreateChannelAsync(cancellationToken: ct);
            var properties = new BasicProperties
            {
                Headers = new Dictionary<string, object?> { ["messageType"] = Encoding.UTF8.GetBytes(message.GetType().FullName!) }
            };
            await publishing.BasicPublishAsync(string.Empty, Name, false, properties,
                JsonSerializer.SerializeToUtf8Bytes(message, message.GetType(), JsonSerializerOptions.Web), ct);
            if (handlerStarted is not null)
                await handlerStarted.WaitAsync(ct);
        });

    private sealed class Handler(IChannel channel, Func<IChannel, ulong, int, Task> handle): AsyncDefaultBasicConsumer(channel)
    {
        private int delivered;

        public override Task HandleBasicDeliverAsync(string consumerTag, ulong deliveryTag, bool redelivered, string exchange,
            string routingKey, IReadOnlyBasicProperties properties, ReadOnlyMemory<byte> body, CancellationToken cancellationToken = default) =>
            handle(Channel!, deliveryTag, ++delivered);
    }
}

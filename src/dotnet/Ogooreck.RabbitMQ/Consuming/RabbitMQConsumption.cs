using Ogooreck.API;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Ogooreck.RabbitMQ;

internal sealed class RabbitMQConsumption(Func<Task<string>> connectionString, string[] exchanges): IAsyncDisposable
{
    private readonly CancellationTokenSource stopping = new();
    private readonly Lock gate = new();
    private Task? started;
    private StartedConsumer? active;

    public Recorded<RabbitMQMessage> Published { get; } = new();

    public Task Start(CatchUpContext context)
    {
        Task starting;
        lock (gate)
            starting = started ??= StartConsumer();
        return starting.WaitAsync(context.Token);
    }

    public async Task<bool> IsQuiet(string[] queues, CatchUpContext context)
    {
        await using var checking = await active!.Connection.CreateChannelAsync(cancellationToken: context.Token);
        var quiet = true;
        foreach (var queue in queues)
        {
            var declared = await checking.QueueDeclarePassiveAsync(queue, context.Token);
            if (declared.MessageCount == 0)
                context.CaughtUp(RabbitMQCatchUp.ConsumerOf(queue));
            else
            {
                quiet = false;
                context.NotCaughtUp(RabbitMQCatchUp.ConsumerOf(queue), $"{declared.MessageCount} ready messages");
            }
        }

        return quiet;
    }

    public async ValueTask DisposeAsync()
    {
        await stopping.CancelAsync();
        if (active is not { } running)
            return;
        foreach (var exchange in exchanges)
            await running.Channel.QueueUnbindAsync(running.Queue, exchange, "#");
        await running.Channel.DisposeAsync();
        await running.Connection.DisposeAsync();
    }

    private async Task StartConsumer()
    {
        var uri = await connectionString();
        var connection = await new ConnectionFactory { Uri = new Uri(uri) }.CreateConnectionAsync(stopping.Token);
        var channel = await connection.CreateChannelAsync(cancellationToken: stopping.Token);
        var queue = await channel.QueueDeclareAsync("", durable: false, exclusive: true, autoDelete: true,
            cancellationToken: stopping.Token);
        foreach (var exchange in exchanges)
            await channel.QueueBindAsync(queue.QueueName, exchange, "#", cancellationToken: stopping.Token);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += (_, delivered) =>
        {
            Published.Add(new RabbitMQMessage(delivered.Exchange, delivered.RoutingKey, delivered.BasicProperties,
                delivered.Body.ToArray()));
            return Task.CompletedTask;
        };
        await channel.BasicConsumeAsync(queue.QueueName, autoAck: true, consumer: consumer, cancellationToken: stopping.Token);
        active = new StartedConsumer(connection, channel, queue.QueueName);
    }

    private sealed record StartedConsumer(IConnection Connection, IChannel Channel, string Queue);
}

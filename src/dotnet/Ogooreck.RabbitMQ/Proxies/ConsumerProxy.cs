using System.Reflection;
using RabbitMQ.Client;

namespace Ogooreck.RabbitMQ;

internal class ConsumerProxy: DispatchProxy
{
    public const string ProbeHeader = "catchUpProbe";

    private IAsyncBasicConsumer inner = null!;
    private ChannelState channel = null!;
    private HostState host = null!;
    private bool autoAck;
    private string queue = null!;

    public static IAsyncBasicConsumer Create(IAsyncBasicConsumer inner, ChannelState channel, HostState host,
        string queue, bool autoAck)
    {
        var proxy = Create<IAsyncBasicConsumer, ConsumerProxy>();
        var consumer = (ConsumerProxy)(object)proxy;
        consumer.inner = inner;
        consumer.channel = channel;
        consumer.host = host;
        consumer.autoAck = autoAck;
        consumer.queue = queue;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        var method = targetMethod!;
        return method.Name == nameof(IAsyncBasicConsumer.HandleBasicDeliverAsync)
            ? Delivered(method, args!)
            : Forwarding.Call(inner, method, args);
    }

    private async Task Delivered(MethodInfo method, object?[] arguments)
    {
        var deliveryTag = (ulong)arguments[1]!;
        var redelivered = (bool)arguments[2]!;
        var routingKey = (string)arguments[4]!;
        var properties = (IReadOnlyBasicProperties)arguments[5]!;
        var body = (ReadOnlyMemory<byte>)arguments[6]!;

        if (HostState.HeaderOf(properties, ProbeHeader) is { } probe)
        {
            host.ProbeArrived(probe, new ProbeArrival(channel, deliveryTag));
            channel.Done(deliveryTag);
            if (!autoAck)
                await channel.Inner.BasicAckAsync(deliveryTag, false);
            return;
        }

        var delivery = new Delivery(queue, MessageKey.Of(routingKey, body),
            new RabbitMQMessage((string)arguments[3]!, routingKey, properties, body.ToArray()));
        if (!autoAck)
            channel.Unsettled(deliveryTag, delivery);
        var counted = host.HandlerStarted(delivery, redelivered);
        try
        {
            await (Task)Forwarding.Call(inner, method, arguments)!;
        }
        catch (Exception error)
        {
            host.HandlerFailed(delivery, error);
            throw;
        }
        finally
        {
            channel.Done(deliveryTag);
            host.HandlerDone(delivery, counted);
        }
    }
}

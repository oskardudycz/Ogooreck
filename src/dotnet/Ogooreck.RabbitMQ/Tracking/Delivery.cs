namespace Ogooreck.RabbitMQ;

internal sealed record Delivery(string Queue, MessageKey Key, RabbitMQMessage Message);

internal sealed record DeliveryReport(Delivery Delivery, bool Failed, Exception? Error);

namespace Ogooreck.RabbitMQ;

internal sealed record RabbitMQPublishing(string Exchange, Func<object, string> RoutingKey);

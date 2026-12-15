using System.Text;
using System.Text.Json;
using Lab.Data.Models;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

namespace Lab.Worker;

public class OutboxPublisher
{
    private readonly IConnection _connection;
    private readonly ILogger<OutboxPublisher> _logger;

    public OutboxPublisher(IConnection connection, ILogger<OutboxPublisher> logger)
    {
        _connection = connection;
        _logger = logger;
    }

    public async Task PublishAsync(OutboxMessage msg, CancellationToken ct)
    {
        await using var channel = await _connection.CreateChannelAsync(cancellationToken: ct);

        var body = Encoding.UTF8.GetBytes(msg.Payload);

        var props = new BasicProperties
        {
            ContentType = "application/json",
            DeliveryMode = DeliveryModes.Persistent,
            MessageId = msg.Id.ToString(),
            Type = msg.Tipo
        };

        await channel.BasicPublishAsync(
            exchange: "",
            routingKey: "lab.pedidos.criado",
            mandatory: false,
            basicProperties: props,
            body: body,
            cancellationToken: ct);

        _logger.LogInformation("Publicado outbox {Id} tipo {Tipo}", msg.Id, msg.Tipo);
    }
}
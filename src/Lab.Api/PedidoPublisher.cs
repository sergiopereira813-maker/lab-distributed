using System.Text;
using System.Text.Json;
using Lab.Contracts;
using RabbitMQ.Client;

namespace Lab.Api;

public class PedidoPublisher
{
    private readonly IConnection _connection;
    private const string QueueName = "lab.pedidos.criado";

    public PedidoPublisher(IConnection connection)
    {
        _connection = connection;
    }

    public async Task PublicarAsync(PedidoCriado pedido)
    {
        await using var channel = await _connection.CreateChannelAsync();

        await channel.QueueDeclareAsync(
            queue: QueueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: new Dictionary<string, object?>
            {
                ["x-dead-letter-exchange"] = "lab.pedidos.dlx"
            });

        var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(pedido));

        await channel.BasicPublishAsync(
            exchange: string.Empty,
            routingKey: QueueName,
            body: body);
    }
}

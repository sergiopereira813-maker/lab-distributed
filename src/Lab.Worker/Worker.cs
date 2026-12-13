using System.Text;
using System.Text.Json;
using Lab.Contracts;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Lab.Worker;

public class Worker : BackgroundService
{
    private readonly ILogger<Worker> _logger;
    private readonly IConnection _connection;
    private const string QueueName = "lab.pedidos.criado";

    public Worker(ILogger<Worker> logger, IConnection connection)
    {
        _logger = logger;
        _connection = connection;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var channel = await _connection.CreateChannelAsync(cancellationToken: stoppingToken);

        await channel.QueueDeclareAsync(
            queue: QueueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            cancellationToken: stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(channel);

        consumer.ReceivedAsync += async (_, ea) =>
        {
            var body = ea.Body.ToArray();
            var json = Encoding.UTF8.GetString(body);
            var pedido = JsonSerializer.Deserialize<PedidoCriado>(json);

            _logger.LogInformation(
                "Pedido recebido: {PedidoId} | Cliente: {Cliente} | Valor: {Valor}",
                pedido?.PedidoId, pedido?.Cliente, pedido?.Valor);

            await channel.BasicAckAsync(ea.DeliveryTag, multiple: false);
        };

        await channel.BasicConsumeAsync(
            queue: QueueName,
            autoAck: false,
            consumer: consumer,
            cancellationToken: stoppingToken);

        _logger.LogInformation("Worker aguardando mensagens em {Queue}", QueueName);

        await Task.Delay(Timeout.Infinite, stoppingToken);
    }
}

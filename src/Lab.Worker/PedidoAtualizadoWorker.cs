using System.Text;
using System.Text.Json;
using Lab.Contracts;
using Lab.Data.Models;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Lab.Worker;

public class PedidoAtualizadoWorker : BackgroundService
{
    private readonly IConnection _connection;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<PedidoAtualizadoWorker> _logger;
    private const string QueueName = "lab.pedidos.atualizado";
    private const string DlxName = "lab.pedidos.dlx";

    public PedidoAtualizadoWorker(
        IConnection connection,
        IServiceScopeFactory scopeFactory,
        ILogger<PedidoAtualizadoWorker> logger)
    {
        _connection = connection;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var channel = await _connection.CreateChannelAsync(cancellationToken: ct);


        await channel.ExchangeDeclareAsync("lab.pedidos.dlx", ExchangeType.Fanout,
            durable: true, autoDelete: false, cancellationToken: ct);

        await channel.QueueDeclareAsync("lab.pedidos.dlq", durable: true,
            exclusive: false, autoDelete: false, cancellationToken: ct,
            arguments: new Dictionary<string, object?> { ["x-queue-type"] = "quorum" });

        await channel.QueueBindAsync("lab.pedidos.dlq", "lab.pedidos.dlx", routingKey: "", cancellationToken: ct);
        
        // Garante a fila antes de consumir (idempotente)
        await channel.QueueDeclareAsync(
            queue: QueueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            cancellationToken: ct,
            arguments: new Dictionary<string, object?>
            {
                 ["x-queue-type"] = "quorum",
                ["x-dead-letter-exchange"] = DlxName
            });

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, ea) =>
        {
            try
            {
                var json = Encoding.UTF8.GetString(ea.Body.ToArray());
                var pedido = JsonSerializer.Deserialize<PedidoAtualizado>(json)
                             ?? throw new InvalidOperationException("Payload nulo");

                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<LabDbContext>();

                var existente = await db.Pedidos
                    .FirstOrDefaultAsync(p => p.PedidoId == pedido.PedidoId, ct);

                if (existente is null)
                {
                    _logger.LogWarning("Pedido {PedidoId} não encontrado; ignorando atualização", pedido.PedidoId);
                }
                else
                {
                    existente.Status = "Atualizado";
                    await db.SaveChangesAsync(ct);
                    _logger.LogInformation("Pedido {PedidoId} marcado como Atualizado", pedido.PedidoId);
                }

                await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, cancellationToken: ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Falha ao processar atualização; NACK -> DLQ");
                await channel.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: false, cancellationToken: ct);
            }
        };

        await channel.BasicConsumeAsync(
            queue: QueueName,
            autoAck: false,
            consumer: consumer,
            cancellationToken: ct);

        _logger.LogInformation("PedidoAtualizadoWorker consumindo {Queue}", QueueName);
        await Task.Delay(Timeout.Infinite, ct);
    }
}
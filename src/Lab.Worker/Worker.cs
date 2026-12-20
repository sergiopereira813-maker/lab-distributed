using System.Text;
using System.Text.Json;
using Lab.Contracts;
using Lab.Data.Models;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Lab.Worker;

public class Worker : BackgroundService
{
    private readonly ILogger<Worker> _logger;
    private readonly IConnection _connection;
    private readonly IServiceScopeFactory _scopeFactory;

    private const string QueueName = "lab.pedidos.criado";
    private const string DlqName = "lab.pedidos.dlq";
    private const string DlxName = "lab.pedidos.dlx";

    public Worker(ILogger<Worker> logger, IConnection connection, IServiceScopeFactory scopeFactory)
    {
        _logger = logger;
        _connection = connection;
        _scopeFactory = scopeFactory;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await ConnectWithRetryAsync(stoppingToken);
        await DeclareTopologyAsync(stoppingToken);
        await ConsumeAsync(stoppingToken);
    }

    private async Task ConnectWithRetryAsync(CancellationToken ct)
    {
        var delay = TimeSpan.FromSeconds(1);
        var maxDelay = TimeSpan.FromSeconds(30);
        var attempts = 0;
        const int maxAttempts = 10;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<LabDbContext>();
                await db.Database.EnsureCreatedAsync(ct);
                _logger.LogInformation("Banco pronto.");
                return;
            }
            catch (Exception ex)
            {
                attempts++;
                _logger.LogWarning(ex,
                    "Falha ao conectar no banco (tentativa {Attempt}/{Max}). Próxima em {Delay}s",
                    attempts, maxAttempts, delay.TotalSeconds);

                if (attempts >= maxAttempts)
                {
                    _logger.LogCritical("Desistindo após {Attempts} tentativas. Host vai parar.", attempts);
                    throw;
                }

                await Task.Delay(delay, ct);
                delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, maxDelay.TotalSeconds));
            }
        }
    }

    private async Task DeclareTopologyAsync(CancellationToken ct)
    {
        var channel = await _connection.CreateChannelAsync(cancellationToken: ct);

        // DLX (fanout) + DLQ (quorum)
        await channel.ExchangeDeclareAsync(DlxName, ExchangeType.Fanout,
            durable: true, autoDelete: false, cancellationToken: ct);

        await channel.QueueDeclareAsync(DlqName, durable: true,
            exclusive: false, autoDelete: false, cancellationToken: ct,
            arguments: new Dictionary<string, object?>
            {
                ["x-queue-type"] = "quorum"
            });

        await channel.QueueBindAsync(DlqName, DlxName, routingKey: "", cancellationToken: ct);

        // Fila principal deste Worker (quorum + DLX)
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

        await channel.CloseAsync(ct);
    }

    private async Task ConsumeAsync(CancellationToken ct)
    {
        var channel = await _connection.CreateChannelAsync(cancellationToken: ct);

        var consumer = new AsyncEventingBasicConsumer(channel);

        consumer.ReceivedAsync += async (_, ea) =>
        {
            try
            {
                var json = Encoding.UTF8.GetString(ea.Body.ToArray());
                var pedido = JsonSerializer.Deserialize<PedidoCriado>(json)
                             ?? throw new InvalidOperationException("Payload nulo");

                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<LabDbContext>();

                var existente = await db.Pedidos
                    .FirstOrDefaultAsync(p => p.PedidoId == pedido.PedidoId, ct);

                if (existente is not null && existente.Status == "Processado")
                {
                    _logger.LogInformation("Pedido {PedidoId} já processado; ACK sem reprocessar", pedido.PedidoId);
                    await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, cancellationToken: ct);
                    return;
                }

                if (existente is not null)
                {
                    existente.Status = "Processado";
                    await db.SaveChangesAsync(ct);
                }
                else
                {
                    _logger.LogWarning("Pedido {PedidoId} não encontrado no banco; gravando", pedido.PedidoId);
                    db.Pedidos.Add(new Pedido
                    {
                        PedidoId = pedido.PedidoId,
                        Cliente = pedido.Cliente,
                        Valor = pedido.Valor,
                        CriadoEm = pedido.CriadoEm,
                        Status = "Processado"
                    });
                    await db.SaveChangesAsync(ct);
                }

                await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, cancellationToken: ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Falha ao processar mensagem; NACK(requeue:false) -> DLQ");
                await channel.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: false, cancellationToken: ct);
            }
        };

        await channel.BasicConsumeAsync(
            queue: QueueName,
            autoAck: false,
            consumer: consumer,
            cancellationToken: ct);

        _logger.LogInformation("Worker consumindo {Queue}", QueueName);

        await Task.Delay(Timeout.Infinite, ct);
    }
}
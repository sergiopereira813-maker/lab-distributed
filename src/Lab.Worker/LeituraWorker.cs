using System.Text;
using System.Text.Json;
using Lab.Contracts;
using Lab.Data.Models;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Lab.Worker;

public class LeituraWorker : BackgroundService
{
    private readonly IConnection _connection;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<LeituraWorker> _logger;

    private const string QueueName = "lab.pedidos.consulta";
    private const string DlqName = "lab.pedidos.dlq";
    private const string DlxName = "lab.pedidos.dlx";

    public LeituraWorker(IConnection connection, IServiceScopeFactory scopeFactory, ILogger<LeituraWorker> logger)
    {
        _connection = connection;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await DeclareTopologyAsync(ct);
        await ConsumeAsync(ct);
    }

    private async Task DeclareTopologyAsync(CancellationToken ct)
    {
        var channel = await _connection.CreateChannelAsync(cancellationToken: ct);

        await channel.ExchangeDeclareAsync(DlxName, ExchangeType.Fanout,
            durable: true, autoDelete: false, cancellationToken: ct);

        await channel.QueueDeclareAsync(DlqName, durable: true,
            exclusive: false, autoDelete: false, cancellationToken: ct,
            arguments: new Dictionary<string, object?> { ["x-queue-type"] = "quorum" });

        await channel.QueueBindAsync(DlqName, DlxName, routingKey: "", cancellationToken: ct);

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
                var consulta = JsonSerializer.Deserialize<PedidoConsulta>(
                    Encoding.UTF8.GetString(ea.Body.ToArray()))
                    ?? throw new InvalidOperationException("Payload nulo");

                _logger.LogInformation("Consulta recebida: CorrelationId={CorrelationId} PedidoId={PedidoId} ReplyTo={ReplyTo}",
                consulta.CorrelationId, consulta.PedidoId, ea.BasicProperties.ReplyTo);

                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<LabDbContext>();

                PedidoConsultaResposta resp;

                if (consulta.PedidoId is Guid id)
                {
                    var p = await db.Pedidos.AsNoTracking()
                        .FirstOrDefaultAsync(x => x.PedidoId == id, ct);
                    resp = p is null
                        ? new PedidoConsultaResposta(consulta.CorrelationId, null, null, "Não encontrado")
                        : new PedidoConsultaResposta(consulta.CorrelationId,
                            new PedidoCriado(p.PedidoId, p.Cliente, p.Valor, p.CriadoEm), null, null);
                }
                else
                {
                    var lista = await db.Pedidos.AsNoTracking()
                        .OrderBy(x => x.CriadoEm)
                        .Skip(consulta.Skip ?? 0)
                        .Take(consulta.Take ?? 20)
                        .Select(x => new PedidoCriado(x.PedidoId, x.Cliente, x.Valor, x.CriadoEm))
                        .ToListAsync(ct);
                    resp = new PedidoConsultaResposta(consulta.CorrelationId, null, lista, null);
                }

                var props = new BasicProperties
                {
                    CorrelationId = ea.BasicProperties.CorrelationId,
                    ContentType = "application/json"
                };
                var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(resp));

                await channel.BasicPublishAsync(
                    exchange: "",
                    routingKey: ea.BasicProperties.ReplyTo ?? "amq.rabbitmq.reply-to",
                    mandatory: false,
                    basicProperties: props,
                    body: body,
                    cancellationToken: ct);

                await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, cancellationToken: ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Falha ao processar consulta; NACK(requeue:false) -> DLQ");
                await channel.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: false, cancellationToken: ct);
            }
        };

        await channel.BasicConsumeAsync(
            queue: QueueName,
            autoAck: false,
            consumer: consumer,
            cancellationToken: ct);

        _logger.LogInformation("LeituraWorker consumindo {Queue}", QueueName);
        await Task.Delay(Timeout.Infinite, ct);
    }
}
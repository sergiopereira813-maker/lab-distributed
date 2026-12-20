using System.Text;
using System.Text.Json;
using Lab.Contracts;
using Lab.Data.Models;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Lab.Worker;

public class TarefaWorker : BackgroundService
{
    private readonly ILogger<TarefaWorker> _logger;
    private readonly IConnection _connection;
    private readonly IServiceScopeFactory _scopeFactory;

    private const string QueueName = "lab.agente.tarefa";
    private const string DlqName = "lab.agente.dlq";
    private const string DlxName = "lab.agente.dlx";

    public TarefaWorker(ILogger<TarefaWorker> logger, IConnection connection, IServiceScopeFactory scopeFactory)
    {
        _logger = logger;
        _connection = connection;
        _scopeFactory = scopeFactory;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await DeclareTopologyAsync(stoppingToken);
        await ConsumeAsync(stoppingToken);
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
                var json = Encoding.UTF8.GetString(ea.Body.ToArray());
                var tarefa = JsonSerializer.Deserialize<TarefaCriada>(json)
                             ?? throw new InvalidOperationException("Payload nulo");

                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<LabDbContext>();

                var existente = await db.Tarefas
                    .FirstOrDefaultAsync(t => t.TarefaId == tarefa.TarefaId, ct);

                if (existente is null)
                {
                    db.Tarefas.Add(new Tarefa
                    {
                        TarefaId = tarefa.TarefaId,
                        ClienteId = tarefa.ClienteId,
                        Tipo = tarefa.Tipo,
                        Status = "pendente",
                        CriadoEm = tarefa.CriadoEm
                    });

                    if (tarefa.PerguntaId is Guid pid && tarefa.PerguntaTexto is not null)
                    {
                        db.Perguntas.Add(new Pergunta
                        {
                            PerguntaId = pid,
                            TarefaId = tarefa.TarefaId,
                            Texto = tarefa.PerguntaTexto,
                            CriadoEm = tarefa.CriadoEm
                        });
                    }

                    await db.SaveChangesAsync(ct);
                }

                await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, cancellationToken: ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Falha ao processar TarefaCriada; NACK(requeue:false) -> DLQ");
                await channel.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: false, cancellationToken: ct);
            }
        };

        await channel.BasicConsumeAsync(
            queue: QueueName,
            autoAck: false,
            consumer: consumer,
            cancellationToken: ct);

        _logger.LogInformation("TarefaWorker consumindo {Queue}", QueueName);
        await Task.Delay(Timeout.Infinite, ct);
    }
}
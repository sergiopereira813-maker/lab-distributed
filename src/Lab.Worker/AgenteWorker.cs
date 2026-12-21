using System.Text;
using System.Text.Json;
using Lab.Contracts;
using Lab.Data.Models;
using Lab.Worker.Llama;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Lab.Worker;

public class AgenteWorker : BackgroundService
{
    private readonly ILogger<AgenteWorker> _logger;
    private readonly IConnection _connection;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILlamaClient _llama;

    private const string QueueName = "lab.agente.execucao";
    private const string DlqName = "lab.agente.dlq";
    private const string DlxName = "lab.agente.dlx";

    public AgenteWorker(
        ILogger<AgenteWorker> logger,
        IConnection connection,
        IServiceScopeFactory scopeFactory,
        ILlamaClient llama)
    {
        _logger = logger;
        _connection = connection;
        _scopeFactory = scopeFactory;
        _llama = llama;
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

    internal async Task ProcessarAsync(TarefaParaExecucao msg, CancellationToken ct)
{
    using var scope = _scopeFactory.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<LabDbContext>();

    var tarefa = await db.Tarefas
        .FirstOrDefaultAsync(t => t.TarefaId == msg.TarefaId, ct)
        ?? throw new InvalidOperationException($"Tarefa {msg.TarefaId} não encontrada");

    var pergunta = await db.Perguntas
        .FirstOrDefaultAsync(p => p.TarefaId == msg.TarefaId, ct)
        ?? throw new InvalidOperationException($"Pergunta da tarefa {msg.TarefaId} não encontrada");

    var resultado = await _llama.ExecutarAsync(tarefa.TarefaId, pergunta.Texto, ct);

    db.ExecucoesIA.Add(new ExecucaoIA
    {
        ExecucaoIAId = Guid.NewGuid(),
        TarefaId = tarefa.TarefaId,
        Modelo = resultado.Modelo,
        Prompt = resultado.Prompt,
        TokensEntrada = resultado.TokensEntrada,
        TokensSaida = resultado.TokensSaida,
        LatenciaMs = (int)resultado.LatenciaMs,
        Confianca = (decimal)resultado.Confianca,
        CriadoEm = DateTimeOffset.UtcNow
    });

    db.Respostas.Add(new Resposta
    {
        RespostaId = Guid.NewGuid(),
        PerguntaId = pergunta.PerguntaId,
        Texto = resultado.RespostaTexto,
        CriadoEm = DateTimeOffset.UtcNow
    });

    tarefa.Status = "ok";
    await db.SaveChangesAsync(ct);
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
                var msg = JsonSerializer.Deserialize<TarefaParaExecucao>(json)
                        ?? throw new InvalidOperationException("Payload nulo");

                await ProcessarAsync(msg, ct);

        await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, cancellationToken: ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Falha ao processar TarefaParaExecucao; NACK(requeue:false) -> DLQ");
                await channel.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: false, cancellationToken: ct);
            }
        };

        await channel.BasicConsumeAsync(
            queue: QueueName,
            autoAck: false,
            consumer: consumer,
            cancellationToken: ct);

        _logger.LogInformation("AgenteWorker consumindo {Queue}", QueueName);
        await Task.Delay(Timeout.Infinite, ct);
    }
}
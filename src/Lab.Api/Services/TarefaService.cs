using System.Text;
using System.Text.Json;
using Lab.Contracts;
using RabbitMQ.Client;

namespace Lab.Api.Services;

public class TarefaService
{
    private readonly IConnection _connection;
    private readonly ILogger<TarefaService> _logger;

    public TarefaService(IConnection connection, ILogger<TarefaService> logger)
    {
        _connection = connection;
        _logger = logger;
    }

    public async Task CriarTarefaAsync(TarefaCriada tarefa, CancellationToken ct = default)
    {
        var options = new CreateChannelOptions(
            publisherConfirmationsEnabled: true,
            publisherConfirmationTrackingEnabled: true);

        await using var channel = await _connection.CreateChannelAsync(options, ct);

        var props = new BasicProperties
        {
            ContentType = "application/json",
            DeliveryMode = DeliveryModes.Persistent,
            MessageId = Guid.NewGuid().ToString(),
            Type = nameof(TarefaCriada)
        };

        var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(tarefa));

        try
        {
            await channel.BasicPublishAsync(
                exchange: "",
                routingKey: "lab.agente.tarefa",
                mandatory: false,
                basicProperties: props,
                body: body,
                cancellationToken: ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Broker não confirmou a publicação TarefaCriada {MessageId}", props.MessageId);
            throw new InvalidOperationException("Broker indisponível, tente novamente em alguns segundos.", ex);
        }
    }
}
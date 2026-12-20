using System.Text;
using System.Text.Json;
using Lab.Contracts;
using RabbitMQ.Client;

namespace Lab.Api.Services;

public class PedidoService
{
    private readonly IConnection _connection;
    private readonly ILogger<PedidoService> _logger;

    public PedidoService(IConnection connection, ILogger<PedidoService> logger)
    {
        _connection = connection;
        _logger = logger;
    }

    public async Task CriarPedidoAsync(PedidoCriado pedido, CancellationToken ct = default)
    {
        await PublicarAsync(
            routingKey: "lab.pedidos.criado",
            tipo: nameof(PedidoCriado),
            payload: JsonSerializer.Serialize(pedido),
            ct);
    }

    public async Task AtualizarPedidoAsync(PedidoAtualizado pedido, CancellationToken ct = default)
    {
        await PublicarAsync(
            routingKey: "lab.pedidos.atualizado",
            tipo: nameof(PedidoAtualizado),
            payload: JsonSerializer.Serialize(pedido),
            ct);
    }

    public async Task RemoverPedidoAsync(PedidoRemovido pedido, CancellationToken ct = default)
    {
        await PublicarAsync(
            routingKey: "lab.pedidos.removido",
            tipo: nameof(PedidoRemovido),
            payload: JsonSerializer.Serialize(pedido),
            ct);
    }

    private async Task PublicarAsync(
        string routingKey, string tipo, string payload, CancellationToken ct)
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
            Type = tipo
        };

        var body = Encoding.UTF8.GetBytes(payload);

        try
        {
            await channel.BasicPublishAsync(
                exchange: "",
                routingKey: routingKey,
                mandatory: false,
                basicProperties: props,
                body: body,
                cancellationToken: ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Broker não confirmou a publicação {Tipo} {MessageId}", tipo, props.MessageId);
            throw new InvalidOperationException("Broker indisponível, tente novamente em alguns segundos.", ex);
        }
    }
}
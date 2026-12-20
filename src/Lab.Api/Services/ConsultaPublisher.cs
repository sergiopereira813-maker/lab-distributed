using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Lab.Contracts;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Lab.Api.Services;

public class ConsultaPublisher : IAsyncDisposable
{
    private readonly IConnection _connection;
    private readonly ILogger<ConsultaPublisher> _logger;
    private readonly ConcurrentDictionary<Guid, TaskCompletionSource<PedidoConsultaResposta>> _pendentes = new();
    private IChannel? _channel;

    public ConsultaPublisher(IConnection connection, ILogger<ConsultaPublisher> logger)
    {
        _connection = connection;
        _logger = logger;
    }

    /// <summary>
    /// Canal único para publish + consume de amq.rabbitmq.reply-to.
    /// O direct reply-to do RabbitMQ exige que o consumo e a publicação
    /// ocorram no MESMO canal.
    /// </summary>
    private async Task<IChannel> GetChannelAsync(CancellationToken ct)
    {
        if (_channel is not null) return _channel;

        var options = new CreateChannelOptions(
            publisherConfirmationsEnabled: true,
            publisherConfirmationTrackingEnabled: true);

        _channel = await _connection.CreateChannelAsync(options, ct);

        var consumer = new AsyncEventingBasicConsumer(_channel);
        consumer.ReceivedAsync += (_, ea) =>
        {
            var json = Encoding.UTF8.GetString(ea.Body.ToArray());
            var resp = JsonSerializer.Deserialize<PedidoConsultaResposta>(json);

            if (resp is not null && _pendentes.TryRemove(resp.CorrelationId, out var tcs))
                tcs.TrySetResult(resp);
            else
                _logger.LogWarning("Resposta sem pendência para CorrelationId {Id}", resp?.CorrelationId);

            return Task.CompletedTask;
        };

        // Consumo de reply-to ANTES de qualquer publish neste canal
        await _channel.BasicConsumeAsync(
            queue: "amq.rabbitmq.reply-to",
            autoAck: true,
            consumer: consumer,
            cancellationToken: ct);

        return _channel;
    }

    public async Task<PedidoConsultaResposta> ConsultarAsync(
        PedidoConsulta consulta, TimeSpan timeout, CancellationToken ct = default)
    {
        var channel = await GetChannelAsync(ct);

        var tcs = new TaskCompletionSource<PedidoConsultaResposta>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        _pendentes[consulta.CorrelationId] = tcs;

        var props = new BasicProperties
        {
            CorrelationId = consulta.CorrelationId.ToString(),
            ReplyTo = "amq.rabbitmq.reply-to",
            ContentType = "application/json",
            DeliveryMode = DeliveryModes.Persistent
        };

        var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(consulta));

        try
        {
            // Na versão 7.x, com tracking habilitado, BasicPublishAsync aguarda a confirmação do broker
            await channel.BasicPublishAsync(
                exchange: "",
                routingKey: "lab.pedidos.consulta",
                mandatory: false,
                basicProperties: props,
                body: body,
                cancellationToken: ct);
        }
        catch (Exception ex)
        {
            _pendentes.TryRemove(consulta.CorrelationId, out _);
            _logger.LogError(ex, "Broker não confirmou a publicação da consulta {CorrelationId}", consulta.CorrelationId);
            throw new InvalidOperationException("Broker indisponível, tente novamente em alguns segundos.", ex);
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);

        using var reg = cts.Token.Register(() =>
        {
            if (_pendentes.TryRemove(consulta.CorrelationId, out _))
                tcs.TrySetCanceled();
        });

        return await tcs.Task;
    }

    public async ValueTask DisposeAsync()
    {
        if (_channel is not null) await _channel.DisposeAsync();
    }
}
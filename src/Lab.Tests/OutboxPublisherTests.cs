using System.Text;
using System.Text.Json;
using Lab.Contracts;
using Lab.Data.Models;
using Lab.Worker;
using Microsoft.Extensions.Logging;
using NSubstitute;
using RabbitMQ.Client;
using Xunit;

namespace Lab.Tests;

public class OutboxPublisherTests
{
    private static OutboxMessage NovaMensagem(PedidoCriado pedido) => new()
    {
        Id = Guid.NewGuid(),
        Tipo = nameof(PedidoCriado),
        Payload = JsonSerializer.Serialize(pedido),
        CriadoEm = DateTimeOffset.UtcNow,
        ProcessadoEm = null
    };

    private static PedidoCriado NovoPedido() => new(
        PedidoId: Guid.NewGuid(),
        Cliente: "Cliente Teste",
        Valor: 123.45m,
        CriadoEm: DateTimeOffset.UtcNow);

    [Fact]
    public async Task PublishAsync_PublicaNaFilaCorretaComPropertiesPersistentes()
    {
        // Arrange
        var channel = Substitute.For<IChannel>();
        var connection = Substitute.For<IConnection>();
        connection.CreateChannelAsync(
                                        Arg.Any<CreateChannelOptions?>(),
                                        Arg.Any<CancellationToken>())
                  .Returns(channel);
        var logger = Substitute.For<ILogger<OutboxPublisher>>();
        var publisher = new OutboxPublisher(connection, logger);
        var pedido = NovoPedido();
        var msg = NovaMensagem(pedido);

        BasicProperties? propsCapturadas = null;
        ReadOnlyMemory<byte> bodyCapturado = default;

        channel.BasicPublishAsync(
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<bool>(),
                Arg.Do<BasicProperties>(p => propsCapturadas = p),
                Arg.Do<ReadOnlyMemory<byte>>(b => bodyCapturado = b),
                Arg.Any<CancellationToken>())
            .Returns(ValueTask.CompletedTask);

        // Act
        await publisher.PublishAsync(msg, CancellationToken.None);

        // Assert
        await channel.Received(1).BasicPublishAsync(
            exchange: "",
            routingKey: "lab.pedidos.criado",
            mandatory: false,
            basicProperties: Arg.Any<BasicProperties>(),
            body: Arg.Any<ReadOnlyMemory<byte>>(),
            cancellationToken: Arg.Any<CancellationToken>());

        Assert.NotNull(propsCapturadas);
        Assert.Equal("application/json", propsCapturadas!.ContentType);
        Assert.Equal(DeliveryModes.Persistent, propsCapturadas.DeliveryMode);
        Assert.Equal(msg.Id.ToString(), propsCapturadas.MessageId);
        Assert.Equal(msg.Tipo, propsCapturadas.Type);

        var json = Encoding.UTF8.GetString(bodyCapturado.Span);
        Assert.Equal(msg.Payload, json);
    }

    [Fact]
    public async Task PublishAsync_PropagaExcecaoQuandoCanalFalha()
    {
        // Arrange
        var channel = Substitute.For<IChannel>();
        var connection = Substitute.For<IConnection>();
        connection.CreateChannelAsync(Arg.Any<CreateChannelOptions?>(),Arg.Any<CancellationToken>())
                  .Returns(channel);
        var logger = Substitute.For<ILogger<OutboxPublisher>>();
        var publisher = new OutboxPublisher(connection, logger);
        var msg = NovaMensagem(NovoPedido());

        channel.BasicPublishAsync(
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<bool>(),
                Arg.Any<BasicProperties>(),
                Arg.Any<ReadOnlyMemory<byte>>(),
                Arg.Any<CancellationToken>())
            .Returns<ValueTask>(_ => throw new InvalidOperationException("broker fora"));

        // Act + Assert
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => publisher.PublishAsync(msg, CancellationToken.None));
    }
}
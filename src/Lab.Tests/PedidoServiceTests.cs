using System.Text;
using System.Text.Json;
using Lab.Api.Services;
using Lab.Contracts;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using RabbitMQ.Client;
using Xunit;

namespace Lab.Tests;

public class PedidoServiceTests
{
    private readonly IConnection _connection = Substitute.For<IConnection>();
    private readonly IChannel _channel = Substitute.For<IChannel>();
    private readonly ILogger<PedidoService> _logger = Substitute.For<ILogger<PedidoService>>();
    private readonly PedidoService _sut;

    // Captura os argumentos da última chamada a BasicPublishAsync
    private string? _capturedRoutingKey;
    private BasicProperties? _capturedProps;
    private byte[]? _capturedBody;

    public PedidoServiceTests()
    {
        _connection
            .CreateChannelAsync(Arg.Any<CreateChannelOptions>(), Arg.Any<CancellationToken>())
            .Returns(_channel);

        _channel
            .BasicPublishAsync(
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<bool>(),
                Arg.Any<BasicProperties>(),
                Arg.Any<ReadOnlyMemory<byte>>(),
                Arg.Any<CancellationToken>())
            .Returns(ValueTask.CompletedTask);

        // Captura os argumentos passados ao BasicPublishAsync
        _channel
            .When(c => c.BasicPublishAsync(
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<bool>(),
                Arg.Any<BasicProperties>(),
                Arg.Any<ReadOnlyMemory<byte>>(),
                Arg.Any<CancellationToken>()))
            .Do(ci =>
            {
                _capturedRoutingKey = ci.ArgAt<string>(1);
                _capturedProps = ci.ArgAt<BasicProperties>(3);
                _capturedBody = ci.ArgAt<ReadOnlyMemory<byte>>(4).ToArray();
            });

        _sut = new PedidoService(_connection, _logger);
    }

    [Fact]
    public async Task CriarPedidoAsync_PublicaNaRoutingKeyCorreta_ComTipoEMessageId()
    {
        var pedido = new PedidoCriado(Guid.NewGuid(), "cliente", 10.5m, DateTimeOffset.UtcNow);

        await _sut.CriarPedidoAsync(pedido);

        Assert.Equal("lab.pedidos.criado", _capturedRoutingKey);
        Assert.Equal(nameof(PedidoCriado), _capturedProps!.Type);
        Assert.False(string.IsNullOrEmpty(_capturedProps.MessageId));
        Assert.Equal(DeliveryModes.Persistent, _capturedProps.DeliveryMode);
        Assert.Equal("application/json", _capturedProps.ContentType);

        var bodyJson = Encoding.UTF8.GetString(_capturedBody!);
        var desserializado = JsonSerializer.Deserialize<PedidoCriado>(bodyJson);
        Assert.Equal(pedido.PedidoId, desserializado!.PedidoId);
        Assert.Equal(pedido.Cliente, desserializado.Cliente);
        Assert.Equal(pedido.Valor, desserializado.Valor);
    }

    [Fact]
    public async Task AtualizarPedidoAsync_PublicaNaRoutingKeyCorreta()
    {
        var pedido = new PedidoAtualizado(Guid.NewGuid(), "cliente", 20m, DateTimeOffset.UtcNow);

        await _sut.AtualizarPedidoAsync(pedido);

        Assert.Equal("lab.pedidos.atualizado", _capturedRoutingKey);
        Assert.Equal(nameof(PedidoAtualizado), _capturedProps!.Type);
        Assert.False(string.IsNullOrEmpty(_capturedProps.MessageId));
    }

    [Fact]
    public async Task RemoverPedidoAsync_PublicaNaRoutingKeyCorreta()
    {
        var pedido = new PedidoRemovido(Guid.NewGuid(), DateTimeOffset.UtcNow);

        await _sut.RemoverPedidoAsync(pedido);

        Assert.Equal("lab.pedidos.removido", _capturedRoutingKey);
        Assert.Equal(nameof(PedidoRemovido), _capturedProps!.Type);
        Assert.False(string.IsNullOrEmpty(_capturedProps.MessageId));
    }

    [Fact]
    public async Task PublicarAsync_UsaPublisherConfirms()
    {
        var pedido = new PedidoCriado(Guid.NewGuid(), "cliente", 10.5m, DateTimeOffset.UtcNow);

        await _sut.CriarPedidoAsync(pedido);

        await _connection.Received(1).CreateChannelAsync(
            Arg.Is<CreateChannelOptions>(o =>
                o.PublisherConfirmationsEnabled &&
                o.PublisherConfirmationTrackingEnabled),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CriarPedidoAsync_QuandoBrokerFalha_LancaInvalidOperationException()
    {
        var pedido = new PedidoCriado(Guid.NewGuid(), "cliente", 10.5m, DateTimeOffset.UtcNow);

        _channel
            .BasicPublishAsync(
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<bool>(),
                Arg.Any<BasicProperties>(),
                Arg.Any<ReadOnlyMemory<byte>>(),
                Arg.Any<CancellationToken>())
            .Returns(_ => ValueTask.FromException(new IOException("broker down")));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _sut.CriarPedidoAsync(pedido));

        Assert.Contains("Broker indisponível", ex.Message);
        Assert.IsType<IOException>(ex.InnerException);
    }
}
using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Lab.Api.Services;
using Lab.Contracts;
using Microsoft.Extensions.Logging;
using NSubstitute;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Xunit;

namespace Lab.Tests;

public class ConsultaPublisherTests
{
    private readonly IConnection _connection = Substitute.For<IConnection>();
    private readonly IChannel _channel = Substitute.For<IChannel>();
    private readonly ILogger<ConsultaPublisher> _logger = Substitute.For<ILogger<ConsultaPublisher>>();
    private readonly ConsultaPublisher _sut;

    // Captura o consumer passado ao BasicConsumeAsync para disparar o evento depois
    private AsyncEventingBasicConsumer? _capturedConsumer;
    private string? _capturedConsumeQueue;
    private bool _capturedAutoAck;

    // Captura os argumentos do BasicPublishAsync
    private string? _capturedRoutingKey;
    private BasicProperties? _capturedProps;

    public ConsultaPublisherTests()
    {
        _connection
            .CreateChannelAsync(Arg.Any<CreateChannelOptions>(), Arg.Any<CancellationToken>())
            .Returns(_channel);

        _channel
            .BasicConsumeAsync(
                Arg.Any<string>(),
                Arg.Any<bool>(),
                Arg.Any<string>(),
                Arg.Any<bool>(),
                Arg.Any<bool>(),
                Arg.Any<IDictionary<string, object?>>(),
                Arg.Any<AsyncEventingBasicConsumer>(),
                Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                _capturedConsumeQueue = ci.ArgAt<string>(0);
                _capturedAutoAck = ci.ArgAt<bool>(1);
                _capturedConsumer = ci.ArgAt<AsyncEventingBasicConsumer>(6);
                return Task.FromResult("consumer-tag");
            });

        _channel
            .BasicPublishAsync(
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<bool>(),
                Arg.Any<BasicProperties>(),
                Arg.Any<ReadOnlyMemory<byte>>(),
                Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                _capturedRoutingKey = ci.ArgAt<string>(1);
                _capturedProps = ci.ArgAt<BasicProperties>(3);
                return ValueTask.CompletedTask;
            });

        _sut = new ConsultaPublisher(_connection, _logger);
    }

    [Fact]
    public async Task ConsultarAsync_ConsomeReplyToAntesDePublicar_NoMesmoCanal()
    {
        var consulta = new PedidoConsulta(Guid.NewGuid(), Guid.NewGuid(), null, null);

        // Publica e, em seguida, simula a resposta chegando pelo consumer
        var task = _sut.ConsultarAsync(consulta, TimeSpan.FromSeconds(5));

        // O BasicConsumeAsync tem que ter sido chamado com amq.rabbitmq.reply-to e autoAck=true
        Assert.Equal("amq.rabbitmq.reply-to", _capturedConsumeQueue);
        Assert.True(_capturedAutoAck);
        Assert.NotNull(_capturedConsumer);

        // A publicação foi feita no mesmo canal (o mock é o mesmo _channel)
        Assert.Equal("lab.pedidos.consulta", _capturedRoutingKey);
        Assert.Equal(consulta.CorrelationId.ToString(), _capturedProps!.CorrelationId);
        Assert.Equal("amq.rabbitmq.reply-to", _capturedProps.ReplyTo);

        // Simula a resposta chegando pelo consumer
        var resposta = new PedidoConsultaResposta(consulta.CorrelationId, null, new List<PedidoCriado>(), null);
        var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(resposta));
        var ea = new BasicDeliverEventArgs(
            consumerTag: "consumer-tag",
            deliveryTag: 1,
            redelivered: false,
            exchange: "",
            routingKey: "amq.rabbitmq.reply-to",
            properties: new BasicProperties(),
            body: body,
            cancellationToken: CancellationToken.None);

        await _capturedConsumer!.HandleBasicDeliverAsync(
            "consumer-tag", 1, false, "", "amq.rabbitmq.reply-to",
            new BasicProperties(), body);

        var result = await task;
        Assert.Equal(consulta.CorrelationId, result.CorrelationId);
    }

    [Fact]
    public async Task ConsultarAsync_QuandoBrokerFalha_LancaInvalidOperationException()
    {
        var consulta = new PedidoConsulta(Guid.NewGuid(), Guid.NewGuid(), null, null);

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
            () => _sut.ConsultarAsync(consulta, TimeSpan.FromSeconds(1)));

        Assert.Contains("Broker indisponível", ex.Message);
        Assert.IsType<IOException>(ex.InnerException);
    }

    [Fact]
    public async Task ConsultarAsync_QuandoTimeout_RetornaCanceled()
    {
        var consulta = new PedidoConsulta(Guid.NewGuid(), Guid.NewGuid(), null, null);

        // Não dispara resposta nenhuma — deve estourar o timeout
        var ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _sut.ConsultarAsync(consulta, TimeSpan.FromMilliseconds(50)));

        Assert.NotNull(ex);
    }
}
using System.Text;
using System.Text.Json;
using Lab.Contracts;
using Lab.Data;
using Lab.Data.Models;
using Lab.Worker;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Xunit;

namespace Lab.Tests;

public class LeituraWorkerTests
{
    private readonly IConnection _connection = Substitute.For<IConnection>();
    private readonly IChannel _channel = Substitute.For<IChannel>();
    private readonly ILogger<LeituraWorker> _logger = Substitute.For<ILogger<LeituraWorker>>();
    private readonly IServiceScopeFactory _scopeFactory = Substitute.For<IServiceScopeFactory>();
    private readonly IServiceScope _scope = Substitute.For<IServiceScope>();
    private readonly IServiceProvider _provider = Substitute.For<IServiceProvider>();

    private AsyncEventingBasicConsumer? _capturedConsumer;
    private string? _capturedConsumeQueue;
    private bool _capturedAutoAck;

    private string? _capturedPublishRoutingKey;
    private BasicProperties? _capturedPublishProps;
    private byte[]? _capturedPublishBody;

    private ulong _capturedAckTag;
    private ulong _capturedNackTag;
    private bool _capturedNackRequeue;

    private LabDbContext? _db;

    public LeituraWorkerTests()
    {
        var options = new DbContextOptionsBuilder<LabDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .Options;
        _db = new LabDbContext(options);
        _db.Database.EnsureCreated();

        // Scope factory -> scope -> provider -> LabDbContext
        _scopeFactory.CreateScope().Returns(_scope);
        _scope.ServiceProvider.Returns(_provider);
        _provider.GetService(typeof(LabDbContext)).Returns(_db);

        // Canais: DeclareTopologyAsync cria um canal, ConsumeAsync cria outro
        _connection
            .CreateChannelAsync(Arg.Any<CreateChannelOptions?>(), Arg.Any<CancellationToken>())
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
                _capturedPublishRoutingKey = ci.ArgAt<string>(1);
                _capturedPublishProps = ci.ArgAt<BasicProperties>(3);
                _capturedPublishBody = ci.ArgAt<ReadOnlyMemory<byte>>(4).ToArray();
                return ValueTask.CompletedTask;
            });

        _channel
            .BasicAckAsync(Arg.Any<ulong>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                _capturedAckTag = ci.ArgAt<ulong>(0);
                return ValueTask.CompletedTask;
            });

        _channel
            .BasicNackAsync(Arg.Any<ulong>(), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                _capturedNackTag = ci.ArgAt<ulong>(0);
                _capturedNackRequeue = ci.ArgAt<bool>(2);
                return ValueTask.CompletedTask;
            });
    }

    private async Task<(LeituraWorker worker, CancellationTokenSource cts)> StartWorkerAsync()
    {
        var worker = new LeituraWorker(_connection, _scopeFactory, _logger);
        var cts = new CancellationTokenSource();
        _ = worker.StartAsync(cts.Token);
        // Espera o BasicConsumeAsync ser chamado (o worker fica preso no Task.Delay depois)
        for (int i = 0; i < 50 && _capturedConsumer is null; i++)
            await Task.Delay(10);
        Assert.NotNull(_capturedConsumer);
        return (worker, cts);
    }

    private static BasicDeliverEventArgs MakeDeliverEventArgs(
        byte[] body, string? replyTo, string? correlationId, ulong deliveryTag = 1)
    {
        var props = new BasicProperties
        {
            ReplyTo = replyTo,
            CorrelationId = correlationId
        };
        return new BasicDeliverEventArgs(
            consumerTag: "consumer-tag",
            deliveryTag: deliveryTag,
            redelivered: false,
            exchange: "",
            routingKey: "lab.pedidos.consulta",
            properties: props,
            body: body,
            cancellationToken: CancellationToken.None);
    }

    [Fact]
    public async Task ConsultaPorId_Encontrado_PublicaRespostaEAck()
    {
        // Seed
        var pedidoId = Guid.NewGuid();
        var criadoEm = DateTimeOffset.UtcNow;
        _db!.Pedidos.Add(new Pedido
        {
            PedidoId = pedidoId,
            Cliente = "cliente",
            Valor = 10.5m,
            CriadoEm = criadoEm,
            Status = "Criado"
        });
        await _db.SaveChangesAsync();

        var (worker, cts) = await StartWorkerAsync();

        var consulta = new PedidoConsulta(Guid.NewGuid(), pedidoId, null, null);
        var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(consulta));
        var ea = MakeDeliverEventArgs(body, "amq.rabbitmq.reply-to", consulta.CorrelationId.ToString());

        await _capturedConsumer!.HandleBasicDeliverAsync(
            "consumer-tag", 1, false, "", "lab.pedidos.consulta",
            ea.BasicProperties, ea.Body);

        Assert.Equal("amq.rabbitmq.reply-to", _capturedPublishRoutingKey);
        Assert.Equal(consulta.CorrelationId.ToString(), _capturedPublishProps!.CorrelationId);

        var resp = JsonSerializer.Deserialize<PedidoConsultaResposta>(
            Encoding.UTF8.GetString(_capturedPublishBody!));
        Assert.NotNull(resp);
        Assert.Equal(consulta.CorrelationId, resp!.CorrelationId);
        Assert.NotNull(resp.Pedido);
        Assert.Equal(pedidoId, resp.Pedido!.PedidoId);

        Assert.Equal(1UL, _capturedAckTag);

        cts.Cancel();
        await worker.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task ConsultaPorId_NaoEncontrado_PublicaRespostaComErroEAck()
    {
        var (worker, cts) = await StartWorkerAsync();

        var consulta = new PedidoConsulta(Guid.NewGuid(), Guid.NewGuid(), null, null);
        var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(consulta));
        var ea = MakeDeliverEventArgs(body, "amq.rabbitmq.reply-to", consulta.CorrelationId.ToString());

        await _capturedConsumer!.HandleBasicDeliverAsync(
            "consumer-tag", 1, false, "", "lab.pedidos.consulta",
            ea.BasicProperties, ea.Body);

        var resp = JsonSerializer.Deserialize<PedidoConsultaResposta>(
            Encoding.UTF8.GetString(_capturedPublishBody!));
        Assert.NotNull(resp);
        Assert.Equal("Não encontrado", resp!.Erro);
        Assert.Equal(1UL, _capturedAckTag);

        cts.Cancel();
        await worker.StopAsync(CancellationToken.None);
    }

   [Fact]
public async Task ConsultaLista_PublicaListaEAck()
{
    var pedidoId = Guid.NewGuid();
    _db!.Pedidos.Add(new Pedido
    {
        PedidoId = pedidoId,
        Cliente = "cliente",
        Valor = 10.5m,
        CriadoEm = DateTimeOffset.UtcNow,
        Status = "Criado"
    });
    await _db.SaveChangesAsync();

    var (worker, cts) = await StartWorkerAsync();

    var consulta = new PedidoConsulta(Guid.NewGuid(), null, 0, 20);
    var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(consulta));
    var ea = MakeDeliverEventArgs(body, "amq.rabbitmq.reply-to", consulta.CorrelationId.ToString());

    await _capturedConsumer!.HandleBasicDeliverAsync(
        "consumer-tag", 1, false, "", "lab.pedidos.consulta",
        ea.BasicProperties, ea.Body);

    // Esperar o handler assíncrono completar
    for (int i = 0; i < 100 && _capturedPublishBody is null; i++)
        await Task.Delay(10);

    Assert.NotNull(_capturedPublishBody);

    var resp = JsonSerializer.Deserialize<PedidoConsultaResposta>(
        Encoding.UTF8.GetString(_capturedPublishBody!));
    Assert.NotNull(resp);
    Assert.NotNull(resp!.Pedidos);
    Assert.Single(resp.Pedidos!);
    Assert.Equal(1UL, _capturedAckTag);

    cts.Cancel();
    await worker.StopAsync(CancellationToken.None);
}

    [Fact]
    public async Task PayloadInvalido_NackRequeueFalse()
    {
        var (worker, cts) = await StartWorkerAsync();

        var body = Encoding.UTF8.GetBytes("isto não é json");
        var ea = MakeDeliverEventArgs(body, "amq.rabbitmq.reply-to", Guid.NewGuid().ToString());

        await _capturedConsumer!.HandleBasicDeliverAsync(
            "consumer-tag", 1, false, "", "lab.pedidos.consulta",
            ea.BasicProperties, ea.Body);

        Assert.Equal(1UL, _capturedNackTag);
        Assert.False(_capturedNackRequeue);

        cts.Cancel();
        await worker.StopAsync(CancellationToken.None);
    }
}
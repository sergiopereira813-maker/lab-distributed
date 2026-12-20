using System.Text;
using System.Text.Json;
using System.Net.Http.Json;
using System.Net;
using Lab.Contracts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using RabbitMQ.Client;
using Xunit;

namespace Lab.Tests;


public class TestApiFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var apiProjectDir = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "Lab.Api"));
        builder.UseContentRoot(apiProjectDir);
    }
}

public class PedidoMapPostTests : IClassFixture<TestApiFactory>
{
    private readonly WebApplicationFactory<Program> _baseFactory;

  public PedidoMapPostTests(TestApiFactory factory)
    {
        _baseFactory = factory;
    }

    private (HttpClient client, Func<PedidoCriado?> getPublicado) CreateClientWithCapture()
    {
        var channel = Substitute.For<IChannel>();
        PedidoCriado? publicado = null;

        channel
            .BasicPublishAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(),
                Arg.Any<BasicProperties>(), Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                var body = ci.ArgAt<ReadOnlyMemory<byte>>(4).ToArray();
                publicado = JsonSerializer.Deserialize<PedidoCriado>(
                    Encoding.UTF8.GetString(body));
                return ValueTask.CompletedTask;
            });

        var connection = Substitute.For<IConnection>();
        connection
            .CreateChannelAsync(Arg.Any<CreateChannelOptions>(), Arg.Any<CancellationToken>())
            .Returns(channel);

        var factory = _baseFactory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IConnection>();
                services.AddSingleton(connection);
            });
        });

        return (factory.CreateClient(), () => publicado);
    }

    [Fact]
    public async Task PostPedidos_GeraPedidoIdECriadoEmNoServidor_Retorna202()
    {
        var (client, getPublicado) = CreateClientWithCapture();

        var response = await client.PostAsJsonAsync("/pedidos", new
        {
            cliente = "smoke-test",
            valor = 10.5m
        });

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);

        var publicado = getPublicado();
        Assert.NotNull(publicado);
        Assert.NotEqual(Guid.Empty, publicado!.PedidoId);
        Assert.NotEqual(default, publicado.CriadoEm);
        Assert.Equal("smoke-test", publicado.Cliente);
        Assert.Equal(10.5m, publicado.Valor);
    }

    [Fact]
    public async Task PostPedidos_IgnoraPedidoIdECriadoEmDoCliente()
    {
        var (client, getPublicado) = CreateClientWithCapture();

        var pedidoIdCliente = Guid.NewGuid();
        var criadoEmCliente = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);

        var response = await client.PostAsJsonAsync("/pedidos", new
        {
            cliente = "smoke-test",
            valor = 10.5m,
            pedidoId = pedidoIdCliente,
            criadoEm = criadoEmCliente
        });

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);

        var publicado = getPublicado();
        Assert.NotNull(publicado);
        // O servidor gera um PedidoId novo — não o do cliente
        Assert.NotEqual(pedidoIdCliente, publicado!.PedidoId);
        // O servidor gera CriadoEm novo — não o do cliente
        Assert.NotEqual(criadoEmCliente, publicado.CriadoEm);
    }
}
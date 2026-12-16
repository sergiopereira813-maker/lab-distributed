using Lab.Api.Services;
using Lab.Contracts;
using Lab.Data.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Lab.Tests;

public class PedidoServiceTests
{
    private static (LabDbContext db, SqliteConnection conn) NovoDb()
    {
        var conn = new SqliteConnection("DataSource=:memory:");
        conn.Open();
        var options = new DbContextOptionsBuilder<LabDbContext>()
            .UseSqlite(conn)
            .Options;
        var db = new LabDbContext(options);
        db.Database.EnsureCreated();
        return (db, conn);
    }

    private static PedidoCriado NovoPedido() => new(
        PedidoId: Guid.NewGuid(),
        Cliente: "Cliente Teste",
        Valor: 123.45m,
        CriadoEm: DateTimeOffset.UtcNow);

    [Fact]
    public async Task CriarPedidoAsync_GravaPedidoComStatusCriado()
    {
        var (db, conn) = NovoDb();
        await using var _ = conn;
        await using var __ = db;
        var service = new PedidoService(db);
        var pedido = NovoPedido();

        await service.CriarPedidoAsync(pedido);

        var salvo = await db.Pedidos.SingleAsync(p => p.PedidoId == pedido.PedidoId);
        Assert.Equal(pedido.PedidoId, salvo.PedidoId);
        Assert.Equal(pedido.Cliente, salvo.Cliente);
        Assert.Equal(pedido.Valor, salvo.Valor);
        Assert.Equal(pedido.CriadoEm, salvo.CriadoEm);
        Assert.Equal("Criado", salvo.Status);
    }

    [Fact]
    public async Task CriarPedidoAsync_GravaOutboxComTipoEPayloadCorretos()
    {
        var (db, conn) = NovoDb();
        await using var _ = conn;
        await using var __ = db;
        var service = new PedidoService(db);
        var pedido = NovoPedido();

        await service.CriarPedidoAsync(pedido);

        var outbox = await db.OutboxMessages.SingleAsync();
        Assert.Equal(nameof(PedidoCriado), outbox.Tipo);
        Assert.Null(outbox.ProcessadoEm);

        var payload = System.Text.Json.JsonSerializer.Deserialize<PedidoCriado>(outbox.Payload);
        Assert.NotNull(payload);
        Assert.Equal(pedido.PedidoId, payload!.PedidoId);
        Assert.Equal(pedido.Cliente, payload.Cliente);
        Assert.Equal(pedido.Valor, payload.Valor);
        Assert.Equal(pedido.CriadoEm, payload.CriadoEm);
    }
}
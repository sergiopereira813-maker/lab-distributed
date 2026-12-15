using System.Text.Json;
using Lab.Data.Models;
using Lab.Contracts;

namespace Lab.Api.Services;

public class PedidoService
{
    private readonly LabDbContext _db;

    public PedidoService(LabDbContext db)
    {
        _db = db;
    }

    public async Task CriarPedidoAsync(PedidoCriado pedido, CancellationToken ct = default)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        _db.Pedidos.Add(new Pedido
        {
            PedidoId = pedido.PedidoId,
            Cliente = pedido.Cliente,
            Valor = pedido.Valor,
            CriadoEm = pedido.CriadoEm,
            Status = "Criado"
        });

        _db.OutboxMessages.Add(new OutboxMessage
        {
            Id = Guid.NewGuid(),
            Tipo = nameof(PedidoCriado),
            Payload = JsonSerializer.Serialize(pedido),
            CriadoEm = DateTimeOffset.UtcNow,
            ProcessadoEm = null
        });

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}
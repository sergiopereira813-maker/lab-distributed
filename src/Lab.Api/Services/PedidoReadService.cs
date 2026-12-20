using Lab.Contracts;
using Lab.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace Lab.Api.Services;

public class PedidoReadService
{
    private readonly LabDbContext _db;

    public PedidoReadService(LabDbContext db)
    {
        _db = db;
    }

    public async Task<PedidoCriado?> ObterDiretoAsync(Guid pedidoId, CancellationToken ct = default)
    {
        var p = await _db.Pedidos
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.PedidoId == pedidoId, ct);

        return p is null ? null : MapearParaContrato(p);
    }

    public async Task<IReadOnlyList<PedidoCriado>> ListarDiretoAsync(
        int skip, int take, CancellationToken ct = default)
    {
        var lista = await _db.Pedidos
            .AsNoTracking()
            .OrderBy(x => x.CriadoEm)
            .Skip(skip)
            .Take(take)
            .ToListAsync(ct);

        return lista.Select(MapearParaContrato).ToList();
    }

    private static PedidoCriado MapearParaContrato(Pedido p) => new(
        PedidoId: p.PedidoId,
        Cliente: p.Cliente,
        Valor: p.Valor,
        CriadoEm: p.CriadoEm);
}
namespace Lab.Contracts;

public record PedidoAtualizado(
    Guid PedidoId,
    string Cliente,
    decimal Valor,
    DateTimeOffset AtualizadoEm);
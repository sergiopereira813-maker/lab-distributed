namespace Lab.Contracts;

public record PedidoProcessado(
    Guid PedidoId,
    string Status,
    DateTimeOffset ProcessadoEm);

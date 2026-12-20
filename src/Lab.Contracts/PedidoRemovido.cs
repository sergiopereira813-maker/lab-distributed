namespace Lab.Contracts;

public record PedidoRemovido(
    Guid PedidoId,
    DateTimeOffset RemovidoEm);
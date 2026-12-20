namespace Lab.Contracts;

public record PedidoConsulta(
    Guid CorrelationId,
    Guid? PedidoId,
    int? Skip,
    int? Take);
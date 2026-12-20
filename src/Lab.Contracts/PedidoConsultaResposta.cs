namespace Lab.Contracts;

public record PedidoConsultaResposta(
    Guid CorrelationId,
    PedidoCriado? Pedido,
    IReadOnlyList<PedidoCriado>? Pedidos,
    string? Erro);
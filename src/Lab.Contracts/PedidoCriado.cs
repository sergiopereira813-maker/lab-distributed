namespace Lab.Contracts;

public record PedidoCriado(
    Guid PedidoId,
    string Cliente,
    decimal Valor,
    DateTimeOffset CriadoEm);

    public record CriarPedidoRequest(string Cliente, decimal Valor);

namespace Lab.Contracts;

public record TarefaCriada(
    Guid TarefaId,
    Guid ClienteId,
    string Tipo,
    Guid? PerguntaId,
    string? PerguntaTexto,
    DateTimeOffset CriadoEm);

public record CriarTarefaRequest(
    Guid ClienteId,
    string Tipo,
    string? Pergunta);
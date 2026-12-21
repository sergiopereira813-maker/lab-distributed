namespace Lab.Contracts;

public record TarefaParaExecucao(
    Guid TarefaId,
    DateTimeOffset CriadoEm);
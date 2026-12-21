namespace Lab.Contracts;

public record ExecucaoIAConcluida(
    Guid TarefaId,
    string Modelo,
    string Prompt,
    int TokensEntrada,
    int TokensSaida,
    long LatenciaMs,
    double Confianca,
    string RespostaTexto);
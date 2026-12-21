using Lab.Contracts;

namespace Lab.Worker.Llama;

public interface ILlamaClient
{
    Task<ExecucaoIAConcluida> ExecutarAsync(
        Guid tarefaId,
        string prompt,
        CancellationToken ct = default);
}
using Lab.Contracts;

namespace Lab.Worker.Llama;

public sealed class MockLlamaClient : ILlamaClient
{
    private const string Modelo = "mock-llama";

    public async Task<ExecucaoIAConcluida> ExecutarAsync(
        Guid tarefaId,
        string prompt,
        CancellationToken ct = default)
    {
        var latencia = Random.Shared.Next(50, 300);
        await Task.Delay(latencia, ct);

        var resposta = $"Resposta simulada para: {prompt}";
        var tokensEntrada = Math.Max(1, prompt.Length / 4);
        var tokensSaida = Math.Max(1, resposta.Length / 4);

        return new ExecucaoIAConcluida(
            TarefaId: tarefaId,
            Modelo: Modelo,
            Prompt: prompt,
            TokensEntrada: tokensEntrada,
            TokensSaida: tokensSaida,
            LatenciaMs: latencia,
            Confianca: 0.85,
            RespostaTexto: resposta);
    }
}
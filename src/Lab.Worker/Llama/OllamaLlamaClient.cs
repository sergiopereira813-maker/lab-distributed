using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Lab.Contracts;

namespace Lab.Worker.Llama;

public sealed class OllamaLlamaClient : ILlamaClient
{
    private readonly HttpClient _http;
    private readonly string _modelo;
    private readonly string _url;

    public OllamaLlamaClient(HttpClient http)
    {
        _http = http;
        _url = Environment.GetEnvironmentVariable("OLLAMA_URL") ?? "http://ollama:11434";
        _modelo = Environment.GetEnvironmentVariable("OLLAMA_MODEL") ?? "llama3.1:8b";
    }

    public async Task<ExecucaoIAConcluida> ExecutarAsync(
        Guid tarefaId,
        string prompt,
        CancellationToken ct = default)
    {
        var request = new OllamaGenerateRequest(_modelo, prompt, Stream: false);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        using var resp = await _http.PostAsJsonAsync($"{_url}/api/generate", request, ct);
        resp.EnsureSuccessStatusCode();
        var body = await resp.Content.ReadFromJsonAsync<OllamaGenerateResponse>(cancellationToken: ct)
                   ?? throw new InvalidOperationException("Resposta vazia do Ollama");
        sw.Stop();

        var latenciaMs = body.TotalDuration > 0
            ? body.TotalDuration / 1_000_000
            : sw.ElapsedMilliseconds;

        return new ExecucaoIAConcluida(
            TarefaId: tarefaId,
            Modelo: _modelo,
            Prompt: prompt,
            TokensEntrada: body.PromptEvalCount ?? 0,
            TokensSaida: body.EvalCount ?? 0,
            LatenciaMs: latenciaMs,
            Confianca: 0.85,
            RespostaTexto: body.Response ?? string.Empty);
    }

    private sealed record OllamaGenerateRequest(
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("prompt")] string Prompt,
        [property: JsonPropertyName("stream")] bool Stream);

    private sealed record OllamaGenerateResponse(
        [property: JsonPropertyName("response")] string? Response,
        [property: JsonPropertyName("eval_count")] int? EvalCount,
        [property: JsonPropertyName("prompt_eval_count")] int? PromptEvalCount,
        [property: JsonPropertyName("total_duration")] long TotalDuration);
}
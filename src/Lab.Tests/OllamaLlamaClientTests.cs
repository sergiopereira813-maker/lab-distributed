using System.Net;
using System.Text;
using System.Text.Json;
using Lab.Worker.Llama;
using Xunit;

namespace Lab.Tests;

public class OllamaLlamaClientTests
{
    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _status;
        private readonly string _json;
        public string? CapturedBody { get; private set; }
        public string? CapturedPath { get; private set; }

        public StubHandler(HttpStatusCode status, string json)
        {
            _status = status;
            _json = json;
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken ct)
        {
            CapturedPath = request.RequestUri?.AbsolutePath;
            CapturedBody = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(_status)
            {
                Content = new StringContent(_json, Encoding.UTF8, "application/json")
            };
        }
    }

    private static (OllamaLlamaClient sut, StubHandler handler) CriarSut(string responseJson)
    {
        var handler = new StubHandler(HttpStatusCode.OK, responseJson);
        var http = new HttpClient(handler) { BaseAddress = new Uri("http://ollama:11434") };
        return (new OllamaLlamaClient(http), handler);
    }

    [Fact]
    public async Task ExecutarAsync_ChamaApiGenerate_ComModeloEPrompt()
    {
        var (sut, handler) = CriarSut("""{"response":"ok","eval_count":5,"prompt_eval_count":3,"total_duration":87000000}""");

        await sut.ExecutarAsync(Guid.NewGuid(), "O que é Kubernetes?");

        Assert.Equal("/api/generate", handler.CapturedPath);
        Assert.NotNull(handler.CapturedBody);
        using var doc = JsonDocument.Parse(handler.CapturedBody!);
        Assert.Equal("O que é Kubernetes?", doc.RootElement.GetProperty("prompt").GetString());
        Assert.False(doc.RootElement.GetProperty("stream").GetBoolean());
        Assert.False(string.IsNullOrEmpty(doc.RootElement.GetProperty("model").GetString()));
    }

    [Fact]
    public async Task ExecutarAsync_MapeiaRespostaParaExecucaoIAConcluida()
    {
        var (sut, _) = CriarSut(
            """{"response":"Kubernetes é um orquestrador.","eval_count":42,"prompt_eval_count":10,"total_duration":87000000}""");
        var tarefaId = Guid.NewGuid();

        var resultado = await sut.ExecutarAsync(tarefaId, "O que é Kubernetes?");

        Assert.Equal(tarefaId, resultado.TarefaId);
        Assert.Equal("Kubernetes é um orquestrador.", resultado.RespostaTexto);
        Assert.Equal(42, resultado.TokensSaida);
        Assert.Equal(10, resultado.TokensEntrada);
        Assert.Equal(87, resultado.LatenciaMs);       // 87_000_000 ns / 1_000_000
        Assert.Equal(0.85, resultado.Confianca);
        Assert.Equal("O que é Kubernetes?", resultado.Prompt);
        Assert.False(string.IsNullOrEmpty(resultado.Modelo));
    }

    [Fact]
    public async Task ExecutarAsync_QuandoHttpFalha_LancaHttpRequestException()
    {
        var handler = new StubHandler(HttpStatusCode.InternalServerError, "{}");
        var http = new HttpClient(handler) { BaseAddress = new Uri("http://ollama:11434") };
        var sut = new OllamaLlamaClient(http);

        await Assert.ThrowsAsync<HttpRequestException>(
            () => sut.ExecutarAsync(Guid.NewGuid(), "ping"));
    }
}
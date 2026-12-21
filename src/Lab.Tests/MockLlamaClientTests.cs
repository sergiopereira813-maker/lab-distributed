using Lab.Worker.Llama;
using Xunit;

namespace Lab.Tests;

public class MockLlamaClientTests
{
    private readonly MockLlamaClient _sut = new();

    [Fact]
    public async Task ExecutarAsync_RetornaRespostaNaoVazia()
    {
        var resultado = await _sut.ExecutarAsync(Guid.NewGuid(), "O que é Kubernetes?");

        Assert.False(string.IsNullOrWhiteSpace(resultado.RespostaTexto));
        Assert.Contains("O que é Kubernetes?", resultado.RespostaTexto);
    }

    [Fact]
    public async Task ExecutarAsync_RetornaLatenciaPositiva()
    {
        var resultado = await _sut.ExecutarAsync(Guid.NewGuid(), "ping");

        Assert.True(resultado.LatenciaMs > 0);
    }

    [Fact]
    public async Task ExecutarAsync_EcoaTarefaId()
    {
        var tarefaId = Guid.NewGuid();

        var resultado = await _sut.ExecutarAsync(tarefaId, "ping");

        Assert.Equal(tarefaId, resultado.TarefaId);
    }

    [Fact]
    public async Task ExecutarAsync_ConfiancaEntreZeroEUm()
    {
        var resultado = await _sut.ExecutarAsync(Guid.NewGuid(), "ping");

        Assert.InRange(resultado.Confianca, 0.0, 1.0);
    }

    [Fact]
    public async Task ExecutarAsync_TokensPositivos()
    {
        var resultado = await _sut.ExecutarAsync(Guid.NewGuid(), "uma pergunta qualquer");

        Assert.True(resultado.TokensEntrada > 0);
        Assert.True(resultado.TokensSaida > 0);
    }
}
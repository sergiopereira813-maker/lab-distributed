using Lab.Contracts;
using Lab.Data.Models;
using Lab.Worker;
using Lab.Worker.Llama;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using RabbitMQ.Client;
using Xunit;

namespace Lab.Tests;

public class AgenteWorkerTests
{
    private static LabDbContext CriarDb()
    {
        var options = new DbContextOptionsBuilder<LabDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new LabDbContext(options);
    }

    private static AgenteWorker CriarSut(IServiceScopeFactory scopeFactory, ILlamaClient llama)
    {
        return new AgenteWorker(
            Substitute.For<ILogger<AgenteWorker>>(),
            Substitute.For<IConnection>(),
            scopeFactory,
            llama);
    }

    private static IServiceScopeFactory CriarScopeFactoryComDb(LabDbContext db)
    {
        var services = new ServiceCollection();
        services.AddSingleton(db);
        var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IServiceScopeFactory>();
    }

    private static (Tarefa tarefa, Pergunta pergunta) SeedTarefaComPergunta(LabDbContext db)
    {
        var tarefaId = Guid.NewGuid();
        var perguntaId = Guid.NewGuid();
        var agora = DateTimeOffset.UtcNow;

        var tarefa = new Tarefa
        {
            TarefaId = tarefaId,
            ClienteId = Guid.NewGuid(),
            Tipo = "responder_pergunta",
            Status = "pendente",
            CriadoEm = agora
        };
        var pergunta = new Pergunta
        {
            PerguntaId = perguntaId,
            TarefaId = tarefaId,
            Texto = "O que é Kubernetes?",
            CriadoEm = agora
        };

        db.Tarefas.Add(tarefa);
        db.Perguntas.Add(pergunta);
        db.SaveChanges();

        return (tarefa, pergunta);
    }

    [Fact]
    public async Task ProcessarAsync_TarefaEPerguntaExistem_GravaExecucaoERespostaEMarcaOk()
    {
        var db = CriarDb();
        var (tarefa, pergunta) = SeedTarefaComPergunta(db);
        var sut = CriarSut(CriarScopeFactoryComDb(db), new MockLlamaClient());

        await sut.ProcessarAsync(new TarefaParaExecucao(tarefa.TarefaId, tarefa.CriadoEm), CancellationToken.None);

        var execucao = await db.ExecucoesIA.SingleAsync(e => e.TarefaId == tarefa.TarefaId);
        Assert.Equal("mock-llama", execucao.Modelo);
        Assert.Equal("O que é Kubernetes?", execucao.Prompt);
        Assert.True(execucao.TokensEntrada > 0);
        Assert.True(execucao.TokensSaida > 0);
        Assert.True(execucao.LatenciaMs > 0);
        Assert.InRange(execucao.Confianca!.Value, 0m, 1m);

        var resposta = await db.Respostas.SingleAsync(r => r.PerguntaId == pergunta.PerguntaId);
        Assert.Contains("O que é Kubernetes?", resposta.Texto);

        var tarefaAtualizada = await db.Tarefas.SingleAsync(t => t.TarefaId == tarefa.TarefaId);
        Assert.Equal("ok", tarefaAtualizada.Status);
    }

    [Fact]
    public async Task ProcessarAsync_TarefaNaoExiste_LancaInvalidOperationException()
    {
        var db = CriarDb();
        var sut = CriarSut(CriarScopeFactoryComDb(db), new MockLlamaClient());

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => sut.ProcessarAsync(new TarefaParaExecucao(Guid.NewGuid(), DateTimeOffset.UtcNow), CancellationToken.None));

        Assert.Contains("não encontrada", ex.Message);
    }

    [Fact]
    public async Task ProcessarAsync_PerguntaNaoExiste_LancaInvalidOperationException()
    {
        var db = CriarDb();
        var tarefa = new Tarefa
        {
            TarefaId = Guid.NewGuid(),
            ClienteId = Guid.NewGuid(),
            Tipo = "responder_pergunta",
            Status = "pendente",
            CriadoEm = DateTimeOffset.UtcNow
        };
        db.Tarefas.Add(tarefa);
        db.SaveChanges();

        var sut = CriarSut(CriarScopeFactoryComDb(db), new MockLlamaClient());

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => sut.ProcessarAsync(new TarefaParaExecucao(tarefa.TarefaId, tarefa.CriadoEm), CancellationToken.None));

        Assert.Contains("Pergunta", ex.Message);
    }

    [Fact]
    public async Task ProcessarAsync_RespostaUsaPerguntaId_NaoTarefaId()
    {
        var db = CriarDb();
        var (tarefa, pergunta) = SeedTarefaComPergunta(db);
        var sut = CriarSut(CriarScopeFactoryComDb(db), new MockLlamaClient());

        await sut.ProcessarAsync(new TarefaParaExecucao(tarefa.TarefaId, tarefa.CriadoEm), CancellationToken.None);

        var resposta = await db.Respostas.SingleAsync();
        Assert.Equal(pergunta.PerguntaId, resposta.PerguntaId);
        Assert.NotEqual(tarefa.TarefaId, resposta.PerguntaId);
    }
}
using Lab.Data.Models;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Lab.Tests;

public class LabDbContextIntegrationTests
{
    private const string ConnectionString =
        "Server=localhost,1433;Database=LabDistributedTest;User Id=sa;Password=SuaSenhaForte!123;TrustServerCertificate=True;";

    private static LabDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<LabDbContext>()
            .UseSqlServer(ConnectionString)
            .Options;
        return new LabDbContext(options);
    }

    [Fact]
    public async Task SchemaAgente_TabelasExistem_ComMapeamentoCorreto()
    {
        await using var db = CreateContext();

        // Cria o banco de teste (o schema agente é criado pelo HasDefaultSchema + EnsureCreated)
        await db.Database.EnsureDeletedAsync();
        await db.Database.EnsureCreatedAsync();

        // Confirma que as 6 tabelas existem no schema agente
        var tabelas = await db.Database
            .SqlQuery<string>($"SELECT TABLE_NAME FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA = 'agente'")
            .ToListAsync();

        Assert.Contains("Cliente", tabelas);
        Assert.Contains("Tarefa", tabelas);
        Assert.Contains("Pergunta", tabelas);
        Assert.Contains("Resposta", tabelas);
        Assert.Contains("ExecucaoIA", tabelas);
        Assert.Contains("Artefato", tabelas);
    }

    [Fact]
    public async Task Tarefa_ComPergunta_GravaERecupera()
    {
        await using var db = CreateContext();
        await db.Database.EnsureDeletedAsync();
        await db.Database.EnsureCreatedAsync();

        var clienteId = Guid.NewGuid();
        var tarefaId = Guid.NewGuid();
        var perguntaId = Guid.NewGuid();

        db.Clientes.Add(new Cliente { ClienteId = clienteId, Nome = "Cliente Teste" });
        db.Tarefas.Add(new Tarefa
        {
            TarefaId = tarefaId,
            ClienteId = clienteId,
            Tipo = "responder_pergunta",
            Status = "pendente"
        });
        db.Perguntas.Add(new Pergunta
        {
            PerguntaId = perguntaId,
            TarefaId = tarefaId,
            Texto = "Qual é a capital da França?"
        });
        await db.SaveChangesAsync();

        var tarefa = await db.Tarefas
            .Include(t => t.Perguntas)
            .FirstOrDefaultAsync(t => t.TarefaId == tarefaId);

        Assert.NotNull(tarefa);
        Assert.Equal("responder_pergunta", tarefa!.Tipo);
        Assert.Single(tarefa.Perguntas);
        Assert.Equal("Qual é a capital da França?", tarefa.Perguntas.First().Texto);
    }

    [Fact]
    public async Task ExecucaoIA_ComResposta_GravaERecupera()
    {
        await using var db = CreateContext();
        await db.Database.EnsureDeletedAsync();
        await db.Database.EnsureCreatedAsync();

        var clienteId = Guid.NewGuid();
        var tarefaId = Guid.NewGuid();
        var perguntaId = Guid.NewGuid();
        var execucaoId = Guid.NewGuid();
        var respostaId = Guid.NewGuid();

        db.Clientes.Add(new Cliente { ClienteId = clienteId, Nome = "Cliente Teste" });
        db.Tarefas.Add(new Tarefa
        {
            TarefaId = tarefaId,
            ClienteId = clienteId,
            Tipo = "responder_pergunta",
            Status = "ok"
        });
        db.Perguntas.Add(new Pergunta
        {
            PerguntaId = perguntaId,
            TarefaId = tarefaId,
            Texto = "O que é Kubernetes?"
        });
        db.ExecucoesIA.Add(new ExecucaoIA
        {
            ExecucaoIAId = execucaoId,
            TarefaId = tarefaId,
            Modelo = "mock-llama",
            Prompt = "O que é Kubernetes?",
            TokensEntrada = 10,
            TokensSaida = 20,
            LatenciaMs = 87,
            Confianca = 0.85m
        });
        db.Respostas.Add(new Resposta
        {
            RespostaId = respostaId,
            PerguntaId = perguntaId,
            Texto = "Resposta simulada para: O que é Kubernetes?"
        });
        await db.SaveChangesAsync();

        var tarefa = await db.Tarefas
            .Include(t => t.ExecucoesIA)
            .FirstOrDefaultAsync(t => t.TarefaId == tarefaId);
        var pergunta = await db.Perguntas
            .Include(p => p.Resposta)
            .FirstOrDefaultAsync(p => p.PerguntaId == perguntaId);

        Assert.NotNull(tarefa);
        Assert.Equal("ok", tarefa!.Status);
        Assert.Single(tarefa.ExecucoesIA);
        var execucao = tarefa.ExecucoesIA.First();
        Assert.Equal("mock-llama", execucao.Modelo);
        Assert.Equal("O que é Kubernetes?", execucao.Prompt);
        Assert.Equal(87, execucao.LatenciaMs);
        Assert.Equal(0.85m, execucao.Confianca);

        Assert.NotNull(pergunta);
        Assert.NotNull(pergunta!.Resposta);
        Assert.Equal("Resposta simulada para: O que é Kubernetes?", pergunta.Resposta.Texto);
    }
}
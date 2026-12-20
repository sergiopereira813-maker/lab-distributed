using System;

namespace Lab.Data.Models;

public partial class ExecucaoIA
{
    public Guid ExecucaoIAId { get; set; }

    public Guid TarefaId { get; set; }

    public string Modelo { get; set; } = null!;

    public string Prompt { get; set; } = null!;

    public int? TokensEntrada { get; set; }

    public int? TokensSaida { get; set; }

    public int? LatenciaMs { get; set; }

    public decimal? Confianca { get; set; }

    public DateTimeOffset CriadoEm { get; set; }

    public virtual Tarefa Tarefa { get; set; } = null!;
}
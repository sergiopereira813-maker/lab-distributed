using System;
using System.Collections.Generic;

namespace Lab.Data.Models;

public partial class Tarefa
{
    public Guid TarefaId { get; set; }

    public Guid ClienteId { get; set; }

    public string Tipo { get; set; } = null!;

    public string Status { get; set; } = null!;

    public DateTimeOffset CriadoEm { get; set; }

    public DateTimeOffset? ConcluidoEm { get; set; }

    public virtual Cliente Cliente { get; set; } = null!;

    public virtual ICollection<Pergunta> Perguntas { get; set; } = new List<Pergunta>();

    public virtual ICollection<ExecucaoIA> ExecucoesIA { get; set; } = new List<ExecucaoIA>();

    public virtual ICollection<Artefato> Artefatos { get; set; } = new List<Artefato>();
}
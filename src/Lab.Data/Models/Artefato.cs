using System;

namespace Lab.Data.Models;

public partial class Artefato
{
    public Guid ArtefatoId { get; set; }

    public Guid TarefaId { get; set; }

    public string Caminho { get; set; } = null!;

    public string? Hash { get; set; }

    public string Status { get; set; } = null!;

    public DateTimeOffset CriadoEm { get; set; }

    public virtual Tarefa Tarefa { get; set; } = null!;
}
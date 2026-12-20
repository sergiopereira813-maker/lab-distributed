using System;
using System.Collections.Generic;

namespace Lab.Data.Models;

public partial class Pergunta
{
    public Guid PerguntaId { get; set; }

    public Guid TarefaId { get; set; }

    public string Texto { get; set; } = null!;

    public DateTimeOffset CriadoEm { get; set; }

    public virtual Tarefa Tarefa { get; set; } = null!;

    public virtual Resposta? Resposta { get; set; }
}
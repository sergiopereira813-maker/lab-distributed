using System;

namespace Lab.Data.Models;

public partial class Resposta
{
    public Guid RespostaId { get; set; }

    public Guid PerguntaId { get; set; }

    public string Texto { get; set; } = null!;

    public DateTimeOffset CriadoEm { get; set; }

    public virtual Pergunta Pergunta { get; set; } = null!;
}
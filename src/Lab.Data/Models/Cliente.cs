using System;

namespace Lab.Data.Models;

public partial class Cliente
{
    public Guid ClienteId { get; set; }

    public string Nome { get; set; } = null!;

    public DateTimeOffset CriadoEm { get; set; }
}
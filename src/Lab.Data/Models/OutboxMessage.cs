using System;
using System.Collections.Generic;

namespace Lab.Data.Models;

public partial class OutboxMessage
{
    public Guid Id { get; set; }

    public string Tipo { get; set; } = null!;

    public string Payload { get; set; } = null!;

    public DateTimeOffset CriadoEm { get; set; }

    public DateTimeOffset? ProcessadoEm { get; set; }
}

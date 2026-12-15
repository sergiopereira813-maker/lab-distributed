using System;
using System.Collections.Generic;

namespace Lab.Data.Models;

public partial class Pedido
{
    public Guid PedidoId { get; set; }

    public string Cliente { get; set; } = null!;

    public decimal Valor { get; set; }

    public DateTimeOffset CriadoEm { get; set; }

    public string Status { get; set; } = null!;
}

using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;

namespace Lab.Data.Models;

public partial class LabDbContext : DbContext
{
    public LabDbContext()
    {
    }

    public LabDbContext(DbContextOptions<LabDbContext> options)
        : base(options)
    {
    }


    public virtual DbSet<Pedido> Pedidos { get; set; }


    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Pedido>(entity =>
        {
            entity.HasKey(e => e.PedidoId).HasName("PK__Pedidos__09BA1430B7A9ABE3");

            entity.Property(e => e.PedidoId).ValueGeneratedNever();
            entity.Property(e => e.Cliente).HasMaxLength(200);
            entity.Property(e => e.Status)
                .HasMaxLength(50)
                .HasDefaultValue("Criado");
            entity.Property(e => e.Valor).HasColumnType("decimal(18, 2)");
        });

        OnModelCreatingPartial(modelBuilder);
    }

    partial void OnModelCreatingPartial(ModelBuilder modelBuilder);
}

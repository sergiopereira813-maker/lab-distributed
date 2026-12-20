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

    public virtual DbSet<Cliente> Clientes { get; set; }
    public virtual DbSet<Tarefa> Tarefas { get; set; }
    public virtual DbSet<Pergunta> Perguntas { get; set; }
    public virtual DbSet<Resposta> Respostas { get; set; }
    public virtual DbSet<ExecucaoIA> ExecucoesIA { get; set; }
    public virtual DbSet<Artefato> Artefatos { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("agente");
        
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

        // ---- Domínio agente (Database First: schema agente) ----

        modelBuilder.Entity<Cliente>(entity =>
        {
            entity.ToTable("Cliente", "agente");
            entity.HasKey(e => e.ClienteId);
            entity.Property(e => e.ClienteId).ValueGeneratedNever();
            entity.Property(e => e.Nome).HasMaxLength(200);
        });

        modelBuilder.Entity<Tarefa>(entity =>
        {
            entity.ToTable("Tarefa", "agente");
            entity.HasKey(e => e.TarefaId);
            entity.Property(e => e.TarefaId).ValueGeneratedNever();
            entity.Property(e => e.Tipo).HasMaxLength(30);
            entity.Property(e => e.Status).HasMaxLength(30).HasDefaultValue("pendente");

            entity.HasOne(e => e.Cliente)
                .WithMany()
                .HasForeignKey(e => e.ClienteId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Pergunta>(entity =>
        {
            entity.ToTable("Pergunta", "agente");
            entity.HasKey(e => e.PerguntaId);
            entity.Property(e => e.PerguntaId).ValueGeneratedNever();

            entity.HasOne(e => e.Tarefa)
                .WithMany(t => t.Perguntas)
                .HasForeignKey(e => e.TarefaId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Resposta>(entity =>
        {
            entity.ToTable("Resposta", "agente");
            entity.HasKey(e => e.RespostaId);
            entity.Property(e => e.RespostaId).ValueGeneratedNever();

            entity.HasOne(e => e.Pergunta)
                .WithOne(p => p.Resposta)
                .HasForeignKey<Resposta>(e => e.PerguntaId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ExecucaoIA>(entity =>
        {
            entity.ToTable("ExecucaoIA", "agente");
            entity.HasKey(e => e.ExecucaoIAId);
            entity.Property(e => e.ExecucaoIAId).ValueGeneratedNever();
            entity.Property(e => e.Modelo).HasMaxLength(100);
            entity.Property(e => e.Confianca).HasColumnType("decimal(5, 4)");

            entity.HasOne(e => e.Tarefa)
                .WithMany(t => t.ExecucoesIA)
                .HasForeignKey(e => e.TarefaId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Artefato>(entity =>
        {
            entity.ToTable("Artefato", "agente");
            entity.HasKey(e => e.ArtefatoId);
            entity.Property(e => e.ArtefatoId).ValueGeneratedNever();
            entity.Property(e => e.Caminho).HasMaxLength(500);
            entity.Property(e => e.Hash).HasMaxLength(64);
            entity.Property(e => e.Status).HasMaxLength(30).HasDefaultValue("pendente");

            entity.HasOne(e => e.Tarefa)
                .WithMany(t => t.Artefatos)
                .HasForeignKey(e => e.TarefaId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        OnModelCreatingPartial(modelBuilder);
    }

    partial void OnModelCreatingPartial(ModelBuilder modelBuilder);
}
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WhatsCrm.Api.Entities;

namespace WhatsCrm.Api.Configurations;

public class IntegracaoEntregaConfiguration : IEntityTypeConfiguration<IntegracaoEntrega>
{
    public void Configure(EntityTypeBuilder<IntegracaoEntrega> builder)
    {
        builder.ToTable("integracao_entregas");

        builder.HasKey(e => e.Id);

        builder.Property(e => e.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(e => e.EmpresaId).HasColumnName("empresa_id").IsRequired();
        builder.Property(e => e.Tipo).HasColumnName("tipo").HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(e => e.CanalId).HasColumnName("canal_id");
        builder.Property(e => e.DestinoId).HasColumnName("destino_id");
        builder.Property(e => e.ConversaId).HasColumnName("conversa_id");
        builder.Property(e => e.MensagemId).HasColumnName("mensagem_id");
        builder.Property(e => e.Evento).HasColumnName("evento").HasMaxLength(50).IsRequired();
        builder.Property(e => e.Corpo).HasColumnName("corpo").IsRequired();
        builder.Property(e => e.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(e => e.Tentativas).HasColumnName("tentativas").IsRequired();
        builder.Property(e => e.ProximaTentativaEm).HasColumnName("proxima_tentativa_em").IsRequired();

        // Quem reserva uma entrega muda este campo; se outra instância reservou antes,
        // a gravação falha por concorrência e a entrega é deixada para ela.
        builder.Property(e => e.ReservadaAte).HasColumnName("reservada_ate").IsConcurrencyToken();

        builder.Property(e => e.UltimoStatusHttp).HasColumnName("ultimo_status_http");
        builder.Property(e => e.UltimoErro).HasColumnName("ultimo_erro").HasMaxLength(300);
        builder.Property(e => e.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(e => e.FinalizadaEm).HasColumnName("finalizada_em");

        builder.HasIndex(e => new { e.Status, e.ProximaTentativaEm });
        builder.HasIndex(e => new { e.ConversaId, e.Id });
        builder.HasIndex(e => new { e.EmpresaId, e.CanalId, e.Id });

        builder.HasOne<Empresa>()
            .WithMany()
            .HasForeignKey(e => e.EmpresaId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Canal>()
            .WithMany()
            .HasForeignKey(e => e.CanalId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<Conversa>()
            .WithMany()
            .HasForeignKey(e => e.ConversaId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<Mensagem>()
            .WithMany()
            .HasForeignKey(e => e.MensagemId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

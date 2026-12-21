using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WhatsCrm.Api.Entities;

namespace WhatsCrm.Api.Configurations;

public class ConversaConfiguration : IEntityTypeConfiguration<Conversa>
{
    public void Configure(EntityTypeBuilder<Conversa> builder)
    {
        builder.ToTable("conversas");

        builder.HasKey(c => c.Id);

        builder.Property(c => c.Id).HasColumnName("id");
        builder.Property(c => c.EmpresaId).HasColumnName("empresa_id").IsRequired();
        builder.Property(c => c.ContatoId).HasColumnName("contato_id").IsRequired();
        builder.Property(c => c.CanalId).HasColumnName("canal_id").IsRequired();
        builder.Property(c => c.ResponsavelUsuarioId).HasColumnName("responsavel_usuario_id");
        builder.Property(c => c.ProviderChatId).HasColumnName("provider_chat_id").HasMaxLength(255);
        builder.Property(c => c.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(c => c.UltimaMensagemEm).HasColumnName("ultima_mensagem_em").IsRequired();
        builder.Property(c => c.UltimaMensagemTexto).HasColumnName("ultima_mensagem_texto").HasMaxLength(200);
        builder.Property(c => c.QuantidadeNaoLidas).HasColumnName("quantidade_nao_lidas").IsRequired();
        builder.Property(c => c.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(c => c.UpdatedAt).HasColumnName("updated_at").IsRequired();

        builder.HasIndex(c => new { c.EmpresaId, c.UltimaMensagemEm });
        builder.HasIndex(c => new { c.ContatoId, c.CanalId }).IsUnique();
        builder.HasIndex(c => c.CanalId);

        builder.HasOne(c => c.Contato)
            .WithMany()
            .HasForeignKey(c => c.ContatoId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(c => c.Canal)
            .WithMany()
            .HasForeignKey(c => c.CanalId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(c => c.ResponsavelUsuario)
            .WithMany()
            .HasForeignKey(c => c.ResponsavelUsuarioId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

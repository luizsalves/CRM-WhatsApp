using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WhatsCrm.Api.Entities;

namespace WhatsCrm.Api.Configurations;

public class ContatoIdentidadeConfiguration : IEntityTypeConfiguration<ContatoIdentidade>
{
    public void Configure(EntityTypeBuilder<ContatoIdentidade> builder)
    {
        builder.ToTable("contato_identidades");

        builder.HasKey(i => i.Id);

        builder.Property(i => i.Id).HasColumnName("id");
        builder.Property(i => i.EmpresaId).HasColumnName("empresa_id").IsRequired();
        builder.Property(i => i.ContatoId).HasColumnName("contato_id").IsRequired();
        builder.Property(i => i.CanalId).HasColumnName("canal_id").IsRequired();
        builder.Property(i => i.IdExterno).HasColumnName("id_externo").HasMaxLength(255).IsRequired();
        builder.Property(i => i.Nome).HasColumnName("nome").HasMaxLength(200);
        builder.Property(i => i.FotoUrl).HasColumnName("foto_url").HasMaxLength(2048);
        builder.Property(i => i.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(i => i.UpdatedAt).HasColumnName("updated_at").IsRequired();

        builder.HasIndex(i => new { i.CanalId, i.IdExterno }).IsUnique();
        builder.HasIndex(i => i.ContatoId);

        builder.HasOne<Empresa>()
            .WithMany()
            .HasForeignKey(i => i.EmpresaId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(i => i.Contato)
            .WithMany()
            .HasForeignKey(i => i.ContatoId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(i => i.Canal)
            .WithMany()
            .HasForeignKey(i => i.CanalId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

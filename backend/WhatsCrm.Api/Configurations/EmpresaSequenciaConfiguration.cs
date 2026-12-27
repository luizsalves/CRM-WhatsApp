using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WhatsCrm.Api.Entities;

namespace WhatsCrm.Api.Configurations;

public class EmpresaSequenciaConfiguration : IEntityTypeConfiguration<EmpresaSequencia>
{
    public void Configure(EntityTypeBuilder<EmpresaSequencia> builder)
    {
        builder.ToTable("empresa_sequencias");

        builder.HasKey(s => new { s.EmpresaId, s.Nome });

        builder.Property(s => s.EmpresaId).HasColumnName("empresa_id");
        builder.Property(s => s.Nome).HasColumnName("nome").HasMaxLength(30);
        builder.Property(s => s.UltimoValor).HasColumnName("ultimo_valor").IsRequired();

        builder.HasOne<Empresa>()
            .WithMany()
            .HasForeignKey(s => s.EmpresaId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

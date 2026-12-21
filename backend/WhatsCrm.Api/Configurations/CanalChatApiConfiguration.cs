using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WhatsCrm.Api.Entities;

namespace WhatsCrm.Api.Configurations;

public class CanalChatApiConfiguration : IEntityTypeConfiguration<CanalChatApi>
{
    public void Configure(EntityTypeBuilder<CanalChatApi> builder)
    {
        builder.ToTable("canais_chat_api");

        builder.HasKey(c => c.CanalId);

        builder.Property(c => c.CanalId).HasColumnName("canal_id").ValueGeneratedNever();
        builder.Property(c => c.TokenHash).HasColumnName("token_hash").HasMaxLength(64).IsRequired();
        builder.Property(c => c.TokenProtegido).HasColumnName("token_protegido").IsRequired();
        builder.Property(c => c.TokenGeradoEm).HasColumnName("token_gerado_em").IsRequired();
        builder.Property(c => c.UrlSaidaProtegida).HasColumnName("url_saida_protegida");

        builder.HasOne(c => c.Canal)
            .WithOne(c => c.ChatApi)
            .HasForeignKey<CanalChatApi>(c => c.CanalId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

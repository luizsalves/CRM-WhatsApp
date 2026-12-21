namespace WhatsCrm.Api.Entities;

/// <summary>Quem é o contato dentro de um canal (o identificador que o integrador usa para ele).</summary>
public class ContatoIdentidade
{
    public Guid Id { get; set; }
    public Guid EmpresaId { get; set; }
    public Guid ContatoId { get; set; }
    public Guid CanalId { get; set; }
    public string IdExterno { get; set; } = string.Empty;
    public string? Nome { get; set; }
    public string? FotoUrl { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public Contato Contato { get; set; } = null!;
    public Canal Canal { get; set; } = null!;
}

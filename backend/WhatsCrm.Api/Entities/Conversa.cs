namespace WhatsCrm.Api.Entities;

public class Conversa
{
    public Guid Id { get; set; }
    public Guid EmpresaId { get; set; }
    public Guid ContatoId { get; set; }
    public Guid CanalId { get; set; }
    public Guid? ResponsavelUsuarioId { get; set; }

    /// <summary>
    /// Identificador do contato no provedor de onde veio o último evento desta conversa.
    /// É para ele que as respostas são enviadas (no canal de API, o sender.id).
    /// </summary>
    public string? ProviderChatId { get; set; }

    public StatusConversa Status { get; set; } = StatusConversa.ABERTA;
    public DateTimeOffset UltimaMensagemEm { get; set; }
    public string? UltimaMensagemTexto { get; set; }
    public int QuantidadeNaoLidas { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public Contato Contato { get; set; } = null!;
    public Canal Canal { get; set; } = null!;
    public Usuario? ResponsavelUsuario { get; set; }
    public ICollection<Mensagem> Mensagens { get; set; } = new List<Mensagem>();
}

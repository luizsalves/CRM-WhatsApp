namespace WhatsCrm.Api.Entities;

public enum TipoCanal
{
    WHATSAPP,
    CHAT_API
}

/// <summary>
/// Origem de conversas de uma empresa. Toda conversa pertence a exatamente um canal.
/// A conta de WhatsApp e a configuração do canal de API são detalhes 1—1 de um canal.
/// </summary>
public class Canal
{
    public Guid Id { get; set; }
    public Guid EmpresaId { get; set; }
    public TipoCanal Tipo { get; set; }
    public string Nome { get; set; } = string.Empty;

    /// <summary>Identificador público e aleatório do canal. Aparece nos endereços de integração; não é segredo.</summary>
    public string Chave { get; set; } = string.Empty;

    public bool Ativo { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public Empresa Empresa { get; set; } = null!;
    public WhatsappConta? WhatsappConta { get; set; }
    public CanalChatApi? ChatApi { get; set; }
}

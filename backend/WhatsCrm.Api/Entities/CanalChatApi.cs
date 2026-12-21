namespace WhatsCrm.Api.Entities;

/// <summary>Detalhe de um canal do tipo CHAT_API: segredo de entrada e endereço de saída do integrador.</summary>
public class CanalChatApi
{
    public Guid CanalId { get; set; }

    /// <summary>SHA-256 (hexadecimal, minúsculo) do segredo de entrada. Usado para conferir a chamada.</summary>
    public string TokenHash { get; set; } = string.Empty;

    /// <summary>O segredo protegido (Data Protection), para remontar o endereço na tela de configurações.</summary>
    public string TokenProtegido { get; set; } = string.Empty;

    public DateTimeOffset TokenGeradoEm { get; set; }

    /// <summary>Endereço do integrador (protegido) para onde vão os eventos do atendente. Nulo enquanto não configurado.</summary>
    public string? UrlSaidaProtegida { get; set; }

    public Canal Canal { get; set; } = null!;
}

namespace WhatsCrm.Api.Extensions;

public class IntegracoesSettings
{
    public const string SectionName = "Integracoes";

    /// <summary>
    /// Endereço público do sistema (ex.: https://app.exemplo.com.br), usado para montar os endereços
    /// de integração exibidos na tela. Vazio: a API devolve só o caminho e o frontend completa com a origem atual.
    /// </summary>
    public string UrlPublicaBase { get; set; } = string.Empty;

    /// <summary>Aceita destinos http (sem TLS). Somente para desenvolvimento.</summary>
    public bool PermitirHttp { get; set; }

    /// <summary>Aceita destinos na rede interna (localhost, faixas privadas). Somente para desenvolvimento.</summary>
    public bool PermitirRedeInterna { get; set; }
}

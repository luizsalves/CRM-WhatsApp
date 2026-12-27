namespace WhatsCrm.Api.Interfaces;

/// <summary>Resposta HTTP para o sistema externo. A descrição só existe nos erros que ele pode corrigir.</summary>
public record ChatApiResposta(int Status, string? Descricao = null)
{
    public static readonly ChatApiResposta Aceito = new(StatusCodes.Status200OK);
    public static readonly ChatApiResposta NaoEncontrado = new(StatusCodes.Status404NotFound);

    public static ChatApiResposta Rejeitado(string descricao) => new(StatusCodes.Status400BadRequest, descricao);
    public static ChatApiResposta TenteDeNovo() => new(StatusCodes.Status503ServiceUnavailable, "Tente novamente em instantes.");
}

/// <summary>
/// Porta de entrada do canal de API. Não usa JWT: a empresa é a do canal identificado
/// pela chave e pelo segredo do endereço, nunca um campo do corpo.
/// </summary>
public interface IChatApiEntradaService
{
    Task<ChatApiResposta> ReceberAsync(string chave, string token, string corpoJson);

    /// <summary>Nulo quando o canal não existe, está inativo ou o segredo não confere; senão, se há atendente online.</summary>
    Task<bool?> ConsultarStatusAsync(string chave, string token);
}

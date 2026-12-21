namespace WhatsCrm.Api.Interfaces;

/// <summary>
/// Guarda e recupera os dados sensíveis de um canal de API (segredo de entrada e endereço de saída).
/// "Revelar" devolve nulo quando o valor não pode mais ser lido, por exemplo depois da perda das
/// chaves de proteção do servidor; nesse caso o administrador precisa informar o dado de novo.
/// </summary>
public interface ICanalChatApiProtecao
{
    string ProtegerToken(string token);
    string? RevelarToken(string? tokenProtegido);
    string ProtegerUrlSaida(string url);
    string? RevelarUrlSaida(string? urlProtegida);
}

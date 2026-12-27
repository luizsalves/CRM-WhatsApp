using WhatsCrm.Api.Interfaces;

namespace WhatsCrm.Api.Tests.TestUtils;

/// <summary>Proteção reversível e previsível. Qualquer valor sem o prefixo esperado conta como ilegível.</summary>
public class FakeCanalChatApiProtecao : ICanalChatApiProtecao
{
    public const string ValorIlegivel = "valor-gravado-com-chaves-perdidas";

    public string ProtegerToken(string token) => "t:" + token;

    public string? RevelarToken(string? tokenProtegido) =>
        tokenProtegido is not null && tokenProtegido.StartsWith("t:", StringComparison.Ordinal) ? tokenProtegido[2..] : null;

    public string ProtegerUrlSaida(string url) => "u:" + url;

    public string? RevelarUrlSaida(string? urlProtegida) =>
        urlProtegida is not null && urlProtegida.StartsWith("u:", StringComparison.Ordinal) ? urlProtegida[2..] : null;
}

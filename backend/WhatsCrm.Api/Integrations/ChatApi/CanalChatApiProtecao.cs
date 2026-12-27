using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using WhatsCrm.Api.Interfaces;

namespace WhatsCrm.Api.Integrations.ChatApi;

public class CanalChatApiProtecao : ICanalChatApiProtecao
{
    private readonly IDataProtector _token;
    private readonly IDataProtector _urlSaida;

    public CanalChatApiProtecao(IDataProtectionProvider provider)
    {
        _token = provider.CreateProtector("WhatsCrm.CanalChatApi.Token.v1");
        _urlSaida = provider.CreateProtector("WhatsCrm.CanalChatApi.UrlSaida.v1");
    }

    public string ProtegerToken(string token) => _token.Protect(token);

    public string? RevelarToken(string? tokenProtegido) => Revelar(_token, tokenProtegido);

    public string ProtegerUrlSaida(string url) => _urlSaida.Protect(url);

    public string? RevelarUrlSaida(string? urlProtegida) => Revelar(_urlSaida, urlProtegida);

    private static string? Revelar(IDataProtector protector, string? protegido)
    {
        if (string.IsNullOrEmpty(protegido))
        {
            return null;
        }

        try
        {
            return protector.Unprotect(protegido);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}

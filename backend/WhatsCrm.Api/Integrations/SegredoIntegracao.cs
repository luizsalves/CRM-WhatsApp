using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace WhatsCrm.Api.Integrations;

/// <summary>Geração e conferência dos identificadores e segredos usados nos endereços de integração.</summary>
public static class SegredoIntegracao
{
    private const string AlfabetoChave = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";

    public const int TamanhoChave = 12;
    public const int TamanhoMaximoToken = 100;

    /// <summary>Identificador público do canal (não é segredo).</summary>
    public static string GerarChave() => RandomNumberGenerator.GetString(AlfabetoChave, TamanhoChave);

    /// <summary>Segredo com 256 bits de entropia, seguro para uso em URL.</summary>
    public static string GerarToken() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

    /// <summary>SHA-256 do segredo, em hexadecimal minúsculo.</summary>
    public static string Hash(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>Confere o segredo apresentado contra o hash guardado, em tempo constante.</summary>
    public static bool Confere(string? tokenApresentado, string? hashEsperado)
    {
        // O hash do valor apresentado é sempre calculado, mesmo sem hash esperado,
        // para que o tempo de resposta não revele se o canal existe.
        var calculado = Encoding.ASCII.GetBytes(Hash(tokenApresentado ?? string.Empty));
        var esperado = Encoding.ASCII.GetBytes(hashEsperado ?? new string('0', 64));

        var iguais = CryptographicOperations.FixedTimeEquals(calculado, esperado);
        return iguais && !string.IsNullOrEmpty(tokenApresentado) && !string.IsNullOrEmpty(hashEsperado);
    }
}

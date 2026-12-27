namespace WhatsCrm.Api.Integrations;

/// <summary>
/// Os endereços públicos de integração carregam o segredo no próprio caminho
/// (/api/integracoes/{tipo}/{chave}/{segredo}). Antes de ir para um registro de erro,
/// o caminho passa por aqui para o segredo não ficar gravado em log.
/// </summary>
public static class CaminhoDeIntegracao
{
    public const string Prefixo = "/api/integracoes";

    private const int PartesAteAChave = 4;

    public static string OcultarSegredo(string? caminho)
    {
        if (string.IsNullOrEmpty(caminho) || !caminho.StartsWith(Prefixo + "/", StringComparison.OrdinalIgnoreCase))
        {
            return caminho ?? string.Empty;
        }

        var partes = caminho.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return partes.Length <= PartesAteAChave
            ? caminho
            : "/" + string.Join('/', partes.Take(PartesAteAChave)) + "/***";
    }
}

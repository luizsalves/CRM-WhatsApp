namespace WhatsCrm.Api.Extensions;

/// <summary>Limites das chamadas recebidas pelos endereços de integração.</summary>
public static class LimitesIntegracao
{
    /// <summary>Nome da política de limite aplicada por canal de API.</summary>
    public const string PoliticaCanalDeApi = "canal-de-api";

    /// <summary>Chamadas aceitas por minuto em cada canal de API.</summary>
    public const int ChamadasPorMinuto = 300;

    /// <summary>
    /// Teto por segundo somando todos os endereços de integração. Protege o banco e o restante do
    /// sistema de uma enxurrada de chamadas com chaves inventadas, que não cairiam no limite por canal.
    /// </summary>
    public const int ChamadasGlobaisPorSegundo = 100;
}

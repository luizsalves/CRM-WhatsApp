namespace WhatsCrm.Api.Interfaces;

/// <summary>Resultado de uma chamada de saída. Nunca carrega o corpo da resposta nem o endereço chamado.</summary>
public record ResultadoEntregaHttp(int? StatusHttp, string? Erro)
{
    public bool Sucesso => StatusHttp is >= 200 and <= 299;

    /// <summary>4xx: o destino recusou o evento e ele não deve ser reenviado.</summary>
    public bool RecusaDefinitiva => StatusHttp is >= 400 and <= 499;
}

public interface IIntegracaoHttpClient
{
    Task<ResultadoEntregaHttp> PostJsonAsync(string url, string corpoJson, CancellationToken cancellationToken);
}

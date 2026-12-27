using WhatsCrm.Api.Interfaces;

namespace WhatsCrm.Api.Tests.TestUtils;

/// <summary>Sistema externo de mentira: guarda o que recebeu e responde o que o teste mandar.</summary>
public class FakeIntegracaoHttpClient : IIntegracaoHttpClient
{
    private readonly object _trava = new();

    public List<(string Url, string Corpo)> Chamadas { get; } = new();

    public Func<string, string, ResultadoEntregaHttp> Responder { get; set; } = (_, _) => new ResultadoEntregaHttp(200, null);

    public Task<ResultadoEntregaHttp> PostJsonAsync(string url, string corpoJson, CancellationToken cancellationToken)
    {
        lock (_trava)
        {
            Chamadas.Add((url, corpoJson));
        }

        return Task.FromResult(Responder(url, corpoJson));
    }
}

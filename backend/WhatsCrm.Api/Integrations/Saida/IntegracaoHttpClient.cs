using System.Net.Http.Headers;
using System.Text;
using WhatsCrm.Api.Interfaces;

namespace WhatsCrm.Api.Integrations.Saida;

/// <summary>
/// Faz as chamadas de saída das integrações. O cliente nomeado é configurado para não seguir
/// redirecionamentos e para só conectar em endereços permitidos (ver ServiceCollectionExtensions).
/// </summary>
public class IntegracaoHttpClient : IIntegracaoHttpClient
{
    public const string NomeDoCliente = "integracoes-saida";

    /// <summary>Como o sistema se identifica para quem recebe as chamadas.</summary>
    public const string AgenteDeUsuario = "WhatsCRM-Integracoes/1.0";

    /// <summary>Tempo máximo de uma chamada, da conexão até o código de resposta.</summary>
    public static readonly TimeSpan TempoMaximo = TimeSpan.FromSeconds(10);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IDestinoExternoValidator _validator;

    public IntegracaoHttpClient(IHttpClientFactory httpClientFactory, IDestinoExternoValidator validator)
    {
        _httpClientFactory = httpClientFactory;
        _validator = validator;
    }

    public async Task<ResultadoEntregaHttp> PostJsonAsync(string url, string corpoJson, CancellationToken cancellationToken)
    {
        if (!_validator.UrlValida(url, out _))
        {
            return new ResultadoEntregaHttp(null, "Endereço de destino inválido ou não permitido.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(corpoJson, Encoding.UTF8)
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };

        try
        {
            var client = _httpClientFactory.CreateClient(NomeDoCliente);

            // Só o código de status interessa: o corpo da resposta não é lido nem guardado.
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            return new ResultadoEntregaHttp((int)response.StatusCode, null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new ResultadoEntregaHttp(null, "Tempo de resposta esgotado.");
        }
        catch (DestinoNaoPermitidoException)
        {
            return new ResultadoEntregaHttp(null, "O endereço de destino aponta para uma rede não permitida.");
        }
        catch (HttpRequestException ex) when (ex.InnerException is DestinoNaoPermitidoException)
        {
            return new ResultadoEntregaHttp(null, "O endereço de destino aponta para uma rede não permitida.");
        }
        catch (HttpRequestException)
        {
            return new ResultadoEntregaHttp(null, "Não foi possível conectar ao destino.");
        }
    }
}

/// <summary>O nome do destino resolveu para um endereço que o servidor não pode chamar.</summary>
public class DestinoNaoPermitidoException : Exception
{
    public DestinoNaoPermitidoException() : base("Destino não permitido.")
    {
    }
}

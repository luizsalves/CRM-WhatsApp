using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using WhatsCrm.Api.Extensions;
using WhatsCrm.Api.Interfaces;

namespace WhatsCrm.Api.Controllers;

/// <summary>
/// Canal de API: endereços públicos chamados pelo sistema externo de uma empresa.
/// Não usam JWT. A autorização é o segredo que faz parte do endereço, e a empresa é sempre
/// a do canal identificado por ele.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/integracoes/chat/{chave:maxlength(20)}/{token:maxlength(100)}")]
[EnableRateLimiting(LimitesIntegracao.PoliticaCanalDeApi)]
public class IntegracoesChatController : ControllerBase
{
    private const int TamanhoMaximoDoCorpo = 64 * 1024;
    private const string TextoSimples = "text/plain; charset=utf-8";

    private static readonly UTF8Encoding Utf8Estrito = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly IChatApiEntradaService _chatApiEntradaService;

    public IntegracoesChatController(IChatApiEntradaService chatApiEntradaService)
    {
        _chatApiEntradaService = chatApiEntradaService;
    }

    /// <summary>Recebe um evento do cliente no formato { sender, recipient, message }.</summary>
    [HttpPost]
    [RequestSizeLimit(TamanhoMaximoDoCorpo)]
    public async Task<IActionResult> Receber(string chave, string token, CancellationToken cancellationToken)
    {
        string? corpo;
        try
        {
            corpo = await LerCorpoAsync(cancellationToken);
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            corpo = null;
        }
        catch (DecoderFallbackException)
        {
            return Responder(StatusCodes.Status400BadRequest, "O corpo da requisição deve estar em UTF-8.");
        }

        if (corpo is null)
        {
            return Responder(StatusCodes.Status413PayloadTooLarge, "O corpo da requisição passa de 64 KB.");
        }

        var resposta = await _chatApiEntradaService.ReceberAsync(chave, token, corpo);

        return resposta.Status == StatusCodes.Status200OK
            ? Content("{\"result\":\"ok\"}", "application/json")
            : Responder(resposta.Status, resposta.Descricao);
    }

    /// <summary>Responde 1 quando há atendente online na empresa do canal e 0 quando não há.</summary>
    [HttpGet("status")]
    public async Task<IActionResult> Status(string chave, string token)
    {
        var online = await _chatApiEntradaService.ConsultarStatusAsync(chave, token);

        return online is null
            ? Responder(StatusCodes.Status404NotFound, null)
            : Content(online.Value ? "1" : "0", TextoSimples);
    }

    /// <summary>Lê o corpo até o limite. Devolve nulo quando ele é maior.</summary>
    private async Task<string?> LerCorpoAsync(CancellationToken cancellationToken)
    {
        if (Request.ContentLength > TamanhoMaximoDoCorpo)
        {
            return null;
        }

        using var memoria = new MemoryStream();
        var bloco = new byte[8192];
        int lidos;

        while ((lidos = await Request.Body.ReadAsync(bloco, cancellationToken)) > 0)
        {
            if (memoria.Length + lidos > TamanhoMaximoDoCorpo)
            {
                return null;
            }

            memoria.Write(bloco, 0, lidos);
        }

        var texto = Utf8Estrito.GetString(memoria.GetBuffer(), 0, (int)memoria.Length);
        return texto.Length > 0 && texto[0] == '\uFEFF' ? texto[1..] : texto;
    }

    /// <summary>
    /// Resposta em texto simples ou sem corpo. Não usa os resultados padrão do framework (NotFound, StatusCode),
    /// que acrescentariam um JSON de erro com dados internos da requisição.
    /// </summary>
    private static ContentResult Responder(int status, string? descricao) => string.IsNullOrEmpty(descricao)
        ? new ContentResult { StatusCode = status }
        : new ContentResult { StatusCode = status, Content = descricao, ContentType = TextoSimples };
}

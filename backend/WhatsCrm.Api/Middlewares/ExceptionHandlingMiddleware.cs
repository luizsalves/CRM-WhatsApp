using System.Text.Json;
using WhatsCrm.Api.Exceptions;
using WhatsCrm.Api.Integrations;

namespace WhatsCrm.Api.Middlewares;

/// <summary>
/// Traduz exceções de negócio em respostas HTTP conhecidas e evita vazar stack trace ao cliente.
/// </summary>
public class ExceptionHandlingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ExceptionHandlingMiddleware> _logger;

    public ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (Exception ex)
        {
            await HandleAsync(context, ex);
        }
    }

    private async Task HandleAsync(HttpContext context, Exception exception)
    {
        // Quem chamou desistiu no meio do caminho: não há para quem responder nem o que registrar.
        if (exception is OperationCanceledException && context.RequestAborted.IsCancellationRequested)
        {
            return;
        }

        var (status, message) = exception switch
        {
            UnauthorizedAppException => (StatusCodes.Status401Unauthorized, exception.Message),
            ForbiddenAppException => (StatusCodes.Status403Forbidden, exception.Message),
            ValidacaoAppException => (StatusCodes.Status400BadRequest, exception.Message),
            ConflictAppException => (StatusCodes.Status409Conflict, exception.Message),
            NotFoundAppException => (StatusCodes.Status404NotFound, exception.Message),
            WhatsAppApiException => (StatusCodes.Status502BadGateway, exception.Message),

            // Requisição que o servidor não conseguiu ler (corpo grande demais, conexão cortada, formato inválido).
            BadHttpRequestException requisicaoInvalida => (
                requisicaoInvalida.StatusCode,
                requisicaoInvalida.StatusCode == StatusCodes.Status413PayloadTooLarge
                    ? "O conteúdo enviado é grande demais."
                    : "A requisição não pôde ser lida."),

            _ => (StatusCodes.Status500InternalServerError, "Ocorreu um erro inesperado. Tente novamente mais tarde.")
        };

        if (status == StatusCodes.Status500InternalServerError)
        {
            // O caminho dos endereços de integração contém o segredo do canal: ele não vai para o log.
            _logger.LogError(exception, "Erro não tratado ao processar {Method} {Path}",
                context.Request.Method, CaminhoDeIntegracao.OcultarSegredo(context.Request.Path.Value));
        }

        if (context.Response.HasStarted)
        {
            return;
        }

        context.Response.ContentType = "application/json";
        context.Response.StatusCode = status;

        var payload = JsonSerializer.Serialize(new { mensagem = message });
        await context.Response.WriteAsync(payload);
    }
}

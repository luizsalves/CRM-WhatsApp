using WhatsCrm.Api.Interfaces;

namespace WhatsCrm.Api.Services;

/// <summary>
/// Processo em segundo plano da fila de entregas. Acorda assim que uma entrega é gravada
/// (sinal interno) ou, no máximo, a cada 5 segundos, para as novas tentativas e para o que
/// foi gravado por outra instância.
/// </summary>
public class EntregaIntegracaoWorker : BackgroundService
{
    private static readonly TimeSpan EsperaMaxima = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan IntervaloDaLimpeza = TimeSpan.FromHours(1);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IEntregaSinal _sinal;
    private readonly TimeProvider _tempo;
    private readonly ILogger<EntregaIntegracaoWorker> _logger;

    public EntregaIntegracaoWorker(
        IServiceScopeFactory scopeFactory,
        IEntregaSinal sinal,
        TimeProvider tempo,
        ILogger<EntregaIntegracaoWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _sinal = sinal;
        _tempo = tempo;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var proximaLimpeza = _tempo.GetUtcNow();

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var enviadas = await ProcessarAsync(stoppingToken);

                if (_tempo.GetUtcNow() >= proximaLimpeza)
                {
                    await LimparAsync(stoppingToken);
                    proximaLimpeza = _tempo.GetUtcNow() + IntervaloDaLimpeza;
                }

                // Se algo saiu, confere de novo na hora: o lote pode ter vindo cheio, e uma mensagem
                // entregue libera a seguinte da mesma conversa. Isso não vira laço sem pausa, porque
                // o que falha é reagendado para depois e o próximo ciclo volta vazio.
                if (enviadas == 0)
                {
                    await _sinal.AguardarAsync(EsperaMaxima, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // O banco pode estar fora do ar por instantes: registra e tenta de novo no próximo ciclo.
                _logger.LogError(ex, "Falha no processo de entregas das integrações.");

                try
                {
                    await Task.Delay(EsperaMaxima, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    private async Task<int> ProcessarAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var processor = scope.ServiceProvider.GetRequiredService<IEntregaIntegracaoProcessor>();
        return await processor.ProcessarLoteAsync(cancellationToken);
    }

    private async Task LimparAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var processor = scope.ServiceProvider.GetRequiredService<IEntregaIntegracaoProcessor>();

        var apagadas = await processor.LimparAntigasAsync(cancellationToken);
        if (apagadas > 0)
        {
            _logger.LogInformation("Limpeza da fila de entregas: {Quantidade} registros antigos apagados.", apagadas);
        }
    }
}

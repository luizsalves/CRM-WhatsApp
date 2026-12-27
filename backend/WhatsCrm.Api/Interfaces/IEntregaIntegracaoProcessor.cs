namespace WhatsCrm.Api.Interfaces;

/// <summary>Envia as chamadas pendentes da fila de entregas e registra o resultado de cada uma.</summary>
public interface IEntregaIntegracaoProcessor
{
    /// <summary>Processa um lote de entregas vencidas. Devolve quantas foram enviadas nesta rodada.</summary>
    Task<int> ProcessarLoteAsync(CancellationToken cancellationToken);

    /// <summary>Apaga as entregas finalizadas há mais de 30 dias. Devolve quantas foram apagadas.</summary>
    Task<int> LimparAntigasAsync(CancellationToken cancellationToken);
}

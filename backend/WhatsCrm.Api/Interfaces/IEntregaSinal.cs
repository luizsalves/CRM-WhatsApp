namespace WhatsCrm.Api.Interfaces;

/// <summary>Acorda o processo de entregas assim que uma entrega nova é gravada, sem esperar o próximo ciclo.</summary>
public interface IEntregaSinal
{
    void Sinalizar();
    Task AguardarAsync(TimeSpan tempoMaximo, CancellationToken cancellationToken);
}

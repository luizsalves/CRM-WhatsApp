using WhatsCrm.Api.Interfaces;

namespace WhatsCrm.Api.Services;

public class EntregaSinal : IEntregaSinal
{
    private readonly SemaphoreSlim _semaforo = new(0, 1);

    public void Sinalizar()
    {
        try
        {
            _semaforo.Release();
        }
        catch (SemaphoreFullException)
        {
            // Já existe um sinal pendente: o processo vai acordar de qualquer forma.
        }
    }

    public async Task AguardarAsync(TimeSpan tempoMaximo, CancellationToken cancellationToken)
    {
        await _semaforo.WaitAsync(tempoMaximo, cancellationToken);
    }
}

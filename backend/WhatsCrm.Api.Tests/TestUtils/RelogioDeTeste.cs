namespace WhatsCrm.Api.Tests.TestUtils;

/// <summary>Relógio controlado pelo teste, para conferir prazos de nova tentativa sem esperar de verdade.</summary>
public class RelogioDeTeste : TimeProvider
{
    private DateTimeOffset _agora;

    public RelogioDeTeste(DateTimeOffset? inicio = null)
    {
        _agora = inicio ?? new DateTimeOffset(2026, 1, 10, 12, 0, 0, TimeSpan.Zero);
    }

    public override DateTimeOffset GetUtcNow() => _agora;

    public void Avancar(TimeSpan tempo) => _agora += tempo;
}

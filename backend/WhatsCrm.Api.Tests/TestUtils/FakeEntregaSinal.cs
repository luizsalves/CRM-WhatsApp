using WhatsCrm.Api.Interfaces;

namespace WhatsCrm.Api.Tests.TestUtils;

public class FakeEntregaSinal : IEntregaSinal
{
    public int Sinais { get; private set; }

    public void Sinalizar() => Sinais++;

    public Task AguardarAsync(TimeSpan tempoMaximo, CancellationToken cancellationToken) => Task.CompletedTask;
}

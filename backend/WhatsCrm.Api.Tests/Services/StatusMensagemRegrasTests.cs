using WhatsCrm.Api.Entities;

namespace WhatsCrm.Api.Tests.Services;

public class StatusMensagemRegrasTests
{
    [Theory]
    [InlineData(StatusMensagem.ENVIANDO, StatusMensagem.ENVIADA)]
    [InlineData(StatusMensagem.ENVIANDO, StatusMensagem.ENTREGUE)]
    [InlineData(StatusMensagem.ENVIANDO, StatusMensagem.LIDA)]
    [InlineData(StatusMensagem.ENVIANDO, StatusMensagem.FALHOU)]
    [InlineData(StatusMensagem.ENVIADA, StatusMensagem.ENTREGUE)]
    [InlineData(StatusMensagem.ENVIADA, StatusMensagem.LIDA)]
    [InlineData(StatusMensagem.ENVIADA, StatusMensagem.FALHOU)]
    [InlineData(StatusMensagem.ENTREGUE, StatusMensagem.LIDA)]
    [InlineData(StatusMensagem.FALHOU, StatusMensagem.ENVIADA)]
    [InlineData(StatusMensagem.FALHOU, StatusMensagem.ENTREGUE)]
    [InlineData(StatusMensagem.FALHOU, StatusMensagem.LIDA)]
    public void StatusAndaParaAFrente(StatusMensagem atual, StatusMensagem novo)
    {
        Assert.True(StatusMensagemRegras.PodeAvancar(atual, novo));
    }

    [Theory]
    // nunca volta
    [InlineData(StatusMensagem.ENVIADA, StatusMensagem.ENVIANDO)]
    [InlineData(StatusMensagem.ENTREGUE, StatusMensagem.ENVIADA)]
    [InlineData(StatusMensagem.LIDA, StatusMensagem.ENTREGUE)]
    [InlineData(StatusMensagem.LIDA, StatusMensagem.ENVIADA)]
    [InlineData(StatusMensagem.FALHOU, StatusMensagem.ENVIANDO)]
    // falha não desfaz o que o cliente já recebeu ou leu
    [InlineData(StatusMensagem.ENTREGUE, StatusMensagem.FALHOU)]
    [InlineData(StatusMensagem.LIDA, StatusMensagem.FALHOU)]
    // repetir o mesmo status não é mudança
    [InlineData(StatusMensagem.ENVIADA, StatusMensagem.ENVIADA)]
    [InlineData(StatusMensagem.LIDA, StatusMensagem.LIDA)]
    [InlineData(StatusMensagem.FALHOU, StatusMensagem.FALHOU)]
    // mensagem recebida do cliente não tem status de envio
    [InlineData(StatusMensagem.RECEBIDA, StatusMensagem.LIDA)]
    [InlineData(StatusMensagem.RECEBIDA, StatusMensagem.FALHOU)]
    [InlineData(StatusMensagem.ENVIADA, StatusMensagem.RECEBIDA)]
    public void StatusNaoVoltaNemPulaParaOQueNaoFazSentido(StatusMensagem atual, StatusMensagem novo)
    {
        Assert.False(StatusMensagemRegras.PodeAvancar(atual, novo));
    }
}

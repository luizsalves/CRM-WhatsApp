using WhatsCrm.Api.Integrations;

namespace WhatsCrm.Api.Tests.Integrations;

public class CaminhoDeIntegracaoTests
{
    [Theory]
    [InlineData("/api/integracoes/chat/AbCdEf123456/segredo-muito-secreto", "/api/integracoes/chat/AbCdEf123456/***")]
    [InlineData("/api/integracoes/chat/AbCdEf123456/segredo-muito-secreto/status", "/api/integracoes/chat/AbCdEf123456/***")]
    [InlineData("/API/Integracoes/chat/AbCdEf123456/segredo", "/API/Integracoes/chat/AbCdEf123456/***")]
    [InlineData("/api/integracoes/bot/AbCdEf123456/segredo/qualquer/coisa", "/api/integracoes/bot/AbCdEf123456/***")]
    public void CaminhoComSegredo_TemOSegredoOcultado(string caminho, string esperado)
    {
        var resultado = CaminhoDeIntegracao.OcultarSegredo(caminho);

        Assert.Equal(esperado, resultado);
        Assert.DoesNotContain("segredo", resultado);
    }

    [Theory]
    [InlineData("/api/integracoes/chat/AbCdEf123456")]
    [InlineData("/api/integracoes/chat")]
    [InlineData("/api/conversas/7f3b0a52-0b0e-4a53-9a55-0d6f3c1c2a10/mensagens")]
    [InlineData("/api/canais")]
    [InlineData("/")]
    [InlineData("")]
    public void CaminhoSemSegredo_FicaComoEsta(string caminho)
    {
        Assert.Equal(caminho, CaminhoDeIntegracao.OcultarSegredo(caminho));
    }

    [Fact]
    public void CaminhoNulo_ViraTextoVazio()
    {
        Assert.Equal(string.Empty, CaminhoDeIntegracao.OcultarSegredo(null));
    }
}

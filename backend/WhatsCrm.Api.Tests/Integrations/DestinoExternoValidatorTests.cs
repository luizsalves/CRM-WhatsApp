using System.Net;
using Microsoft.Extensions.Options;
using WhatsCrm.Api.Extensions;
using WhatsCrm.Api.Integrations.Saida;

namespace WhatsCrm.Api.Tests.Integrations;

public class DestinoExternoValidatorTests
{
    private static DestinoExternoValidator Criar(bool permitirHttp = false, bool permitirRedeInterna = false) =>
        new(Options.Create(new IntegracoesSettings { PermitirHttp = permitirHttp, PermitirRedeInterna = permitirRedeInterna }));

    [Theory]
    [InlineData("https://integrador.exemplo.com/eventos")]
    [InlineData("https://integrador.exemplo.com:8443/eventos?origem=crm")]
    [InlineData("https://8.8.8.8/receber")]
    [InlineData("https://[2606:4700:4700::1111]/receber")]
    [InlineData("https://sistema.contabilidade.com.br/api/whatscrm")]
    public void EnderecoPublicoComHttps_EAceito(string url)
    {
        Assert.True(Criar().UrlValida(url, out var erro), erro);
        Assert.Equal(string.Empty, erro);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("integrador.exemplo.com/eventos")]
    [InlineData("/eventos")]
    [InlineData("ftp://integrador.exemplo.com/eventos")]
    [InlineData("file:///etc/passwd")]
    [InlineData("javascript:alert(1)")]
    [InlineData("http://integrador.exemplo.com/eventos")]
    [InlineData("https://usuario:senha@integrador.exemplo.com/eventos")]
    public void EnderecoMalFormadoOuSemHttps_ERecusado(string? url)
    {
        Assert.False(Criar().UrlValida(url, out var erro));
        Assert.NotEqual(string.Empty, erro);
    }

    [Theory]
    // nomes internos
    [InlineData("https://localhost/x")]
    [InlineData("https://LOCALHOST:5000/x")]
    [InlineData("https://postgres/x")]
    [InlineData("https://api:8080/x")]
    [InlineData("https://evolution/x")]
    [InlineData("https://servidor.local/x")]
    [InlineData("https://painel.internal/x")]
    [InlineData("https://app.localhost/x")]
    [InlineData("https://nas.lan/x")]
    [InlineData("https://intranet.empresa.intranet/x")]
    [InlineData("https://servidor.local./x")]
    // IPv4 reservado
    [InlineData("https://127.0.0.1/x")]
    [InlineData("https://127.1.2.3:8080/x")]
    [InlineData("https://10.0.0.5/x")]
    [InlineData("https://172.16.0.1/x")]
    [InlineData("https://172.31.255.254/x")]
    [InlineData("https://192.168.1.10/x")]
    [InlineData("https://169.254.169.254/latest/meta-data/")]
    [InlineData("https://100.64.0.1/x")]
    [InlineData("https://0.0.0.0/x")]
    [InlineData("https://224.0.0.1/x")]
    [InlineData("https://255.255.255.255/x")]
    // IPv4 escrito de outro jeito
    [InlineData("https://2130706433/x")]
    [InlineData("https://0x7f.0.0.1/x")]
    [InlineData("https://0177.0.0.1/x")]
    [InlineData("https://127.1/x")]
    // IPv6 reservado
    [InlineData("https://[::1]/x")]
    [InlineData("https://[::]/x")]
    [InlineData("https://[fe80::1]/x")]
    [InlineData("https://[fc00::1]/x")]
    [InlineData("https://[fd12:3456:789a::1]/x")]
    [InlineData("https://[ff02::1]/x")]
    [InlineData("https://[2001:db8::1]/x")]
    // IPv4 escondido dentro de IPv6
    [InlineData("https://[::ffff:127.0.0.1]/x")]
    [InlineData("https://[::ffff:10.0.0.1]/x")]
    [InlineData("https://[::ffff:169.254.169.254]/x")]
    [InlineData("https://[::127.0.0.1]/x")]
    [InlineData("https://[64:ff9b::7f00:1]/x")]
    [InlineData("https://[64:ff9b::a00:1]/x")]
    [InlineData("https://[64:ff9b:1::1]/x")]
    [InlineData("https://[2002:7f00:1::1]/x")]
    [InlineData("https://[2002:c0a8:101::1]/x")]
    [InlineData("https://[2001:0:4136:e378:8000:63bf:3fff:fdd2]/x")]
    public void EnderecoInternoOuLocal_ERecusado(string url)
    {
        Assert.False(Criar().UrlValida(url, out var erro), $"deveria recusar {url}");
        Assert.Contains("público", erro);
    }

    [Theory]
    [InlineData("172.15.255.255")]
    [InlineData("172.32.0.1")]
    [InlineData("100.63.255.255")]
    [InlineData("100.128.0.1")]
    [InlineData("169.253.1.1")]
    [InlineData("192.167.1.1")]
    [InlineData("198.17.255.255")]
    [InlineData("198.20.0.1")]
    [InlineData("223.255.255.254")]
    [InlineData("1.1.1.1")]
    [InlineData("200.160.2.3")]
    [InlineData("2606:4700:4700::1111")]
    [InlineData("2804:14c::1")]
    [InlineData("64:ff9b::808:808")]
    [InlineData("2002:808:808::1")]
    public void EnderecoVizinhoDeFaixaReservada_ContinuaPublico(string ip)
    {
        Assert.True(DestinoExternoValidator.EnderecoPublico(IPAddress.Parse(ip)), ip);
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("10.255.255.255")]
    [InlineData("172.20.10.1")]
    [InlineData("192.168.0.1")]
    [InlineData("169.254.169.254")]
    [InlineData("100.100.100.100")]
    [InlineData("192.0.0.8")]
    [InlineData("192.0.2.1")]
    [InlineData("198.18.0.1")]
    [InlineData("198.51.100.7")]
    [InlineData("203.0.113.9")]
    [InlineData("240.0.0.1")]
    [InlineData("::1")]
    [InlineData("::")]
    [InlineData("fe80::abcd")]
    [InlineData("fec0::1")]
    [InlineData("fd00::1")]
    [InlineData("ff05::2")]
    [InlineData("::ffff:192.168.1.1")]
    [InlineData("::10.0.0.1")]
    [InlineData("100::1")]
    [InlineData("2001:1::1")]
    public void EnderecoReservado_NuncaEPublico(string ip)
    {
        Assert.False(DestinoExternoValidator.EnderecoPublico(IPAddress.Parse(ip)), ip);
    }

    [Fact]
    public void NaConexao_OEnderecoResolvidoPeloDnsEConferidoDeNovo()
    {
        var validator = Criar();

        // É esta conferência que barra um nome público apontando para dentro da rede.
        Assert.False(validator.EnderecoPermitido(IPAddress.Parse("10.1.2.3")));
        Assert.False(validator.EnderecoPermitido(IPAddress.Loopback));
        Assert.False(validator.EnderecoPermitido(IPAddress.IPv6Loopback));
        Assert.True(validator.EnderecoPermitido(IPAddress.Parse("8.8.4.4")));
    }

    [Fact]
    public void EmDesenvolvimento_HttpERedeInternaPodemSerLiberados()
    {
        var validator = Criar(permitirHttp: true, permitirRedeInterna: true);

        Assert.True(validator.UrlValida("http://localhost:5999/eventos", out _));
        Assert.True(validator.UrlValida("http://192.168.0.10/eventos", out _));
        Assert.True(validator.EnderecoPermitido(IPAddress.Loopback));

        // Mesmo assim, só http e https, e sem usuário e senha no endereço.
        Assert.False(validator.UrlValida("ftp://localhost/eventos", out _));
        Assert.False(validator.UrlValida("http://usuario:senha@localhost/eventos", out _));
    }

    [Fact]
    public void LiberarHttp_NaoLiberaRedeInterna()
    {
        var validator = Criar(permitirHttp: true);

        Assert.True(validator.UrlValida("http://integrador.exemplo.com/eventos", out _));
        Assert.False(validator.UrlValida("http://localhost/eventos", out _));
        Assert.False(validator.UrlValida("http://10.0.0.1/eventos", out _));
    }

    [Fact]
    public void EnderecoGrandeDemais_ERecusado()
    {
        var url = "https://integrador.exemplo.com/" + new string('a', 2048);

        Assert.False(Criar().UrlValida(url, out var erro));
        Assert.Contains("2048", erro);
    }
}

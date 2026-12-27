using WhatsCrm.Api.Integrations;

namespace WhatsCrm.Api.Tests.Integrations;

public class SegredoIntegracaoTests
{
    [Fact]
    public void GerarChave_Tem12LetrasOuNumeros_ENaoSeRepete()
    {
        var chaves = Enumerable.Range(0, 200).Select(_ => SegredoIntegracao.GerarChave()).ToList();

        Assert.All(chaves, chave =>
        {
            Assert.Equal(SegredoIntegracao.TamanhoChave, chave.Length);
            Assert.All(chave, c => Assert.True(char.IsAsciiLetterOrDigit(c)));
        });
        Assert.Equal(chaves.Count, chaves.Distinct().Count());
    }

    [Fact]
    public void GerarToken_ELongoSeguroParaUrl_ENaoSeRepete()
    {
        var tokens = Enumerable.Range(0, 200).Select(_ => SegredoIntegracao.GerarToken()).ToList();

        Assert.All(tokens, token =>
        {
            Assert.Equal(43, token.Length); // 32 bytes em base64 para URL, sem preenchimento
            Assert.True(token.Length <= SegredoIntegracao.TamanhoMaximoToken);
            Assert.All(token, c => Assert.True(char.IsAsciiLetterOrDigit(c) || c is '-' or '_'));
        });
        Assert.Equal(tokens.Count, tokens.Distinct().Count());
    }

    [Fact]
    public void Hash_ESha256EmHexadecimalMinusculo()
    {
        // Vetor conhecido do SHA-256.
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", SegredoIntegracao.Hash("abc"));
    }

    [Fact]
    public void Confere_SoAceitaOSegredoExato()
    {
        var token = SegredoIntegracao.GerarToken();
        var hash = SegredoIntegracao.Hash(token);

        Assert.True(SegredoIntegracao.Confere(token, hash));

        Assert.False(SegredoIntegracao.Confere(token + "x", hash));
        Assert.False(SegredoIntegracao.Confere(token[..^1], hash));
        Assert.False(SegredoIntegracao.Confere(token.ToUpperInvariant(), hash));
        Assert.False(SegredoIntegracao.Confere(SegredoIntegracao.GerarToken(), hash));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Confere_SemSegredoApresentado_ERecusado(string? apresentado)
    {
        Assert.False(SegredoIntegracao.Confere(apresentado, SegredoIntegracao.Hash("qualquer")));

        // Nem contra o hash do texto vazio: segredo vazio nunca vale.
        Assert.False(SegredoIntegracao.Confere(apresentado, SegredoIntegracao.Hash(string.Empty)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Confere_SemHashGuardado_ERecusado(string? hashGuardado)
    {
        // Canal inexistente: não há hash para comparar, e nenhum valor apresentado pode passar.
        Assert.False(SegredoIntegracao.Confere("qualquer-coisa", hashGuardado));
        Assert.False(SegredoIntegracao.Confere(new string('0', 64), hashGuardado));
    }

    [Fact]
    public void Confere_ComHashGuardadoDeOutroTamanho_ERecusadoSemErro()
    {
        Assert.False(SegredoIntegracao.Confere("segredo", "abc"));
    }
}

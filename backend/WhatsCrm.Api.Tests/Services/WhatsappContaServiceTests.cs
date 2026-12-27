using Microsoft.AspNetCore.DataProtection;
using WhatsCrm.Api.Data;
using WhatsCrm.Api.DTOs;
using WhatsCrm.Api.Entities;
using WhatsCrm.Api.Exceptions;
using WhatsCrm.Api.Integrations;
using WhatsCrm.Api.Services;
using WhatsCrm.Api.Tests.TestUtils;

namespace WhatsCrm.Api.Tests.Services;

public class WhatsappContaServiceTests
{
    private static readonly IDataProtectionProvider Protecao = new EphemeralDataProtectionProvider();

    private static WhatsappContaService Criar(AppDbContext db, Guid empresaId) =>
        new(db, new FakeCurrentUserService { EmpresaId = empresaId, UsuarioId = Guid.NewGuid() }, Protecao);

    private static CreateWhatsappContaRequest Pedido(string phoneNumberId = "111222333", string numero = "+55 11 90000-0001", string token = "token-da-meta") => new()
    {
        PhoneNumberId = phoneNumberId,
        WabaId = "waba-1",
        NumeroExibicao = numero,
        AccessToken = token
    };

    [Fact]
    public async Task SalvarAsync_ContaNova_CriaTambemOCanalDeWhatsapp()
    {
        using var db = DbContextFactory.CreateInMemory();
        var empresaId = Guid.NewGuid();

        var resposta = await Criar(db, empresaId).SalvarAsync(Pedido());

        var conta = db.WhatsappContas.Single();
        var canal = db.Canais.Single();

        Assert.Equal(canal.Id, resposta.CanalId);
        Assert.Equal(canal.Id, conta.CanalId);
        Assert.Equal(empresaId, canal.EmpresaId);
        Assert.Equal(empresaId, conta.EmpresaId);
        Assert.Equal(TipoCanal.WHATSAPP, canal.Tipo);
        Assert.Equal("+55 11 90000-0001", canal.Nome);
        Assert.True(canal.Ativo);
        Assert.Equal(SegredoIntegracao.TamanhoChave, canal.Chave.Length);

        // O token da Meta não fica legível no banco.
        Assert.NotEqual("token-da-meta", conta.AccessTokenCriptografado);
        Assert.DoesNotContain("token-da-meta", conta.AccessTokenCriptografado);
    }

    [Fact]
    public async Task SalvarAsync_MesmoNumeroDeNovo_AtualizaSemCriarOutroCanal()
    {
        using var db = DbContextFactory.CreateInMemory();
        var empresaId = Guid.NewGuid();
        var service = Criar(db, empresaId);
        var primeira = await service.SalvarAsync(Pedido(numero: "+55 11 90000-0001"));

        var segunda = await service.SalvarAsync(Pedido(numero: "+55 11 95555-0002", token: "token-novo"));

        Assert.Equal(primeira.Id, segunda.Id);
        Assert.Equal(primeira.CanalId, segunda.CanalId);
        Assert.Single(db.WhatsappContas);
        Assert.Single(db.Canais);

        // O canal ainda tinha o nome padrão (o número antigo), então acompanha o número novo.
        Assert.Equal("+55 11 95555-0002", db.Canais.Single().Nome);

        var resolvida = await service.ResolverPorPhoneNumberIdAsync("111222333");
        Assert.Equal("token-novo", resolvida!.Value.AccessToken);
    }

    [Fact]
    public async Task SalvarAsync_CanalComNomeEscolhidoPeloUsuario_MantemONome()
    {
        using var db = DbContextFactory.CreateInMemory();
        var empresaId = Guid.NewGuid();
        var service = Criar(db, empresaId);
        await service.SalvarAsync(Pedido(numero: "+55 11 90000-0001"));
        db.Canais.Single().Nome = "WhatsApp do escritório";
        await db.SaveChangesAsync();

        await service.SalvarAsync(Pedido(numero: "+55 11 95555-0002"));

        Assert.Equal("WhatsApp do escritório", db.Canais.Single().Nome);
        Assert.Equal("+55 11 95555-0002", db.WhatsappContas.Single().NumeroExibicao);
    }

    [Fact]
    public async Task DesativarAsync_DesativaContaECanal_ESalvarDeNovoReativaOsDois()
    {
        using var db = DbContextFactory.CreateInMemory();
        var empresaId = Guid.NewGuid();
        var service = Criar(db, empresaId);
        var resposta = await service.SalvarAsync(Pedido());

        await service.DesativarAsync(resposta.Id);

        Assert.False(db.WhatsappContas.Single().Ativo);
        Assert.False(db.Canais.Single().Ativo);
        Assert.Null(await service.ObterDaEmpresaAtualAsync());
        Assert.Null(await service.ResolverPorPhoneNumberIdAsync("111222333"));

        var reativada = await service.SalvarAsync(Pedido());

        Assert.Equal(resposta.Id, reativada.Id);
        Assert.True(db.WhatsappContas.Single().Ativo);
        Assert.True(db.Canais.Single().Ativo);
        Assert.Single(db.Canais);
    }

    [Fact]
    public async Task SalvarAsync_NumeroJaConectadoEmOutraEmpresa_ERecusado()
    {
        using var db = DbContextFactory.CreateInMemory();
        await Criar(db, Guid.NewGuid()).SalvarAsync(Pedido());

        await Assert.ThrowsAsync<ConflictAppException>(() => Criar(db, Guid.NewGuid()).SalvarAsync(Pedido()));

        Assert.Single(db.WhatsappContas);
        Assert.Single(db.Canais);
    }

    [Fact]
    public async Task DesativarAsync_ContaDeOutraEmpresa_NaoEncontraENaoAltera()
    {
        using var db = DbContextFactory.CreateInMemory();
        var resposta = await Criar(db, Guid.NewGuid()).SalvarAsync(Pedido());

        await Assert.ThrowsAsync<NotFoundAppException>(() => Criar(db, Guid.NewGuid()).DesativarAsync(resposta.Id));

        Assert.True(db.WhatsappContas.Single().Ativo);
        Assert.True(db.Canais.Single().Ativo);
    }

    [Fact]
    public async Task ObterDaEmpresaAtualAsync_NaoMostraContaDeOutraEmpresa()
    {
        using var db = DbContextFactory.CreateInMemory();
        var empresaA = Guid.NewGuid();
        await Criar(db, empresaA).SalvarAsync(Pedido());

        Assert.NotNull(await Criar(db, empresaA).ObterDaEmpresaAtualAsync());
        Assert.Null(await Criar(db, Guid.NewGuid()).ObterDaEmpresaAtualAsync());
    }
}

using Microsoft.Extensions.Options;
using WhatsCrm.Api.Data;
using WhatsCrm.Api.DTOs;
using WhatsCrm.Api.Entities;
using WhatsCrm.Api.Exceptions;
using WhatsCrm.Api.Extensions;
using WhatsCrm.Api.Integrations;
using WhatsCrm.Api.Integrations.Saida;
using WhatsCrm.Api.Services;
using WhatsCrm.Api.Tests.TestUtils;

namespace WhatsCrm.Api.Tests.Services;

public class CanalServiceTests
{
    private static CanalService CriarService(AppDbContext db, Guid empresaId, string role = "ADMINISTRADOR", IntegracoesSettings? settings = null)
    {
        var opcoes = Options.Create(settings ?? new IntegracoesSettings());

        return new CanalService(
            db,
            new FakeCurrentUserService { EmpresaId = empresaId, UsuarioId = Guid.NewGuid(), Role = role },
            new FakeCanalChatApiProtecao(),
            new DestinoExternoValidator(opcoes),
            opcoes);
    }

    private static ChatApiEntradaService CriarEntrada(AppDbContext db)
    {
        var hub = new FakeHubContext();
        return new ChatApiEntradaService(db, new MensagemEntradaService(db, hub), new PresencaService(), hub);
    }

    private static (string Chave, string Token) PartesDoEndereco(string urlEntrada)
    {
        var partes = urlEntrada.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return (partes[^2], partes[^1]);
    }

    // ---------------------------------------------------------------- criar

    [Fact]
    public async Task Criar_DevolveOsEnderecosEGuardaSoOHashDoSegredo()
    {
        using var db = DbContextFactory.CreateInMemory();
        var empresaId = Guid.NewGuid();
        var service = CriarService(db, empresaId);

        var canal = await service.CriarChatApiAsync(new CriarCanalChatApiRequest { Nome = "  Site  " });

        Assert.Equal("Site", canal.Nome);
        Assert.Equal(TipoCanal.CHAT_API, canal.Tipo);
        Assert.True(canal.Ativo);
        Assert.False(canal.PodeEnviar);
        Assert.NotNull(canal.ChatApi);
        Assert.True(canal.ChatApi.EnderecosVisiveis);
        Assert.False(canal.ChatApi.UrlSaidaConfigurada);
        Assert.StartsWith("/api/integracoes/chat/", canal.ChatApi.UrlEntrada);
        Assert.Equal(canal.ChatApi.UrlEntrada + "/status", canal.ChatApi.UrlStatus);

        var (chave, token) = PartesDoEndereco(canal.ChatApi.UrlEntrada!);
        var gravado = db.Canais.Single();
        Assert.Equal(empresaId, gravado.EmpresaId);
        Assert.Equal(chave, gravado.Chave);
        Assert.Equal(SegredoIntegracao.TamanhoChave, chave.Length);
        Assert.True(token.Length >= 40);

        var detalhe = db.CanaisChatApi.Single();
        Assert.Equal(SegredoIntegracao.Hash(token), detalhe.TokenHash);
        Assert.NotEqual(token, detalhe.TokenHash);
    }

    [Fact]
    public async Task Criar_ComEnderecoPublicoConfigurado_DevolveAUrlCompleta()
    {
        using var db = DbContextFactory.CreateInMemory();
        var service = CriarService(db, Guid.NewGuid(), settings: new IntegracoesSettings { UrlPublicaBase = "https://app.exemplo.com.br/" });

        var canal = await service.CriarChatApiAsync(new CriarCanalChatApiRequest { Nome = "Site" });

        Assert.StartsWith("https://app.exemplo.com.br/api/integracoes/chat/", canal.ChatApi!.UrlEntrada);
    }

    [Fact]
    public async Task Criar_OEnderecoGeradoRealmenteRecebeEventos()
    {
        using var db = DbContextFactory.CreateInMemory();
        var empresaId = Guid.NewGuid();
        var canal = await CriarService(db, empresaId).CriarChatApiAsync(new CriarCanalChatApiRequest { Nome = "Site" });
        var (chave, token) = PartesDoEndereco(canal.ChatApi!.UrlEntrada!);

        var resposta = await CriarEntrada(db).ReceberAsync(chave, token,
            """{ "sender": { "id": "v" }, "message": { "type": "text", "text": "Oi" } }""");

        Assert.Equal(200, resposta.Status);
        Assert.Equal(empresaId, db.Mensagens.Single().EmpresaId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Criar_SemNome_ERecusado(string nome)
    {
        using var db = DbContextFactory.CreateInMemory();
        var service = CriarService(db, Guid.NewGuid());

        await Assert.ThrowsAsync<ValidacaoAppException>(() => service.CriarChatApiAsync(new CriarCanalChatApiRequest { Nome = nome }));
        Assert.Empty(db.Canais);
    }

    [Theory]
    [InlineData("http://localhost/eventos")]
    [InlineData("https://localhost/eventos")]
    [InlineData("https://127.0.0.1/eventos")]
    [InlineData("http://10.0.0.5/eventos")]
    [InlineData("https://10.0.0.5/eventos")]
    [InlineData("https://192.168.1.10/eventos")]
    [InlineData("https://169.254.169.254/latest/meta-data")]
    [InlineData("https://postgres/eventos")]
    [InlineData("https://api/eventos")]
    [InlineData("http://integrador.exemplo.com/eventos")]
    [InlineData("ftp://integrador.exemplo.com/eventos")]
    [InlineData("https://usuario:senha@integrador.exemplo.com/eventos")]
    [InlineData("não é um endereço")]
    public async Task Criar_ComEnderecoDeSaidaNaoPermitido_ERecusado(string urlSaida)
    {
        using var db = DbContextFactory.CreateInMemory();
        var service = CriarService(db, Guid.NewGuid());

        var erro = await Assert.ThrowsAsync<ValidacaoAppException>(() =>
            service.CriarChatApiAsync(new CriarCanalChatApiRequest { Nome = "Site", UrlSaida = urlSaida }));

        Assert.False(string.IsNullOrWhiteSpace(erro.Message));
        Assert.Empty(db.Canais);
    }

    [Fact]
    public async Task Criar_ComEnderecoDeSaidaPublico_PassaAPoderEnviar()
    {
        using var db = DbContextFactory.CreateInMemory();
        var service = CriarService(db, Guid.NewGuid());

        var canal = await service.CriarChatApiAsync(new CriarCanalChatApiRequest
        {
            Nome = "Site",
            UrlSaida = " https://integrador.exemplo.com/eventos?chave=abc "
        });

        Assert.True(canal.PodeEnviar);
        Assert.True(canal.ChatApi!.UrlSaidaConfigurada);
        Assert.Equal("https://integrador.exemplo.com/eventos?chave=abc", canal.ChatApi.UrlSaida);

        // No banco o endereço não fica em texto puro.
        Assert.NotEqual("https://integrador.exemplo.com/eventos?chave=abc", db.CanaisChatApi.Single().UrlSaidaProtegida);
    }

    // ---------------------------------------------------------------- permissões

    [Theory]
    [InlineData("ATENDENTE")]
    [InlineData("PROFISSIONAL")]
    [InlineData("")]
    public async Task QuemNaoEGestor_NaoConfiguraCanaisNemVeSegredos(string role)
    {
        using var db = DbContextFactory.CreateInMemory();
        var empresaId = Guid.NewGuid();
        var canal = Semente.CanalChatApi(db, empresaId);
        await db.SaveChangesAsync();
        var service = CriarService(db, empresaId, role);

        await Assert.ThrowsAsync<ForbiddenAppException>(() => service.CriarChatApiAsync(new CriarCanalChatApiRequest { Nome = "Outro" }));
        await Assert.ThrowsAsync<ForbiddenAppException>(() => service.AtualizarAsync(canal.Id, new AtualizarCanalRequest { Nome = "Novo", Ativo = false }));
        await Assert.ThrowsAsync<ForbiddenAppException>(() => service.GerarNovoTokenAsync(canal.Id));
        await Assert.ThrowsAsync<ForbiddenAppException>(() => service.ListarEntregasAsync(canal.Id, 1, 20));

        // Ver a lista e o detalhe pode; os endereços com segredo não vêm.
        var detalhe = await service.ObterAsync(canal.Id);
        Assert.Equal("Site", detalhe.Nome);
        Assert.False(detalhe.ChatApi!.EnderecosVisiveis);
        Assert.Null(detalhe.ChatApi.UrlEntrada);
        Assert.Null(detalhe.ChatApi.UrlStatus);
        Assert.Null(detalhe.ChatApi.UrlSaida);
        Assert.Null(detalhe.ChatApi.SegredoGeradoEm);
        Assert.True(detalhe.ChatApi.UrlSaidaConfigurada);

        Assert.Single(await service.ListarAsync());

        // Nada mudou.
        Assert.Equal("Site", db.Canais.Single().Nome);
        Assert.True(db.Canais.Single().Ativo);
        Assert.Equal(SegredoIntegracao.Hash(Semente.TokenPadrao), db.CanaisChatApi.Single().TokenHash);
    }

    [Theory]
    [InlineData("ADMINISTRADOR")]
    [InlineData("GESTOR")]
    public async Task Gestor_VeOsEnderecosNoDetalhe_MasAListaNuncaTrazSegredo(string role)
    {
        using var db = DbContextFactory.CreateInMemory();
        var empresaId = Guid.NewGuid();
        var canal = Semente.CanalChatApi(db, empresaId);
        await db.SaveChangesAsync();
        var service = CriarService(db, empresaId, role);

        var detalhe = await service.ObterAsync(canal.Id);
        Assert.True(detalhe.ChatApi!.EnderecosVisiveis);
        Assert.EndsWith($"/{canal.Chave}/{Semente.TokenPadrao}", detalhe.ChatApi.UrlEntrada);
        Assert.Equal(Semente.UrlSaidaPadrao, detalhe.ChatApi.UrlSaida);

        var daLista = Assert.Single(await service.ListarAsync());
        Assert.False(daLista.ChatApi!.EnderecosVisiveis);
        Assert.Null(daLista.ChatApi.UrlEntrada);
        Assert.Null(daLista.ChatApi.UrlSaida);
    }

    // ---------------------------------------------------------------- trocar o segredo

    [Fact]
    public async Task GerarNovoToken_InvalidaOSegredoAnteriorNaHora()
    {
        using var db = DbContextFactory.CreateInMemory();
        var empresaId = Guid.NewGuid();
        var service = CriarService(db, empresaId);
        var criado = await service.CriarChatApiAsync(new CriarCanalChatApiRequest { Nome = "Site" });
        var (chave, tokenAntigo) = PartesDoEndereco(criado.ChatApi!.UrlEntrada!);

        var atualizado = await service.GerarNovoTokenAsync(criado.Id);
        var (chaveDepois, tokenNovo) = PartesDoEndereco(atualizado.ChatApi!.UrlEntrada!);

        Assert.Equal(chave, chaveDepois);
        Assert.NotEqual(tokenAntigo, tokenNovo);

        const string evento = """{ "sender": { "id": "v" }, "message": { "type": "text", "text": "Oi" } }""";
        var entrada = CriarEntrada(db);
        Assert.Equal(404, (await entrada.ReceberAsync(chave, tokenAntigo, evento)).Status);
        Assert.Equal(200, (await entrada.ReceberAsync(chave, tokenNovo, evento)).Status);
    }

    [Fact]
    public async Task GerarNovoToken_EmCanalDeWhatsapp_NaoExiste()
    {
        using var db = DbContextFactory.CreateInMemory();
        var empresaId = Guid.NewGuid();
        var whatsapp = Semente.CanalWhatsapp(db, empresaId);
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<NotFoundAppException>(() => CriarService(db, empresaId).GerarNovoTokenAsync(whatsapp.Id));
    }

    // ---------------------------------------------------------------- atualizar

    [Fact]
    public async Task Atualizar_CanalDeApi_AlteraNomeSituacaoEEnderecoDeSaida()
    {
        using var db = DbContextFactory.CreateInMemory();
        var empresaId = Guid.NewGuid();
        var canal = Semente.CanalChatApi(db, empresaId, urlSaida: null);
        await db.SaveChangesAsync();
        var service = CriarService(db, empresaId);

        var comEndereco = await service.AtualizarAsync(canal.Id, new AtualizarCanalRequest
        {
            Nome = "Site novo",
            Ativo = true,
            UrlSaida = "https://integrador.exemplo.com/novo"
        });

        Assert.Equal("Site novo", comEndereco.Nome);
        Assert.True(comEndereco.PodeEnviar);
        Assert.Equal("https://integrador.exemplo.com/novo", comEndereco.ChatApi!.UrlSaida);

        // Endereço vazio remove o destino; desativar tira o canal do ar.
        var semEndereco = await service.AtualizarAsync(canal.Id, new AtualizarCanalRequest { Nome = "Site novo", Ativo = false, UrlSaida = "" });

        Assert.False(semEndereco.Ativo);
        Assert.False(semEndereco.PodeEnviar);
        Assert.False(semEndereco.ChatApi!.UrlSaidaConfigurada);
        Assert.Null(db.CanaisChatApi.Single().UrlSaidaProtegida);
    }

    [Fact]
    public async Task Atualizar_ComEnderecoInterno_NaoAlteraOCanal()
    {
        using var db = DbContextFactory.CreateInMemory();
        var empresaId = Guid.NewGuid();
        var canal = Semente.CanalChatApi(db, empresaId);
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<ValidacaoAppException>(() => CriarService(db, empresaId).AtualizarAsync(canal.Id,
            new AtualizarCanalRequest { Nome = "Renomeado", Ativo = true, UrlSaida = "https://postgres:5432/" }));

        Assert.Equal("Site", canal.Nome);
        Assert.Equal("u:" + Semente.UrlSaidaPadrao, canal.ChatApi!.UrlSaidaProtegida);
    }

    [Fact]
    public async Task Atualizar_CanalDeWhatsapp_DesativaAContaJunto()
    {
        using var db = DbContextFactory.CreateInMemory();
        var empresaId = Guid.NewGuid();
        var canal = Semente.CanalWhatsapp(db, empresaId);
        await db.SaveChangesAsync();
        var service = CriarService(db, empresaId);

        var desativado = await service.AtualizarAsync(canal.Id, new AtualizarCanalRequest { Nome = "Atendimento", Ativo = false });

        Assert.Equal("Atendimento", desativado.Nome);
        Assert.False(desativado.Ativo);
        Assert.False(desativado.PodeEnviar);
        Assert.False(db.WhatsappContas.Single().Ativo);

        var reativado = await service.AtualizarAsync(canal.Id, new AtualizarCanalRequest { Nome = "Atendimento", Ativo = true });

        Assert.True(reativado.PodeEnviar);
        Assert.True(db.WhatsappContas.Single().Ativo);
    }

    [Fact]
    public async Task Atualizar_CanalDeWhatsapp_NaoAceitaEnderecoDeSistemaExterno()
    {
        using var db = DbContextFactory.CreateInMemory();
        var empresaId = Guid.NewGuid();
        var canal = Semente.CanalWhatsapp(db, empresaId);
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<ValidacaoAppException>(() => CriarService(db, empresaId).AtualizarAsync(canal.Id,
            new AtualizarCanalRequest { Nome = "Atendimento", Ativo = true, UrlSaida = "https://integrador.exemplo.com/x" }));
    }

    // ---------------------------------------------------------------- dados ilegíveis (chaves de proteção perdidas)

    [Fact]
    public async Task Obter_ComSegredoOuEnderecoIlegivel_AvisaEmVezDeFalhar()
    {
        using var db = DbContextFactory.CreateInMemory();
        var empresaId = Guid.NewGuid();
        var canal = Semente.CanalChatApi(db, empresaId);
        canal.ChatApi!.TokenProtegido = FakeCanalChatApiProtecao.ValorIlegivel;
        canal.ChatApi.UrlSaidaProtegida = FakeCanalChatApiProtecao.ValorIlegivel;
        await db.SaveChangesAsync();

        var detalhe = await CriarService(db, empresaId).ObterAsync(canal.Id);

        Assert.True(detalhe.ChatApi!.SegredoIlegivel);
        Assert.Null(detalhe.ChatApi.UrlEntrada);
        Assert.True(detalhe.ChatApi.UrlSaidaIlegivel);
        Assert.Null(detalhe.ChatApi.UrlSaida);
    }

    // ---------------------------------------------------------------- isolamento entre empresas

    [Fact]
    public async Task CanalDeOutraEmpresa_NaoApareceNemPodeSerAlterado()
    {
        using var db = DbContextFactory.CreateInMemory();
        var empresaA = Guid.NewGuid();
        var empresaB = Guid.NewGuid();
        var canalA = Semente.CanalChatApi(db, empresaA, nome: "Canal da A");
        var canalB = Semente.CanalChatApi(db, empresaB, token: "segredo-b", nome: "Canal da B");
        var conversaA = Semente.Conversa(db, canalA, Semente.Contato(db, empresaA));
        Semente.Entrega(db, conversaA, DateTimeOffset.UtcNow);
        await db.SaveChangesAsync();

        var daEmpresaB = CriarService(db, empresaB);

        var lista = await daEmpresaB.ListarAsync();
        Assert.Equal(canalB.Id, Assert.Single(lista).Id);

        await Assert.ThrowsAsync<NotFoundAppException>(() => daEmpresaB.ObterAsync(canalA.Id));
        await Assert.ThrowsAsync<NotFoundAppException>(() => daEmpresaB.AtualizarAsync(canalA.Id, new AtualizarCanalRequest { Nome = "Invadido", Ativo = false }));
        await Assert.ThrowsAsync<NotFoundAppException>(() => daEmpresaB.GerarNovoTokenAsync(canalA.Id));
        await Assert.ThrowsAsync<NotFoundAppException>(() => daEmpresaB.ListarEntregasAsync(canalA.Id, 1, 20));

        Assert.Equal("Canal da A", canalA.Nome);
        Assert.True(canalA.Ativo);
        Assert.Equal(SegredoIntegracao.Hash(Semente.TokenPadrao), canalA.ChatApi!.TokenHash);
    }

    // ---------------------------------------------------------------- entregas

    [Fact]
    public async Task ListarEntregas_TrazSoAsDoCanal_DaMaisNovaParaAMaisAntiga()
    {
        using var db = DbContextFactory.CreateInMemory();
        var empresaId = Guid.NewGuid();
        var canal = Semente.CanalChatApi(db, empresaId);
        var outroCanal = Semente.CanalChatApi(db, empresaId, nome: "Aplicativo");
        var contato = Semente.Contato(db, empresaId);
        var conversa = Semente.Conversa(db, canal, contato);
        var conversaDoOutro = Semente.Conversa(db, outroCanal, contato);
        var agora = DateTimeOffset.UtcNow;

        var primeira = Semente.Entrega(db, conversa, agora);
        primeira.Status = StatusIntegracaoEntrega.FALHOU;
        primeira.UltimoStatusHttp = 500;
        primeira.Tentativas = 4;
        primeira.FinalizadaEm = agora;
        await db.SaveChangesAsync();

        Semente.Entrega(db, conversa, agora, evento: "seen");
        Semente.Entrega(db, conversaDoOutro, agora);
        await db.SaveChangesAsync();

        var pagina = await CriarService(db, empresaId).ListarEntregasAsync(canal.Id, 1, 20);

        Assert.Equal(2, pagina.Total);
        Assert.Equal(new[] { "seen", "text" }, pagina.Itens.Select(e => e.Evento));
        Assert.NotNull(pagina.Itens[0].ProximaTentativaEm);

        var falha = pagina.Itens[1];
        Assert.Equal(StatusIntegracaoEntrega.FALHOU, falha.Status);
        Assert.Equal(500, falha.UltimoStatusHttp);
        Assert.Equal(4, falha.Tentativas);
        Assert.Null(falha.ProximaTentativaEm);
    }
}

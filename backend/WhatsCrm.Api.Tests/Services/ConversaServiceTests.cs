using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using WhatsCrm.Api.Data;
using WhatsCrm.Api.DTOs;
using WhatsCrm.Api.Entities;
using WhatsCrm.Api.Exceptions;
using WhatsCrm.Api.Services;
using WhatsCrm.Api.Tests.TestUtils;

namespace WhatsCrm.Api.Tests.Services;

public class ConversaServiceTests
{
    private sealed class Cenario : IDisposable
    {
        private readonly IDataProtectionProvider _protecao = new EphemeralDataProtectionProvider();

        public AppDbContext Db { get; } = DbContextFactory.CreateInMemory();
        public FakeHubContext Hub { get; } = new();
        public FakeEntregaSinal Sinal { get; } = new();
        public FakeWhatsAppCloudApiClient Whatsapp { get; } = new();
        public Guid EmpresaId { get; } = Guid.NewGuid();
        public Usuario Atendente { get; private set; } = null!;

        public static async Task<Cenario> CriarAsync()
        {
            var cenario = new Cenario();
            cenario.Atendente = Semente.Usuario(cenario.Db, cenario.EmpresaId, numero: 3, nome: "Ana Souza", role: RoleUsuario.ATENDENTE);
            await cenario.Db.SaveChangesAsync();
            return cenario;
        }

        public FakeCurrentUserService UsuarioAtual(Guid? empresaId = null, Guid? usuarioId = null) => new()
        {
            EmpresaId = empresaId ?? EmpresaId,
            UsuarioId = usuarioId ?? Atendente.Id,
            Role = "ATENDENTE"
        };

        public WhatsappContaService ContasDeWhatsapp(FakeCurrentUserService? usuario = null) =>
            new(Db, usuario ?? UsuarioAtual(), _protecao);

        public ConversaService Service(FakeCurrentUserService? usuario = null)
        {
            usuario ??= UsuarioAtual();
            return new ConversaService(Db, usuario, ContasDeWhatsapp(usuario), Whatsapp, Hub, Sinal);
        }

        public async Task<Conversa> ConversaDeCanalDeApiAsync(string? urlSaida = Semente.UrlSaidaPadrao, bool canalAtivo = true,
            string? providerChatId = "cliente-no-integrador", int naoLidas = 0)
        {
            var canal = Semente.CanalChatApi(Db, EmpresaId, urlSaida: urlSaida, ativo: canalAtivo);
            var conversa = Semente.Conversa(Db, canal, Semente.Contato(Db, EmpresaId, telefone: null), providerChatId, naoLidas);
            await Db.SaveChangesAsync();
            return conversa;
        }

        /// <summary>Conecta um número pelo serviço real (que também cria o canal) e abre uma conversa nele.</summary>
        public async Task<Conversa> ConversaDeWhatsappAsync(string? telefoneDoContato = "+5511988887777")
        {
            var conta = await ContasDeWhatsapp().SalvarAsync(new CreateWhatsappContaRequest
            {
                PhoneNumberId = "111222333",
                WabaId = "waba-1",
                NumeroExibicao = "+55 11 90000-0001",
                AccessToken = "token-da-meta"
            });

            var canal = Db.Canais.Single(c => c.Id == conta.CanalId);
            var conversa = Semente.Conversa(Db, canal, Semente.Contato(Db, EmpresaId, telefone: telefoneDoContato), providerChatId: null);
            await Db.SaveChangesAsync();
            return conversa;
        }

        public IEnumerable<string> AvisosEmTempoReal => Hub.FakeClients.Grupo.Chamadas.Select(c => c.Method);

        public void Dispose() => Db.Dispose();
    }

    // ---------------------------------------------------------------- resposta em canal de API

    [Fact]
    public async Task Enviar_EmCanalDeApi_GravaAMensagemEAEntregaJuntas()
    {
        using var c = await Cenario.CriarAsync();
        var conversa = await c.ConversaDeCanalDeApiAsync();
        var previaAntes = conversa.UltimaMensagemTexto;

        var resposta = await c.Service().EnviarMensagemAsync(conversa.Id, new EnviarMensagemRequest { Texto = "Bom dia! Já te envio a guia." });

        Assert.Equal(StatusMensagem.ENVIANDO, resposta.Status);
        Assert.Equal(c.Atendente.Id, resposta.EnviadaPorUsuarioId);

        var mensagem = Assert.Single(c.Db.Mensagens);
        Assert.Equal(DirecaoMensagem.SAIDA, mensagem.Direcao);
        Assert.Equal(StatusMensagem.ENVIANDO, mensagem.Status);
        Assert.Equal(c.EmpresaId, mensagem.EmpresaId);

        var entrega = Assert.Single(c.Db.IntegracaoEntregas);
        Assert.Equal(TipoIntegracaoEntrega.CHAT_API, entrega.Tipo);
        Assert.Equal(StatusIntegracaoEntrega.PENDENTE, entrega.Status);
        Assert.Equal(c.EmpresaId, entrega.EmpresaId);
        Assert.Equal(conversa.CanalId, entrega.CanalId);
        Assert.Equal(conversa.Id, entrega.ConversaId);
        Assert.Equal(mensagem.Id, entrega.MensagemId);
        Assert.Equal("text", entrega.Evento);
        Assert.Equal(0, entrega.Tentativas);

        // A prévia da conversa só muda quando o envio for confirmado.
        Assert.Equal(previaAntes, conversa.UltimaMensagemTexto);

        Assert.Equal(1, c.Sinal.Sinais);
        Assert.Contains("novaMensagem", c.AvisosEmTempoReal);
        Assert.Empty(c.Whatsapp.Envios);
    }

    [Fact]
    public async Task Enviar_EmCanalDeApi_MontaOEventoNoFormatoDoProtocolo()
    {
        using var c = await Cenario.CriarAsync();
        var conversa = await c.ConversaDeCanalDeApiAsync();

        var resposta = await c.Service().EnviarMensagemAsync(conversa.Id, new EnviarMensagemRequest { Texto = "Olá, João! Segue \"a guia\" <ok>" });

        var corpo = c.Db.IntegracaoEntregas.Single().Corpo;
        using var json = JsonDocument.Parse(corpo);
        var raiz = json.RootElement;

        Assert.Equal("3", raiz.GetProperty("sender").GetProperty("id").GetString());
        Assert.Equal("Ana Souza", raiz.GetProperty("sender").GetProperty("name").GetString());
        Assert.Equal(c.Atendente.Email, raiz.GetProperty("sender").GetProperty("email").GetString());
        Assert.Equal("cliente-no-integrador", raiz.GetProperty("recipient").GetProperty("id").GetString());

        var message = raiz.GetProperty("message");
        Assert.Equal("text", message.GetProperty("type").GetString());
        Assert.Equal(resposta.Id.ToString(), message.GetProperty("id").GetString());
        Assert.Equal("Olá, João! Segue \"a guia\" <ok>", message.GetProperty("text").GetString());
        Assert.InRange(message.GetProperty("date").GetInt64(),
            DateTimeOffset.UtcNow.AddMinutes(-1).ToUnixTimeSeconds(), DateTimeOffset.UtcNow.AddMinutes(1).ToUnixTimeSeconds());

        // Nada interno vaza para o sistema externo: nem ids de empresa, nem de usuário.
        Assert.DoesNotContain(c.EmpresaId.ToString(), corpo);
        Assert.DoesNotContain(c.Atendente.Id.ToString(), corpo);
        Assert.Contains("Olá, João", corpo);
    }

    [Fact]
    public async Task Enviar_EmCanalSemEnderecoDeSaida_ERecusadoSemCriarMensagem()
    {
        using var c = await Cenario.CriarAsync();
        var conversa = await c.ConversaDeCanalDeApiAsync(urlSaida: null);

        var erro = await Assert.ThrowsAsync<ConflictAppException>(() =>
            c.Service().EnviarMensagemAsync(conversa.Id, new EnviarMensagemRequest { Texto = "Oi" }));

        Assert.Contains("endereço do sistema externo", erro.Message);
        Assert.Empty(c.Db.Mensagens);
        Assert.Empty(c.Db.IntegracaoEntregas);
        Assert.Equal(0, c.Sinal.Sinais);
    }

    [Fact]
    public async Task Enviar_EmCanalDesativado_ERecusadoSemCriarMensagem()
    {
        using var c = await Cenario.CriarAsync();
        var conversa = await c.ConversaDeCanalDeApiAsync(canalAtivo: false);

        await Assert.ThrowsAsync<ConflictAppException>(() =>
            c.Service().EnviarMensagemAsync(conversa.Id, new EnviarMensagemRequest { Texto = "Oi" }));

        Assert.Empty(c.Db.Mensagens);
        Assert.Empty(c.Db.IntegracaoEntregas);
    }

    [Fact]
    public async Task Enviar_EmConversaSemIdDoClienteNoIntegrador_ERecusado()
    {
        using var c = await Cenario.CriarAsync();
        var conversa = await c.ConversaDeCanalDeApiAsync(providerChatId: null);

        await Assert.ThrowsAsync<ConflictAppException>(() =>
            c.Service().EnviarMensagemAsync(conversa.Id, new EnviarMensagemRequest { Texto = "Oi" }));

        Assert.Empty(c.Db.Mensagens);
    }

    [Fact]
    public async Task Enviar_EmConversaDeOutraEmpresa_NaoEncontraAConversa()
    {
        using var c = await Cenario.CriarAsync();
        var conversa = await c.ConversaDeCanalDeApiAsync();

        var outraEmpresa = Guid.NewGuid();
        var intruso = Semente.Usuario(c.Db, outraEmpresa);
        await c.Db.SaveChangesAsync();
        var serviceDoIntruso = c.Service(c.UsuarioAtual(outraEmpresa, intruso.Id));

        await Assert.ThrowsAsync<NotFoundAppException>(() =>
            serviceDoIntruso.EnviarMensagemAsync(conversa.Id, new EnviarMensagemRequest { Texto = "Oi" }));
        await Assert.ThrowsAsync<NotFoundAppException>(() => serviceDoIntruso.ObterPorIdAsync(conversa.Id));
        await Assert.ThrowsAsync<NotFoundAppException>(() => serviceDoIntruso.ListarMensagensAsync(conversa.Id, 1, 50));
        Assert.Empty((await serviceDoIntruso.ListarAsync(null, 1, 20)).Itens);

        Assert.Empty(c.Db.Mensagens);
        Assert.Empty(c.Db.IntegracaoEntregas);
    }

    // ---------------------------------------------------------------- aviso de leitura (seen)

    [Fact]
    public async Task AbrirConversaComNaoLidas_ZeraAsNaoLidasEAvisaOSistemaExterno()
    {
        using var c = await Cenario.CriarAsync();
        var conversa = await c.ConversaDeCanalDeApiAsync(naoLidas: 2);
        var agora = DateTimeOffset.UtcNow;
        Semente.Mensagem(c.Db, conversa, DirecaoMensagem.ENTRADA, providerMessageId: "m-1", criadaEm: agora.AddMinutes(-3));
        Semente.Mensagem(c.Db, conversa, DirecaoMensagem.ENTRADA, providerMessageId: "m-2", criadaEm: agora.AddMinutes(-2));
        Semente.Mensagem(c.Db, conversa, DirecaoMensagem.ENTRADA, providerMessageId: null, criadaEm: agora.AddMinutes(-1));
        await c.Db.SaveChangesAsync();

        var pagina = await c.Service().ListarMensagensAsync(conversa.Id, 1, 50);

        Assert.Equal(3, pagina.Total);
        Assert.Equal(0, conversa.QuantidadeNaoLidas);

        var entrega = Assert.Single(c.Db.IntegracaoEntregas);
        Assert.Equal("seen", entrega.Evento);
        Assert.Null(entrega.MensagemId);
        Assert.Equal(conversa.Id, entrega.ConversaId);
        Assert.Equal(conversa.CanalId, entrega.CanalId);

        using var json = JsonDocument.Parse(entrega.Corpo);
        Assert.Equal("seen", json.RootElement.GetProperty("message").GetProperty("type").GetString());
        // A última mensagem do cliente que tem id é a "m-2".
        Assert.Equal("m-2", json.RootElement.GetProperty("message").GetProperty("id").GetString());
        Assert.Equal("cliente-no-integrador", json.RootElement.GetProperty("recipient").GetProperty("id").GetString());
        Assert.Equal("3", json.RootElement.GetProperty("sender").GetProperty("id").GetString());

        Assert.Equal(1, c.Sinal.Sinais);

        // Abrir de novo, sem novidades, não avisa outra vez.
        await c.Service().ListarMensagensAsync(conversa.Id, 1, 50);
        Assert.Single(c.Db.IntegracaoEntregas);
    }

    [Fact]
    public async Task AbrirConversa_SemEnderecoDeSaida_SoZeraAsNaoLidas()
    {
        using var c = await Cenario.CriarAsync();
        var conversa = await c.ConversaDeCanalDeApiAsync(urlSaida: null, naoLidas: 1);
        Semente.Mensagem(c.Db, conversa, DirecaoMensagem.ENTRADA, providerMessageId: "m-1");
        await c.Db.SaveChangesAsync();

        await c.Service().ListarMensagensAsync(conversa.Id, 1, 50);

        Assert.Equal(0, conversa.QuantidadeNaoLidas);
        Assert.Empty(c.Db.IntegracaoEntregas);
        Assert.Equal(0, c.Sinal.Sinais);
    }

    [Fact]
    public async Task AbrirConversaDeWhatsapp_NaoGeraEntrega()
    {
        using var c = await Cenario.CriarAsync();
        var conversa = await c.ConversaDeWhatsappAsync();
        conversa.QuantidadeNaoLidas = 4;
        Semente.Mensagem(c.Db, conversa, DirecaoMensagem.ENTRADA, providerMessageId: "wamid.1");
        await c.Db.SaveChangesAsync();

        await c.Service().ListarMensagensAsync(conversa.Id, 1, 50);

        Assert.Equal(0, conversa.QuantidadeNaoLidas);
        Assert.Empty(c.Db.IntegracaoEntregas);
    }

    // ---------------------------------------------------------------- resposta pelo WhatsApp

    [Fact]
    public async Task Enviar_PeloWhatsapp_EnviaNaHoraERegistraQuemEnviou()
    {
        using var c = await Cenario.CriarAsync();
        var conversa = await c.ConversaDeWhatsappAsync();

        var resposta = await c.Service().EnviarMensagemAsync(conversa.Id, new EnviarMensagemRequest { Texto = "Bom dia!" });

        Assert.Equal(StatusMensagem.ENVIADA, resposta.Status);
        Assert.Equal(c.Atendente.Id, resposta.EnviadaPorUsuarioId);
        Assert.NotNull(resposta.EnviadaEm);

        var envio = Assert.Single(c.Whatsapp.Envios);
        Assert.Equal("111222333", envio.PhoneNumberId);
        Assert.Equal("token-da-meta", envio.AccessToken);
        Assert.Equal("5511988887777", envio.TelefoneDestino);

        Assert.StartsWith("wamid.ENVIADA", c.Db.Mensagens.Single().ProviderMessageId);
        Assert.Equal("Bom dia!", conversa.UltimaMensagemTexto);
        Assert.Empty(c.Db.IntegracaoEntregas);
    }

    [Fact]
    public async Task Enviar_PeloWhatsapp_ComFalhaNaMeta_MarcaAMensagemComoFalha()
    {
        using var c = await Cenario.CriarAsync();
        var conversa = await c.ConversaDeWhatsappAsync();
        var previaAntes = conversa.UltimaMensagemTexto;
        c.Whatsapp.Falhar = true;

        await Assert.ThrowsAsync<WhatsAppApiException>(() =>
            c.Service().EnviarMensagemAsync(conversa.Id, new EnviarMensagemRequest { Texto = "Bom dia!" }));

        Assert.Equal(StatusMensagem.FALHOU, c.Db.Mensagens.Single().Status);
        Assert.Equal(previaAntes, conversa.UltimaMensagemTexto);
    }

    [Fact]
    public async Task Enviar_PeloWhatsapp_ComNumeroDesconectado_ERecusado()
    {
        using var c = await Cenario.CriarAsync();
        var conversa = await c.ConversaDeWhatsappAsync();
        await c.ContasDeWhatsapp().DesativarAsync(c.Db.WhatsappContas.Single().Id);

        await Assert.ThrowsAsync<ConflictAppException>(() =>
            c.Service().EnviarMensagemAsync(conversa.Id, new EnviarMensagemRequest { Texto = "Bom dia!" }));

        Assert.Empty(c.Db.Mensagens);
        Assert.Empty(c.Whatsapp.Envios);
    }

    [Fact]
    public async Task Enviar_PeloWhatsapp_TextoLongo_NaoEstouraAPreviaDaConversa()
    {
        using var c = await Cenario.CriarAsync();
        var conversa = await c.ConversaDeWhatsappAsync();
        var texto = new string('a', 1000);

        await c.Service().EnviarMensagemAsync(conversa.Id, new EnviarMensagemRequest { Texto = texto });

        Assert.Equal(ConversaMapper.TamanhoMaximoPrevia, conversa.UltimaMensagemTexto!.Length);
        Assert.Equal(texto, c.Db.Mensagens.Single().Texto);
    }

    // ---------------------------------------------------------------- dados do canal na conversa

    [Fact]
    public async Task Listar_TrazOCanalDeCadaConversaESePodeResponder()
    {
        using var c = await Cenario.CriarAsync();
        var comSaida = await c.ConversaDeCanalDeApiAsync();
        var semSaida = await c.ConversaDeCanalDeApiAsync(urlSaida: null);
        var deWhatsapp = await c.ConversaDeWhatsappAsync();

        var itens = (await c.Service().ListarAsync(null, 1, 20)).Itens.ToDictionary(i => i.Id);

        Assert.Equal(3, itens.Count);
        Assert.Equal(TipoCanal.CHAT_API, itens[comSaida.Id].Canal.Tipo);
        Assert.Equal("Site", itens[comSaida.Id].Canal.Nome);
        Assert.True(itens[comSaida.Id].Canal.PodeEnviar);
        Assert.False(itens[semSaida.Id].Canal.PodeEnviar);
        Assert.Equal(TipoCanal.WHATSAPP, itens[deWhatsapp.Id].Canal.Tipo);
        Assert.True(itens[deWhatsapp.Id].Canal.PodeEnviar);
        Assert.Null(itens[comSaida.Id].Contato.Telefone);
    }

    // ---------------------------------------------------------------- responsável

    [Fact]
    public async Task AtualizarResponsavel_SoAceitaUsuarioAtivoDaMesmaEmpresa()
    {
        using var c = await Cenario.CriarAsync();
        var conversa = await c.ConversaDeCanalDeApiAsync();
        var colega = Semente.Usuario(c.Db, c.EmpresaId, numero: 4, nome: "Bruno");
        var inativo = Semente.Usuario(c.Db, c.EmpresaId, numero: 5, nome: "Carla", ativo: false);
        var deOutraEmpresa = Semente.Usuario(c.Db, Guid.NewGuid(), numero: 1, nome: "Intruso");
        await c.Db.SaveChangesAsync();
        var service = c.Service();

        await Assert.ThrowsAsync<NotFoundAppException>(() =>
            service.AtualizarResponsavelAsync(conversa.Id, new AtualizarResponsavelRequest { ResponsavelUsuarioId = deOutraEmpresa.Id }));
        await Assert.ThrowsAsync<NotFoundAppException>(() =>
            service.AtualizarResponsavelAsync(conversa.Id, new AtualizarResponsavelRequest { ResponsavelUsuarioId = inativo.Id }));
        await Assert.ThrowsAsync<NotFoundAppException>(() =>
            service.AtualizarResponsavelAsync(conversa.Id, new AtualizarResponsavelRequest { ResponsavelUsuarioId = Guid.NewGuid() }));
        Assert.Null(conversa.ResponsavelUsuarioId);

        var atribuida = await service.AtualizarResponsavelAsync(conversa.Id, new AtualizarResponsavelRequest { ResponsavelUsuarioId = colega.Id });
        Assert.Equal(colega.Id, atribuida.ResponsavelUsuarioId);

        var semResponsavel = await service.AtualizarResponsavelAsync(conversa.Id, new AtualizarResponsavelRequest { ResponsavelUsuarioId = null });
        Assert.Null(semResponsavel.ResponsavelUsuarioId);
    }
}

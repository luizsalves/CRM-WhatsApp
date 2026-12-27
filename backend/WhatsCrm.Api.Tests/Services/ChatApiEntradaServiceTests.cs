using Microsoft.EntityFrameworkCore;
using WhatsCrm.Api.Data;
using WhatsCrm.Api.Entities;
using WhatsCrm.Api.Interfaces;
using WhatsCrm.Api.Services;
using WhatsCrm.Api.Tests.TestUtils;

namespace WhatsCrm.Api.Tests.Services;

public class ChatApiEntradaServiceTests
{
    private sealed class Cenario : IDisposable
    {
        public AppDbContext Db { get; } = DbContextFactory.CreateInMemory();
        public FakeHubContext Hub { get; } = new();
        public PresencaService Presenca { get; } = new();
        public Guid EmpresaId { get; } = Guid.NewGuid();
        public Canal Canal { get; private set; } = null!;
        public ChatApiEntradaService Service { get; }

        public Cenario()
        {
            Service = new ChatApiEntradaService(Db, new MensagemEntradaService(Db, Hub), Presenca, Hub);
        }

        public static async Task<Cenario> CriarAsync(bool canalAtivo = true)
        {
            var cenario = new Cenario();
            cenario.Canal = Semente.CanalChatApi(cenario.Db, cenario.EmpresaId, ativo: canalAtivo);
            await cenario.Db.SaveChangesAsync();
            return cenario;
        }

        public Task<ChatApiResposta> EnviarAsync(string corpoJson, Canal? canal = null, string token = Semente.TokenPadrao) =>
            Service.ReceberAsync((canal ?? Canal).Chave, token, corpoJson);

        public IEnumerable<string> AvisosEmTempoReal => Hub.FakeClients.Grupo.Chamadas.Select(c => c.Method);

        public void Dispose() => Db.Dispose();
    }

    private static string Texto(string senderId = "visitante-1", string? mensagemId = "m-1", string texto = "Bom dia", string extrasDoSender = "")
    {
        var campoId = mensagemId is null ? string.Empty : $", \"id\": \"{mensagemId}\"";

        return $$"""
        {
          "sender": { "id": "{{senderId}}"{{extrasDoSender}} },
          "message": { "type": "text"{{campoId}}, "text": "{{texto}}" }
        }
        """;
    }

    // ---------------------------------------------------------------- mensagem de texto

    [Fact]
    public async Task Texto_DeClienteNovo_CriaContatoIdentidadeConversaEMensagem()
    {
        using var c = await Cenario.CriarAsync();

        var resposta = await c.EnviarAsync(Texto(extrasDoSender: ", \"name\": \"Maria Lima\", \"email\": \"maria@exemplo.com\""));

        Assert.Equal(200, resposta.Status);

        var contato = Assert.Single(c.Db.Contatos);
        Assert.Equal(c.EmpresaId, contato.EmpresaId);
        Assert.Equal("Maria Lima", contato.Nome);
        Assert.Equal("maria@exemplo.com", contato.Email);
        Assert.Null(contato.Telefone);

        var identidade = Assert.Single(c.Db.ContatoIdentidades);
        Assert.Equal("visitante-1", identidade.IdExterno);
        Assert.Equal(c.Canal.Id, identidade.CanalId);
        Assert.Equal(contato.Id, identidade.ContatoId);

        var conversa = Assert.Single(c.Db.Conversas);
        Assert.Equal(c.Canal.Id, conversa.CanalId);
        Assert.Equal(StatusConversa.ABERTA, conversa.Status);
        Assert.Equal(1, conversa.QuantidadeNaoLidas);
        Assert.Equal("Bom dia", conversa.UltimaMensagemTexto);
        Assert.Equal("visitante-1", conversa.ProviderChatId);

        var mensagem = Assert.Single(c.Db.Mensagens);
        Assert.Equal(DirecaoMensagem.ENTRADA, mensagem.Direcao);
        Assert.Equal(TipoMensagem.TEXTO, mensagem.Tipo);
        Assert.Equal(StatusMensagem.RECEBIDA, mensagem.Status);
        Assert.Equal("m-1", mensagem.ProviderMessageId);
        Assert.Equal("Bom dia", mensagem.Texto);

        var evento = Assert.Single(c.Db.WebhookEventos);
        Assert.StartsWith($"capi:{c.Canal.Chave}:", evento.ProviderEventId);
        Assert.Equal(c.EmpresaId, evento.EmpresaId);

        Assert.Contains("novaMensagem", c.AvisosEmTempoReal);
    }

    [Fact]
    public async Task Texto_RepetidoComOMesmoId_NaoDuplicaAMensagem()
    {
        using var c = await Cenario.CriarAsync();

        var primeira = await c.EnviarAsync(Texto());
        var repetida = await c.EnviarAsync(Texto());

        Assert.Equal(200, primeira.Status);
        Assert.Equal(200, repetida.Status);
        Assert.Single(c.Db.Mensagens);
        Assert.Equal(1, c.Db.Conversas.Single().QuantidadeNaoLidas);
    }

    [Fact]
    public async Task Texto_ComOMesmoIdEmOutroCanal_EProcessadoNormalmente()
    {
        using var c = await Cenario.CriarAsync();
        var outroCanal = Semente.CanalChatApi(c.Db, c.EmpresaId, nome: "Aplicativo");
        await c.Db.SaveChangesAsync();

        await c.EnviarAsync(Texto());
        await c.EnviarAsync(Texto(), outroCanal);

        Assert.Equal(2, c.Db.Mensagens.Count());
        Assert.Equal(2, c.Db.Conversas.Count());
    }

    [Fact]
    public async Task Texto_SemId_NaoEConsideradoRepeticao()
    {
        using var c = await Cenario.CriarAsync();

        await c.EnviarAsync(Texto(mensagemId: null));
        await c.EnviarAsync(Texto(mensagemId: null));

        Assert.Equal(2, c.Db.Mensagens.Count());
        Assert.Equal(2, c.Db.Conversas.Single().QuantidadeNaoLidas);
    }

    [Fact]
    public async Task Texto_DoMesmoCliente_ReaproveitaContatoEConversa()
    {
        using var c = await Cenario.CriarAsync();

        await c.EnviarAsync(Texto(mensagemId: "m-1", texto: "Oi"));
        await c.EnviarAsync(Texto(mensagemId: "m-2", texto: "Tudo bem?"));

        Assert.Single(c.Db.Contatos);
        Assert.Single(c.Db.ContatoIdentidades);
        var conversa = Assert.Single(c.Db.Conversas);
        Assert.Equal(2, conversa.QuantidadeNaoLidas);
        Assert.Equal("Tudo bem?", conversa.UltimaMensagemTexto);
    }

    [Fact]
    public async Task Texto_EmConversaResolvida_ReabreAMesmaConversa()
    {
        using var c = await Cenario.CriarAsync();
        await c.EnviarAsync(Texto(mensagemId: "m-1"));

        var conversa = c.Db.Conversas.Single();
        conversa.Status = StatusConversa.RESOLVIDA;
        await c.Db.SaveChangesAsync();

        await c.EnviarAsync(Texto(mensagemId: "m-2"));

        Assert.Equal(StatusConversa.ABERTA, Assert.Single(c.Db.Conversas).Status);
    }

    [Fact]
    public async Task Texto_VazioOuGrandeDemais_ERecusado()
    {
        using var c = await Cenario.CriarAsync();

        var vazio = await c.EnviarAsync(Texto(texto: "   "));
        var grande = await c.EnviarAsync(Texto(texto: new string('a', 4097)));

        Assert.Equal(400, vazio.Status);
        Assert.Equal(400, grande.Status);
        Assert.False(string.IsNullOrEmpty(vazio.Descricao));
        Assert.Empty(c.Db.Mensagens);
        Assert.Empty(c.Db.Contatos);
    }

    // ---------------------------------------------------------------- contato

    [Fact]
    public async Task Contato_SemNome_RecebeNomeProvisorioComOInicioDoId()
    {
        using var c = await Cenario.CriarAsync();

        await c.EnviarAsync(Texto(senderId: "abc123456789"));

        Assert.Equal("Cliente abc123", c.Db.Contatos.Single().Nome);
    }

    [Fact]
    public async Task Contato_ComTelefoneDeContatoExistente_UsaOContatoExistente()
    {
        using var c = await Cenario.CriarAsync();
        var existente = Semente.Contato(c.Db, c.EmpresaId, nome: "Maria (cadastro)", telefone: "+5511988887777");
        await c.Db.SaveChangesAsync();

        await c.EnviarAsync(Texto(extrasDoSender: ", \"name\": \"Mari\", \"phone\": \"+55 (11) 98888-7777\""));

        var contato = Assert.Single(c.Db.Contatos);
        Assert.Equal(existente.Id, contato.Id);
        Assert.Equal("Maria (cadastro)", contato.Nome);
        Assert.Equal(existente.Id, c.Db.ContatoIdentidades.Single().ContatoId);
        Assert.Equal(existente.Id, c.Db.Conversas.Single().ContatoId);
    }

    [Theory]
    [InlineData("11988887777")]      // nacional, sem código do país
    [InlineData("telefone")]
    [InlineData("+55 11 98")]        // curto demais
    [InlineData("0055119888877")]
    public async Task Contato_ComTelefoneInvalido_ECriadoSemTelefone(string telefone)
    {
        using var c = await Cenario.CriarAsync();

        var resposta = await c.EnviarAsync(Texto(extrasDoSender: $", \"phone\": \"{telefone}\""));

        Assert.Equal(200, resposta.Status);
        Assert.Null(c.Db.Contatos.Single().Telefone);
    }

    [Fact]
    public async Task Contato_ComTelefoneNumericoNoJson_ENormalizado()
    {
        using var c = await Cenario.CriarAsync();

        await c.EnviarAsync("""{ "sender": { "id": 42, "phone": 5511988887777 }, "message": { "type": "text", "id": 7, "text": "Oi" } }""");

        Assert.Equal("+5511988887777", c.Db.Contatos.Single().Telefone);
        Assert.Equal("42", c.Db.ContatoIdentidades.Single().IdExterno);
        Assert.Equal("7", c.Db.Mensagens.Single().ProviderMessageId);
    }

    [Fact]
    public async Task Contato_DadosInformadosDepois_SoPreenchemCamposVazios()
    {
        using var c = await Cenario.CriarAsync();
        await c.EnviarAsync(Texto(mensagemId: "m-1"));

        // O nome provisório é trocado pelo nome informado; e-mail e telefone vazios são preenchidos.
        await c.EnviarAsync(Texto(mensagemId: "m-2",
            extrasDoSender: ", \"name\": \"Maria Lima\", \"email\": \"maria@exemplo.com\", \"phone\": \"+5511988887777\""));

        var contato = c.Db.Contatos.Single();
        Assert.Equal("Maria Lima", contato.Nome);
        Assert.Equal("maria@exemplo.com", contato.Email);
        Assert.Equal("+5511988887777", contato.Telefone);

        // Depois de alguém editar no sistema, o que vem do integrador não sobrescreve.
        contato.Nome = "Maria Lima (cliente desde 2020)";
        await c.Db.SaveChangesAsync();

        await c.EnviarAsync(Texto(mensagemId: "m-3",
            extrasDoSender: ", \"name\": \"Outro Nome\", \"email\": \"outro@exemplo.com\", \"phone\": \"+5511977776666\""));

        contato = c.Db.Contatos.Single();
        Assert.Equal("Maria Lima (cliente desde 2020)", contato.Nome);
        Assert.Equal("maria@exemplo.com", contato.Email);
        Assert.Equal("+5511988887777", contato.Telefone);
    }

    [Fact]
    public async Task Contato_TelefoneJaUsadoPorOutroContato_NaoEAtribuidoAoSegundo()
    {
        using var c = await Cenario.CriarAsync();
        await c.EnviarAsync(Texto(senderId: "visitante-1", mensagemId: "m-1"));
        Semente.Contato(c.Db, c.EmpresaId, nome: "Dono do telefone", telefone: "+5511988887777");
        await c.Db.SaveChangesAsync();

        await c.EnviarAsync(Texto(senderId: "visitante-1", mensagemId: "m-2", extrasDoSender: ", \"phone\": \"+5511988887777\""));

        var doVisitante = c.Db.Contatos.Single(x => x.Nome != "Dono do telefone");
        Assert.Null(doVisitante.Telefone);
        Assert.Equal(2, c.Db.Contatos.Count());
    }

    // ---------------------------------------------------------------- arquivos, localização e opções

    [Theory]
    [InlineData("photo", TipoMensagem.IMAGEM, "[imagem] guia.pdf")]
    [InlineData("sticker", TipoMensagem.IMAGEM, "[imagem] guia.pdf")]
    [InlineData("video", TipoMensagem.VIDEO, "[vídeo] guia.pdf")]
    [InlineData("audio", TipoMensagem.AUDIO, "[áudio] guia.pdf")]
    [InlineData("document", TipoMensagem.DOCUMENTO, "[documento] guia.pdf")]
    public async Task Arquivo_GuardaOLinkSemBaixar(string tipo, TipoMensagem tipoEsperado, string previaEsperada)
    {
        using var c = await Cenario.CriarAsync();

        var resposta = await c.EnviarAsync($$"""
            {
              "sender": { "id": "visitante-1" },
              "message": {
                "type": "{{tipo}}", "id": "arq-1",
                "file": "https://arquivos.exemplo.com/guia.pdf",
                "file_name": "guia.pdf", "mime_type": "application/pdf", "file_size": 2048
              }
            }
            """);

        Assert.Equal(200, resposta.Status);
        var mensagem = c.Db.Mensagens.Single();
        Assert.Equal(tipoEsperado, mensagem.Tipo);
        Assert.Equal("https://arquivos.exemplo.com/guia.pdf", mensagem.MidiaUrl);
        Assert.Equal("guia.pdf", mensagem.MidiaNome);
        Assert.Equal("application/pdf", mensagem.MidiaMime);
        Assert.Equal(2048, mensagem.MidiaTamanho);
        Assert.Null(mensagem.Texto);
        Assert.Equal(previaEsperada, c.Db.Conversas.Single().UltimaMensagemTexto);
    }

    [Fact]
    public async Task Arquivo_ComLegenda_UsaALegendaComoTextoEPrevia()
    {
        using var c = await Cenario.CriarAsync();

        await c.EnviarAsync("""
            { "sender": { "id": "v" }, "message": { "type": "document", "file": "https://a.exemplo.com/x.pdf", "text": "Segue a guia" } }
            """);

        Assert.Equal("Segue a guia", c.Db.Mensagens.Single().Texto);
        Assert.Equal("Segue a guia", c.Db.Conversas.Single().UltimaMensagemTexto);
    }

    [Theory]
    [InlineData("")]
    [InlineData(", \"file\": \"javascript:alert(1)\"")]
    [InlineData(", \"file\": \"ftp://arquivos.exemplo.com/x.pdf\"")]
    [InlineData(", \"file\": \"/etc/passwd\"")]
    public async Task Arquivo_SemLinkHttp_ERecusado(string campoFile)
    {
        using var c = await Cenario.CriarAsync();

        var resposta = await c.EnviarAsync($$"""{ "sender": { "id": "v" }, "message": { "type": "photo"{{campoFile}} } }""");

        Assert.Equal(400, resposta.Status);
        Assert.Empty(c.Db.Mensagens);
    }

    [Fact]
    public async Task Localizacao_Valida_ViraMensagemDeLocalizacao()
    {
        using var c = await Cenario.CriarAsync();

        var resposta = await c.EnviarAsync("""
            { "sender": { "id": "v" }, "message": { "type": "location", "latitude": -22.9068, "longitude": -43.1729 } }
            """);

        Assert.Equal(200, resposta.Status);
        var mensagem = c.Db.Mensagens.Single();
        Assert.Equal(TipoMensagem.LOCALIZACAO, mensagem.Tipo);
        Assert.Equal("-22.9068,-43.1729", mensagem.Texto);
    }

    [Theory]
    [InlineData("\"latitude\": 91, \"longitude\": 10")]
    [InlineData("\"latitude\": 10, \"longitude\": -181")]
    [InlineData("\"latitude\": 10")]
    public async Task Localizacao_Invalida_ERecusada(string campos)
    {
        using var c = await Cenario.CriarAsync();

        var resposta = await c.EnviarAsync($$"""{ "sender": { "id": "v" }, "message": { "type": "location", {{campos}} } }""");

        Assert.Equal(400, resposta.Status);
        Assert.Empty(c.Db.Mensagens);
    }

    [Fact]
    public async Task Opcoes_RespostaDoCliente_ViraTextoComAsOpcoesEscolhidas()
    {
        using var c = await Cenario.CriarAsync();

        await c.EnviarAsync("""
            {
              "sender": { "id": "v" },
              "message": { "type": "keyboard", "id": "k-1", "multiple": true,
                "keyboard": [ { "id": "1", "text": "Boleto" }, { "id": "2", "title": "Pix" }, { "id": "X" } ] }
            }
            """);

        Assert.Equal("Boleto, Pix, X", c.Db.Mensagens.Single().Texto);
        Assert.Equal(TipoMensagem.TEXTO, c.Db.Mensagens.Single().Tipo);
    }

    // ---------------------------------------------------------------- start, stop, seen, typein, rate

    [Fact]
    public async Task Start_AbreAConversaSemCriarMensagem()
    {
        using var c = await Cenario.CriarAsync();

        var resposta = await c.EnviarAsync("""{ "sender": { "id": "v", "name": "João" }, "message": { "type": "start" } }""");

        Assert.Equal(200, resposta.Status);
        Assert.Equal("João", c.Db.Contatos.Single().Nome);
        var conversa = Assert.Single(c.Db.Conversas);
        Assert.Equal(0, conversa.QuantidadeNaoLidas);
        Assert.Equal("v", conversa.ProviderChatId);
        Assert.Empty(c.Db.Mensagens);
        Assert.Contains("conversaAtualizada", c.AvisosEmTempoReal);
    }

    [Fact]
    public async Task Stop_ResolveAConversaDoCliente()
    {
        using var c = await Cenario.CriarAsync();
        await c.EnviarAsync(Texto());

        var resposta = await c.EnviarAsync("""{ "sender": { "id": "visitante-1" }, "message": { "type": "stop" } }""");

        Assert.Equal(200, resposta.Status);
        Assert.Equal(StatusConversa.RESOLVIDA, c.Db.Conversas.Single().Status);
        Assert.Contains("conversaAtualizada", c.AvisosEmTempoReal);
    }

    [Fact]
    public async Task Stop_DeClienteDesconhecido_EAceitoSemEfeito()
    {
        using var c = await Cenario.CriarAsync();

        var resposta = await c.EnviarAsync("""{ "sender": { "id": "ninguem" }, "message": { "type": "stop" } }""");

        Assert.Equal(200, resposta.Status);
        Assert.Empty(c.Db.Contatos);
        Assert.Empty(c.Db.Conversas);
    }

    [Fact]
    public async Task Seen_MarcaAMensagemDoAtendenteComoLida()
    {
        using var c = await Cenario.CriarAsync();
        await c.EnviarAsync(Texto());
        var enviada = Semente.Mensagem(c.Db, c.Db.Conversas.Single(), DirecaoMensagem.SAIDA, status: StatusMensagem.ENVIADA);
        await c.Db.SaveChangesAsync();

        var resposta = await c.EnviarAsync($$"""{ "sender": { "id": "visitante-1" }, "message": { "type": "seen", "id": "{{enviada.Id}}" } }""");

        Assert.Equal(200, resposta.Status);
        Assert.Equal(StatusMensagem.LIDA, enviada.Status);
        Assert.NotNull(enviada.LidaEm);
        Assert.Contains("mensagemAtualizada", c.AvisosEmTempoReal);
    }

    [Fact]
    public async Task Seen_ComIdDeMensagemDeOutroCanal_NaoAlteraNada()
    {
        using var c = await Cenario.CriarAsync();

        // Mensagem enviada por OUTRA empresa, em outro canal.
        var outraEmpresa = Guid.NewGuid();
        var canalAlheio = Semente.CanalChatApi(c.Db, outraEmpresa, token: "outro-segredo");
        var conversaAlheia = Semente.Conversa(c.Db, canalAlheio, Semente.Contato(c.Db, outraEmpresa));
        var mensagemAlheia = Semente.Mensagem(c.Db, conversaAlheia, DirecaoMensagem.SAIDA, status: StatusMensagem.ENVIADA);
        await c.Db.SaveChangesAsync();

        var resposta = await c.EnviarAsync($$"""{ "sender": { "id": "v" }, "message": { "type": "seen", "id": "{{mensagemAlheia.Id}}" } }""");

        Assert.Equal(200, resposta.Status);
        Assert.Equal(StatusMensagem.ENVIADA, mensagemAlheia.Status);
        Assert.Null(mensagemAlheia.LidaEm);
    }

    [Fact]
    public async Task Seen_SemId_ERecusado_EComIdDesconhecido_EAceitoSemEfeito()
    {
        using var c = await Cenario.CriarAsync();

        var semId = await c.EnviarAsync("""{ "sender": { "id": "v" }, "message": { "type": "seen" } }""");
        var desconhecido = await c.EnviarAsync("""{ "sender": { "id": "v" }, "message": { "type": "seen", "id": "0001" } }""");

        Assert.Equal(400, semId.Status);
        Assert.Equal(200, desconhecido.Status);
    }

    [Fact]
    public async Task Typein_AvisaAEquipeSemGravarNada()
    {
        using var c = await Cenario.CriarAsync();
        await c.EnviarAsync(Texto());
        var eventosAntes = c.Db.WebhookEventos.Count();

        var resposta = await c.EnviarAsync("""{ "sender": { "id": "visitante-1" }, "message": { "type": "typein", "text": "Só um minuto" } }""");

        Assert.Equal(200, resposta.Status);
        Assert.Contains("contatoDigitando", c.AvisosEmTempoReal);
        Assert.Single(c.Db.Mensagens);
        Assert.Equal(eventosAntes, c.Db.WebhookEventos.Count());
    }

    [Fact]
    public async Task Typein_DeClienteSemConversa_NaoAvisaNinguem()
    {
        using var c = await Cenario.CriarAsync();

        var resposta = await c.EnviarAsync("""{ "sender": { "id": "ninguem" }, "message": { "type": "typein" } }""");

        Assert.Equal(200, resposta.Status);
        Assert.Empty(c.AvisosEmTempoReal);
        Assert.Empty(c.Db.Contatos);
    }

    [Fact]
    public async Task Rate_FicaSoNoRegistroDeEventos()
    {
        using var c = await Cenario.CriarAsync();

        var resposta = await c.EnviarAsync("""{ "sender": { "id": "v" }, "message": { "type": "rate", "id": "r-1", "value": 1 } }""");

        Assert.Equal(200, resposta.Status);
        Assert.Single(c.Db.WebhookEventos);
        Assert.Empty(c.Db.Mensagens);
        Assert.Empty(c.Db.Contatos);
    }

    // ---------------------------------------------------------------- corpo inválido

    [Theory]
    [InlineData("isto não é json")]
    [InlineData("[1, 2, 3]")]
    [InlineData("""{ "message": { "type": "text", "text": "sem sender" } }""")]
    [InlineData("""{ "sender": { "id": "" }, "message": { "type": "text", "text": "id vazio" } }""")]
    [InlineData("""{ "sender": { "id": "v" } }""")]
    [InlineData("""{ "sender": { "id": "v" }, "message": { "text": "sem tipo" } }""")]
    [InlineData("""{ "sender": { "id": "v" }, "message": { "type": "holograma" } }""")]
    public async Task CorpoInvalido_ERecusadoComDescricao(string corpo)
    {
        using var c = await Cenario.CriarAsync();

        var resposta = await c.EnviarAsync(corpo);

        Assert.Equal(400, resposta.Status);
        Assert.False(string.IsNullOrEmpty(resposta.Descricao));
        Assert.Empty(c.Db.Contatos);
        Assert.Empty(c.Db.Mensagens);
    }

    [Fact]
    public async Task SenderId_ComMaisDe255Caracteres_ERecusado()
    {
        using var c = await Cenario.CriarAsync();

        var resposta = await c.EnviarAsync(Texto(senderId: new string('x', 256)));

        Assert.Equal(400, resposta.Status);
    }

    // ---------------------------------------------------------------- autenticação do endereço

    [Fact]
    public async Task TokenErrado_Responde404()
    {
        using var c = await Cenario.CriarAsync();

        var resposta = await c.EnviarAsync(Texto(), token: "segredo-errado");

        Assert.Equal(404, resposta.Status);
        Assert.Null(resposta.Descricao);
        Assert.Empty(c.Db.Mensagens);
    }

    [Fact]
    public async Task CanalInativo_Responde404MesmoComOTokenCerto()
    {
        using var c = await Cenario.CriarAsync(canalAtivo: false);

        var resposta = await c.EnviarAsync(Texto());

        Assert.Equal(404, resposta.Status);
        Assert.Empty(c.Db.Mensagens);
    }

    [Fact]
    public async Task ChaveInexistente_Responde404()
    {
        using var c = await Cenario.CriarAsync();

        var resposta = await c.Service.ReceberAsync("naoExiste123", Semente.TokenPadrao, Texto());

        Assert.Equal(404, resposta.Status);
    }

    [Fact]
    public async Task TokenDeUmCanal_NaoValeNaChaveDeOutroCanal()
    {
        using var c = await Cenario.CriarAsync();
        var canalDeOutraEmpresa = Semente.CanalChatApi(c.Db, Guid.NewGuid(), token: "segredo-da-outra-empresa");
        await c.Db.SaveChangesAsync();

        var resposta = await c.EnviarAsync(Texto(), canalDeOutraEmpresa, token: Semente.TokenPadrao);

        Assert.Equal(404, resposta.Status);
        Assert.Empty(c.Db.Mensagens);
    }

    [Fact]
    public async Task ChaveDeCanalDeWhatsapp_NaoEAceitaComoCanalDeApi()
    {
        using var c = await Cenario.CriarAsync();
        var whatsapp = Semente.CanalWhatsapp(c.Db, c.EmpresaId);
        await c.Db.SaveChangesAsync();

        var resposta = await c.Service.ReceberAsync(whatsapp.Chave, Semente.TokenPadrao, Texto());

        Assert.Equal(404, resposta.Status);
    }

    // ---------------------------------------------------------------- isolamento entre empresas

    [Fact]
    public async Task Evento_NoCanalDeUmaEmpresa_NuncaUsaContatoDeOutraEmpresa()
    {
        using var c = await Cenario.CriarAsync();

        var outraEmpresa = Guid.NewGuid();
        var contatoAlheio = Semente.Contato(c.Db, outraEmpresa, nome: "Cliente da outra empresa", telefone: "+5511988887777");
        await c.Db.SaveChangesAsync();

        await c.EnviarAsync(Texto(extrasDoSender: ", \"name\": \"Maria\", \"phone\": \"+5511988887777\""));

        Assert.Equal(2, c.Db.Contatos.Count());
        var novo = c.Db.Contatos.Single(x => x.Id != contatoAlheio.Id);
        Assert.Equal(c.EmpresaId, novo.EmpresaId);
        Assert.Equal("Cliente da outra empresa", contatoAlheio.Nome);
        Assert.All(c.Db.Conversas, conversa => Assert.Equal(c.EmpresaId, conversa.EmpresaId));
        Assert.All(c.Db.Mensagens, mensagem => Assert.Equal(c.EmpresaId, mensagem.EmpresaId));
        Assert.All(c.Db.ContatoIdentidades, identidade => Assert.Equal(c.EmpresaId, identidade.EmpresaId));
    }

    [Fact]
    public async Task MesmoIdDeCliente_EmCanaisDeEmpresasDiferentes_GeraContatosSeparados()
    {
        using var c = await Cenario.CriarAsync();
        var outraEmpresa = Guid.NewGuid();
        var canalDaOutra = Semente.CanalChatApi(c.Db, outraEmpresa, token: "segredo-da-outra");
        await c.Db.SaveChangesAsync();

        await c.EnviarAsync(Texto(senderId: "cliente-7"));
        await c.EnviarAsync(Texto(senderId: "cliente-7"), canalDaOutra, token: "segredo-da-outra");

        Assert.Equal(2, c.Db.Contatos.Count());
        Assert.Single(c.Db.Contatos.Where(x => x.EmpresaId == c.EmpresaId));
        Assert.Single(c.Db.Contatos.Where(x => x.EmpresaId == outraEmpresa));
        Assert.Single(c.Db.Conversas.Where(x => x.EmpresaId == outraEmpresa));
    }

    // ---------------------------------------------------------------- status (há atendente online?)

    [Fact]
    public async Task Status_Responde1ComAtendenteConectadoE0SemNinguem()
    {
        using var c = await Cenario.CriarAsync();

        Assert.False(await c.Service.ConsultarStatusAsync(c.Canal.Chave, Semente.TokenPadrao));

        // Alguém de OUTRA empresa conectado não conta.
        c.Presenca.Conectar("conexao-alheia", Guid.NewGuid(), Guid.NewGuid());
        Assert.False(await c.Service.ConsultarStatusAsync(c.Canal.Chave, Semente.TokenPadrao));

        c.Presenca.Conectar("conexao-1", c.EmpresaId, Guid.NewGuid());
        Assert.True(await c.Service.ConsultarStatusAsync(c.Canal.Chave, Semente.TokenPadrao));

        c.Presenca.Desconectar("conexao-1");
        Assert.False(await c.Service.ConsultarStatusAsync(c.Canal.Chave, Semente.TokenPadrao));
    }

    [Fact]
    public async Task Status_ComTokenErrado_NaoRevelaNada()
    {
        using var c = await Cenario.CriarAsync();
        c.Presenca.Conectar("conexao-1", c.EmpresaId, Guid.NewGuid());

        Assert.Null(await c.Service.ConsultarStatusAsync(c.Canal.Chave, "segredo-errado"));
        Assert.Null(await c.Service.ConsultarStatusAsync("naoExiste123", Semente.TokenPadrao));
    }
}

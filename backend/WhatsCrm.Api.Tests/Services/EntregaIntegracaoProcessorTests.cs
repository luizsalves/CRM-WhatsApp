using Microsoft.Extensions.Logging.Abstractions;
using WhatsCrm.Api.Data;
using WhatsCrm.Api.Entities;
using WhatsCrm.Api.Interfaces;
using WhatsCrm.Api.Services;
using WhatsCrm.Api.Tests.TestUtils;

namespace WhatsCrm.Api.Tests.Services;

public class EntregaIntegracaoProcessorTests
{
    private sealed class Cenario : IDisposable
    {
        public AppDbContext Db { get; } = DbContextFactory.CreateInMemory();
        public FakeHubContext Hub { get; } = new();
        public FakeIntegracaoHttpClient Http { get; } = new();
        public RelogioDeTeste Relogio { get; } = new();
        public Guid EmpresaId { get; } = Guid.NewGuid();
        public Canal Canal { get; private set; } = null!;
        public EntregaIntegracaoProcessor Processor { get; }

        private Cenario()
        {
            Processor = new EntregaIntegracaoProcessor(
                Db, Http, new FakeCanalChatApiProtecao(), Hub, Relogio, NullLogger<EntregaIntegracaoProcessor>.Instance);
        }

        public static async Task<Cenario> CriarAsync()
        {
            var cenario = new Cenario();
            cenario.Canal = Semente.CanalChatApi(cenario.Db, cenario.EmpresaId);
            await cenario.Db.SaveChangesAsync();
            return cenario;
        }

        public DateTimeOffset Agora => Relogio.GetUtcNow();

        public Conversa NovaConversa(string providerChatId = "cliente-1")
        {
            var conversa = Semente.Conversa(Db, Canal, Semente.Contato(Db, EmpresaId, telefone: null), providerChatId);

            // A conversa já existia antes do instante do teste, que segue o relógio de teste e não o relógio real.
            conversa.UltimaMensagemEm = Agora.AddMinutes(-10);
            return conversa;
        }

        /// <summary>Resposta do atendente aguardando envio, com a sua entrega.</summary>
        public (Mensagem Mensagem, IntegracaoEntrega Entrega) NovaResposta(Conversa conversa, string texto = "Bom dia")
        {
            var mensagem = Semente.Mensagem(Db, conversa, DirecaoMensagem.SAIDA, texto, criadaEm: Agora);
            var entrega = Semente.Entrega(Db, conversa, Agora, mensagem, corpo: $"{{\"message\":{{\"type\":\"text\",\"text\":\"{texto}\"}}}}");
            return (mensagem, entrega);
        }

        public Task<int> ProcessarAsync() => Processor.ProcessarLoteAsync(CancellationToken.None);

        public IEnumerable<string> AvisosEmTempoReal => Hub.FakeClients.Grupo.Chamadas.Select(c => c.Method);

        public void Dispose() => Db.Dispose();
    }

    private static ResultadoEntregaHttp Http(int status) => new(status, null);

    private static ResultadoEntregaHttp SemResposta(string erro = "Tempo de resposta esgotado.") => new(null, erro);

    // ---------------------------------------------------------------- resultado da entrega

    [Fact]
    public async Task Resposta2xx_ConcluiAEntregaEMarcaAMensagemComoEnviada()
    {
        using var c = await Cenario.CriarAsync();
        var conversa = c.NovaConversa();
        var (mensagem, entrega) = c.NovaResposta(conversa, "Segue a guia");
        await c.Db.SaveChangesAsync();

        var enviadas = await c.ProcessarAsync();

        Assert.Equal(1, enviadas);

        var chamada = Assert.Single(c.Http.Chamadas);
        Assert.Equal(Semente.UrlSaidaPadrao, chamada.Url);
        Assert.Equal(entrega.Corpo, chamada.Corpo);

        Assert.Equal(StatusIntegracaoEntrega.ENTREGUE, entrega.Status);
        Assert.Equal(1, entrega.Tentativas);
        Assert.Equal(200, entrega.UltimoStatusHttp);
        Assert.Equal(c.Agora, entrega.FinalizadaEm);
        Assert.Null(entrega.ReservadaAte);
        Assert.Null(entrega.UltimoErro);

        Assert.Equal(StatusMensagem.ENVIADA, mensagem.Status);
        Assert.Equal(c.Agora, mensagem.EnviadaEm);

        // Só agora a conversa mostra a resposta como última mensagem.
        Assert.Equal("Segue a guia", conversa.UltimaMensagemTexto);
        Assert.Equal(mensagem.CreatedAt, conversa.UltimaMensagemEm);

        Assert.Contains("mensagemAtualizada", c.AvisosEmTempoReal);

        // Entrega concluída não é enviada de novo.
        Assert.Equal(0, await c.ProcessarAsync());
        Assert.Single(c.Http.Chamadas);
    }

    [Theory]
    [InlineData(400)]
    [InlineData(404)]
    [InlineData(410)]
    [InlineData(422)]
    public async Task Resposta4xx_FalhaDeVezSemNovaTentativa(int status)
    {
        using var c = await Cenario.CriarAsync();
        var conversa = c.NovaConversa();
        var previaAntes = conversa.UltimaMensagemTexto;
        var (mensagem, entrega) = c.NovaResposta(conversa);
        await c.Db.SaveChangesAsync();
        c.Http.Responder = (_, _) => Http(status);

        await c.ProcessarAsync();

        Assert.Equal(StatusIntegracaoEntrega.FALHOU, entrega.Status);
        Assert.Equal(1, entrega.Tentativas);
        Assert.Equal(status, entrega.UltimoStatusHttp);
        Assert.NotNull(entrega.FinalizadaEm);
        Assert.Equal(StatusMensagem.FALHOU, mensagem.Status);
        Assert.Null(mensagem.EnviadaEm);
        Assert.Equal(previaAntes, conversa.UltimaMensagemTexto);
        Assert.Contains("mensagemAtualizada", c.AvisosEmTempoReal);

        c.Relogio.Avancar(TimeSpan.FromHours(1));
        Assert.Equal(0, await c.ProcessarAsync());
        Assert.Single(c.Http.Chamadas);
    }

    [Fact]
    public async Task DestinoForaDoAr_Tenta3VezesDeNovoEm5_20E60Segundos_EDepoisFalha()
    {
        using var c = await Cenario.CriarAsync();
        var (mensagem, entrega) = c.NovaResposta(c.NovaConversa());
        await c.Db.SaveChangesAsync();
        c.Http.Responder = (_, _) => Http(503);
        var inicio = c.Agora;

        // 1ª tentativa: falha e agenda para daqui a 5 segundos.
        await c.ProcessarAsync();
        Assert.Equal(StatusIntegracaoEntrega.PENDENTE, entrega.Status);
        Assert.Equal(1, entrega.Tentativas);
        Assert.Equal(503, entrega.UltimoStatusHttp);
        Assert.Equal(inicio.AddSeconds(5), entrega.ProximaTentativaEm);
        Assert.Equal(StatusMensagem.ENVIANDO, mensagem.Status);

        // Antes da hora, nada sai.
        c.Relogio.Avancar(TimeSpan.FromSeconds(4));
        Assert.Equal(0, await c.ProcessarAsync());
        Assert.Single(c.Http.Chamadas);

        // 2ª tentativa (nova tentativa 1): agenda para 20 segundos depois.
        c.Relogio.Avancar(TimeSpan.FromSeconds(1));
        await c.ProcessarAsync();
        Assert.Equal(2, entrega.Tentativas);
        Assert.Equal(c.Agora.AddSeconds(20), entrega.ProximaTentativaEm);

        // 3ª tentativa (nova tentativa 2): agenda para 60 segundos depois.
        c.Relogio.Avancar(TimeSpan.FromSeconds(20));
        await c.ProcessarAsync();
        Assert.Equal(3, entrega.Tentativas);
        Assert.Equal(c.Agora.AddSeconds(60), entrega.ProximaTentativaEm);
        Assert.Equal(StatusIntegracaoEntrega.PENDENTE, entrega.Status);
        Assert.Equal(StatusMensagem.ENVIANDO, mensagem.Status);

        // 4ª tentativa (nova tentativa 3): esgotou.
        c.Relogio.Avancar(TimeSpan.FromSeconds(60));
        await c.ProcessarAsync();
        Assert.Equal(4, entrega.Tentativas);
        Assert.Equal(StatusIntegracaoEntrega.FALHOU, entrega.Status);
        Assert.Equal(c.Agora, entrega.FinalizadaEm);
        Assert.Equal(StatusMensagem.FALHOU, mensagem.Status);
        Assert.Equal(4, c.Http.Chamadas.Count);

        c.Relogio.Avancar(TimeSpan.FromHours(1));
        Assert.Equal(0, await c.ProcessarAsync());
        Assert.Equal(4, c.Http.Chamadas.Count);
    }

    [Fact]
    public async Task TempoEsgotado_TentaDeNovoEConcluiQuandoODestinoVolta()
    {
        using var c = await Cenario.CriarAsync();
        var (mensagem, entrega) = c.NovaResposta(c.NovaConversa());
        await c.Db.SaveChangesAsync();

        c.Http.Responder = (_, _) => SemResposta();
        await c.ProcessarAsync();

        Assert.Equal(StatusIntegracaoEntrega.PENDENTE, entrega.Status);
        Assert.Null(entrega.UltimoStatusHttp);
        Assert.Equal("Tempo de resposta esgotado.", entrega.UltimoErro);
        Assert.Equal(StatusMensagem.ENVIANDO, mensagem.Status);

        c.Http.Responder = (_, _) => Http(204);
        c.Relogio.Avancar(TimeSpan.FromSeconds(5));
        await c.ProcessarAsync();

        Assert.Equal(StatusIntegracaoEntrega.ENTREGUE, entrega.Status);
        Assert.Equal(2, entrega.Tentativas);
        Assert.Equal(204, entrega.UltimoStatusHttp);
        Assert.Null(entrega.UltimoErro);
        Assert.Equal(StatusMensagem.ENVIADA, mensagem.Status);
    }

    [Theory]
    [InlineData(301)]
    [InlineData(302)]
    [InlineData(500)]
    public async Task RedirecionamentoEErroDoServidor_NaoSaoSucesso_ETentamDeNovo(int status)
    {
        using var c = await Cenario.CriarAsync();
        var (mensagem, entrega) = c.NovaResposta(c.NovaConversa());
        await c.Db.SaveChangesAsync();
        c.Http.Responder = (_, _) => Http(status);

        await c.ProcessarAsync();

        Assert.Equal(StatusIntegracaoEntrega.PENDENTE, entrega.Status);
        Assert.Equal(StatusMensagem.ENVIANDO, mensagem.Status);
        Assert.True(entrega.ProximaTentativaEm > c.Agora);
    }

    // ---------------------------------------------------------------- ordem

    [Fact]
    public async Task MensagensDaMesmaConversa_SaemNaOrdem_UmaPendenteSeguraAsSeguintes()
    {
        using var c = await Cenario.CriarAsync();
        var conversa = c.NovaConversa();
        var (primeira, entregaDaPrimeira) = c.NovaResposta(conversa, "primeira");
        await c.Db.SaveChangesAsync();
        var (segunda, entregaDaSegunda) = c.NovaResposta(conversa, "segunda");
        await c.Db.SaveChangesAsync();

        // Outra conversa não tem nada a ver com isso.
        var outraConversa = c.NovaConversa("cliente-2");
        var (deOutra, entregaDeOutra) = c.NovaResposta(outraConversa, "de outra conversa");
        await c.Db.SaveChangesAsync();

        c.Http.Responder = (_, corpo) => corpo.Contains("primeira") ? Http(503) : Http(200);

        await c.ProcessarAsync();

        // A primeira falhou e vai tentar de novo; a segunda nem saiu; a da outra conversa foi entregue.
        Assert.Equal(StatusIntegracaoEntrega.PENDENTE, entregaDaPrimeira.Status);
        Assert.Equal(0, entregaDaSegunda.Tentativas);
        Assert.Equal(StatusIntegracaoEntrega.ENTREGUE, entregaDeOutra.Status);
        Assert.DoesNotContain(c.Http.Chamadas, chamada => chamada.Corpo.Contains("segunda"));

        // Mesmo já "vencida", a segunda continua esperando enquanto a primeira não se resolve.
        Assert.Equal(0, await c.ProcessarAsync());

        c.Http.Responder = (_, _) => Http(200);
        c.Relogio.Avancar(TimeSpan.FromSeconds(5));
        await c.ProcessarAsync();
        Assert.Equal(StatusIntegracaoEntrega.ENTREGUE, entregaDaPrimeira.Status);
        Assert.Equal(0, entregaDaSegunda.Tentativas);

        await c.ProcessarAsync();
        Assert.Equal(StatusIntegracaoEntrega.ENTREGUE, entregaDaSegunda.Status);

        var ordem = c.Http.Chamadas.Where(x => x.Corpo.Contains("primeira") || x.Corpo.Contains("segunda")).Select(x => x.Corpo).ToList();
        Assert.Equal(3, ordem.Count);
        Assert.Contains("primeira", ordem[0]);
        Assert.Contains("primeira", ordem[1]);
        Assert.Contains("segunda", ordem[2]);

        // A conversa termina mostrando a mensagem mais nova.
        Assert.Equal("segunda", conversa.UltimaMensagemTexto);
        Assert.Equal(StatusMensagem.ENVIADA, primeira.Status);
        Assert.Equal(StatusMensagem.ENVIADA, segunda.Status);
        Assert.Equal(StatusMensagem.ENVIADA, deOutra.Status);
    }

    [Fact]
    public async Task MensagemQueFalhouDeVez_LiberaAsSeguintes()
    {
        using var c = await Cenario.CriarAsync();
        var conversa = c.NovaConversa();
        var (primeira, _) = c.NovaResposta(conversa, "primeira");
        await c.Db.SaveChangesAsync();
        var (segunda, _) = c.NovaResposta(conversa, "segunda");
        await c.Db.SaveChangesAsync();
        c.Http.Responder = (_, corpo) => corpo.Contains("primeira") ? Http(400) : Http(200);

        await c.ProcessarAsync();
        await c.ProcessarAsync();

        Assert.Equal(StatusMensagem.FALHOU, primeira.Status);
        Assert.Equal(StatusMensagem.ENVIADA, segunda.Status);
    }

    [Fact]
    public async Task AvisoDeLeitura_NaoEsperaNemSeguraMensagens()
    {
        using var c = await Cenario.CriarAsync();
        var conversa = c.NovaConversa();
        var (_, entregaDaMensagem) = c.NovaResposta(conversa, "resposta");
        await c.Db.SaveChangesAsync();
        var aviso = Semente.Entrega(c.Db, conversa, c.Agora, evento: "seen", corpo: "{\"message\":{\"type\":\"seen\"}}");
        await c.Db.SaveChangesAsync();
        var (_, entregaSeguinte) = c.NovaResposta(conversa, "seguinte");
        await c.Db.SaveChangesAsync();

        // A mensagem falha (vai tentar de novo); o aviso de leitura sai mesmo assim.
        c.Http.Responder = (_, corpo) => corpo.Contains("resposta") ? Http(503) : corpo.Contains("seen") ? Http(500) : Http(200);
        await c.ProcessarAsync();

        Assert.Equal(1, aviso.Tentativas);
        Assert.Equal(StatusIntegracaoEntrega.PENDENTE, aviso.Status);
        Assert.Equal(1, entregaDaMensagem.Tentativas);
        Assert.Equal(0, entregaSeguinte.Tentativas);

        // Com a mensagem resolvida, a seguinte sai mesmo com o aviso de leitura ainda pendente.
        c.Http.Responder = (_, corpo) => corpo.Contains("seen") ? Http(500) : Http(200);
        c.Relogio.Avancar(TimeSpan.FromSeconds(5));
        await c.ProcessarAsync();
        await c.ProcessarAsync();

        Assert.Equal(StatusIntegracaoEntrega.ENTREGUE, entregaDaMensagem.Status);
        Assert.Equal(StatusIntegracaoEntrega.ENTREGUE, entregaSeguinte.Status);
        Assert.Equal(StatusIntegracaoEntrega.PENDENTE, aviso.Status);
        Assert.Equal(2, aviso.Tentativas);
    }

    [Fact]
    public async Task AvisoDeLeituraQueFalha_NaoMexeEmMensagemNenhuma()
    {
        using var c = await Cenario.CriarAsync();
        var conversa = c.NovaConversa();
        var recebida = Semente.Mensagem(c.Db, conversa, DirecaoMensagem.ENTRADA, providerMessageId: "m-1");
        var aviso = Semente.Entrega(c.Db, conversa, c.Agora, evento: "seen");
        await c.Db.SaveChangesAsync();
        c.Http.Responder = (_, _) => Http(404);

        await c.ProcessarAsync();

        Assert.Equal(StatusIntegracaoEntrega.FALHOU, aviso.Status);
        Assert.Equal(StatusMensagem.RECEBIDA, recebida.Status);
        Assert.Empty(c.AvisosEmTempoReal);
    }

    // ---------------------------------------------------------------- canal sem condições de envio

    [Fact]
    public async Task CanalDesativadoDepoisDaResposta_FalhaSemChamarODestino()
    {
        using var c = await Cenario.CriarAsync();
        var (mensagem, entrega) = c.NovaResposta(c.NovaConversa());
        c.Canal.Ativo = false;
        await c.Db.SaveChangesAsync();

        await c.ProcessarAsync();

        Assert.Empty(c.Http.Chamadas);
        Assert.Equal(StatusIntegracaoEntrega.FALHOU, entrega.Status);
        Assert.Contains("desativado", entrega.UltimoErro);
        Assert.Equal(StatusMensagem.FALHOU, mensagem.Status);
    }

    [Fact]
    public async Task CanalSemEnderecoOuComEnderecoIlegivel_FalhaSemChamarODestino()
    {
        using var c = await Cenario.CriarAsync();
        var canalIlegivel = Semente.CanalChatApi(c.Db, c.EmpresaId, nome: "Aplicativo");
        canalIlegivel.ChatApi!.UrlSaidaProtegida = FakeCanalChatApiProtecao.ValorIlegivel;
        var conversaIlegivel = Semente.Conversa(c.Db, canalIlegivel, Semente.Contato(c.Db, c.EmpresaId, telefone: null));
        var mensagemIlegivel = Semente.Mensagem(c.Db, conversaIlegivel, DirecaoMensagem.SAIDA, criadaEm: c.Agora);
        var entregaIlegivel = Semente.Entrega(c.Db, conversaIlegivel, c.Agora, mensagemIlegivel);

        var (mensagem, entrega) = c.NovaResposta(c.NovaConversa());
        c.Canal.ChatApi!.UrlSaidaProtegida = null;
        await c.Db.SaveChangesAsync();

        await c.ProcessarAsync();

        Assert.Empty(c.Http.Chamadas);
        Assert.Equal(StatusIntegracaoEntrega.FALHOU, entrega.Status);
        Assert.Equal(StatusMensagem.FALHOU, mensagem.Status);
        Assert.Equal(StatusIntegracaoEntrega.FALHOU, entregaIlegivel.Status);
        Assert.Equal(StatusMensagem.FALHOU, mensagemIlegivel.Status);
        Assert.False(string.IsNullOrEmpty(entregaIlegivel.UltimoErro));
    }

    // ---------------------------------------------------------------- reserva

    [Fact]
    public async Task EntregaReservadaPorOutraInstancia_ERespeitadaAteAReservaVencer()
    {
        using var c = await Cenario.CriarAsync();
        var (_, entrega) = c.NovaResposta(c.NovaConversa());
        entrega.ReservadaAte = c.Agora.AddSeconds(30);
        await c.Db.SaveChangesAsync();

        Assert.Equal(0, await c.ProcessarAsync());
        Assert.Empty(c.Http.Chamadas);

        // O processo que reservou caiu: passado o prazo, a entrega volta a ser enviada.
        c.Relogio.Avancar(TimeSpan.FromSeconds(31));
        Assert.Equal(1, await c.ProcessarAsync());
        Assert.Equal(StatusIntegracaoEntrega.ENTREGUE, entrega.Status);
    }

    [Fact]
    public async Task FalhaInesperadaEmUmEnvio_NaoPerdeOResultadoDosOutros()
    {
        using var c = await Cenario.CriarAsync();
        var (_, comErro) = c.NovaResposta(c.NovaConversa("cliente-1"), "explode");
        var (_, normal) = c.NovaResposta(c.NovaConversa("cliente-2"), "normal");
        await c.Db.SaveChangesAsync();
        c.Http.Responder = (_, corpo) => corpo.Contains("explode") ? throw new InvalidOperationException("falha simulada") : Http(200);

        await c.ProcessarAsync();

        Assert.Equal(StatusIntegracaoEntrega.ENTREGUE, normal.Status);
        Assert.Equal(StatusIntegracaoEntrega.PENDENTE, comErro.Status);
        Assert.Equal(1, comErro.Tentativas);
        Assert.Null(comErro.ReservadaAte);
        Assert.True(comErro.ProximaTentativaEm > c.Agora);
    }

    // ---------------------------------------------------------------- status e prévia

    [Fact]
    public async Task ClienteLeuAntesDoResultadoDaEntrega_OStatusLidaEMantido()
    {
        using var c = await Cenario.CriarAsync();
        var (mensagem, entrega) = c.NovaResposta(c.NovaConversa());
        mensagem.Status = StatusMensagem.LIDA;
        mensagem.LidaEm = c.Agora;
        await c.Db.SaveChangesAsync();

        await c.ProcessarAsync();

        Assert.Equal(StatusIntegracaoEntrega.ENTREGUE, entrega.Status);
        Assert.Equal(StatusMensagem.LIDA, mensagem.Status);
        Assert.Equal(c.Agora, mensagem.EnviadaEm);
    }

    [Fact]
    public async Task MensagemMaisNovaDoCliente_NaoTemAPreviaSubstituidaPelaRespostaAntiga()
    {
        using var c = await Cenario.CriarAsync();
        var conversa = c.NovaConversa();
        var (mensagem, _) = c.NovaResposta(conversa, "resposta antiga");

        // Enquanto a resposta esperava na fila, o cliente escreveu de novo.
        conversa.UltimaMensagemEm = c.Agora.AddSeconds(30);
        conversa.UltimaMensagemTexto = "mensagem nova do cliente";
        await c.Db.SaveChangesAsync();

        await c.ProcessarAsync();

        Assert.Equal(StatusMensagem.ENVIADA, mensagem.Status);
        Assert.Equal("mensagem nova do cliente", conversa.UltimaMensagemTexto);
    }

    [Fact]
    public async Task ErroLongo_ECortadoParaCaberNoRegistro()
    {
        using var c = await Cenario.CriarAsync();
        var (_, entrega) = c.NovaResposta(c.NovaConversa());
        await c.Db.SaveChangesAsync();
        c.Http.Responder = (_, _) => SemResposta(new string('e', 1000));

        await c.ProcessarAsync();

        Assert.Equal(300, entrega.UltimoErro!.Length);
    }

    // ---------------------------------------------------------------- isolamento

    [Fact]
    public async Task CadaEntregaVaiParaOEnderecoDoSeuProprioCanal()
    {
        using var c = await Cenario.CriarAsync();
        var outraEmpresa = Guid.NewGuid();
        var canalDaOutra = Semente.CanalChatApi(c.Db, outraEmpresa, token: "segredo-b", urlSaida: "https://outra-empresa.exemplo.com/receber");
        var conversaDaOutra = Semente.Conversa(c.Db, canalDaOutra, Semente.Contato(c.Db, outraEmpresa, telefone: null), "cliente-da-outra");
        var mensagemDaOutra = Semente.Mensagem(c.Db, conversaDaOutra, DirecaoMensagem.SAIDA, "para a outra", criadaEm: c.Agora);
        Semente.Entrega(c.Db, conversaDaOutra, c.Agora, mensagemDaOutra, corpo: "{\"text\":\"para a outra\"}");

        c.NovaResposta(c.NovaConversa(), "para a primeira");
        await c.Db.SaveChangesAsync();

        await c.ProcessarAsync();

        Assert.Equal(2, c.Http.Chamadas.Count);
        Assert.Equal("https://outra-empresa.exemplo.com/receber", c.Http.Chamadas.Single(x => x.Corpo.Contains("para a outra")).Url);
        Assert.Equal(Semente.UrlSaidaPadrao, c.Http.Chamadas.Single(x => x.Corpo.Contains("para a primeira")).Url);
    }
}

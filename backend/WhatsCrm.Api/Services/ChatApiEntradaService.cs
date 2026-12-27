using System.Globalization;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using WhatsCrm.Api.Data;
using WhatsCrm.Api.Entities;
using WhatsCrm.Api.Hubs;
using WhatsCrm.Api.Integrations;
using WhatsCrm.Api.Integrations.ChatApi;
using WhatsCrm.Api.Interfaces;

namespace WhatsCrm.Api.Services;

public partial class ChatApiEntradaService : IChatApiEntradaService
{
    private const int TamanhoMaximoTexto = 4096;
    private const int TamanhoMaximoUrl = 2048;
    private const long InicioDoAno2000 = 946684800;
    private const string MensagemDadoRecusado = "O evento contém caracteres ou valores que não são aceitos.";

    private readonly AppDbContext _db;
    private readonly IMensagemEntradaService _mensagemEntradaService;
    private readonly IPresencaService _presencaService;
    private readonly IHubContext<ConversationsHub> _hubContext;

    public ChatApiEntradaService(
        AppDbContext db,
        IMensagemEntradaService mensagemEntradaService,
        IPresencaService presencaService,
        IHubContext<ConversationsHub> hubContext)
    {
        _db = db;
        _mensagemEntradaService = mensagemEntradaService;
        _presencaService = presencaService;
        _hubContext = hubContext;
    }

    public async Task<bool?> ConsultarStatusAsync(string chave, string token)
    {
        var canal = await AutenticarAsync(chave, token);
        return canal is null ? null : _presencaService.HaAtendenteOnline(canal.EmpresaId);
    }

    public async Task<ChatApiResposta> ReceberAsync(string chave, string token, string corpoJson)
    {
        var canal = await AutenticarAsync(chave, token);
        if (canal is null)
        {
            return ChatApiResposta.NaoEncontrado;
        }

        var evento = ChatApiEvento.Ler(corpoJson, out var erro);
        if (evento is null)
        {
            return ChatApiResposta.Rejeitado(erro);
        }

        try
        {
            return await ProcessarAsync(canal, evento, corpoJson);
        }
        catch (DbUpdateException ex) when (DadoRecusadoPeloBanco(ex))
        {
            _db.ChangeTracker.Clear();
            return ChatApiResposta.Rejeitado(MensagemDadoRecusado);
        }
        catch (DbUpdateException)
        {
            // Duas chamadas simultâneas disputaram o mesmo contato, conversa ou evento.
            // Refaz uma vez com o estado atual do banco; a repetida passa a ser reconhecida como tal.
            _db.ChangeTracker.Clear();
        }

        try
        {
            return await ProcessarAsync(canal, evento, corpoJson);
        }
        catch (DbUpdateException ex) when (DadoRecusadoPeloBanco(ex))
        {
            _db.ChangeTracker.Clear();
            return ChatApiResposta.Rejeitado(MensagemDadoRecusado);
        }
        catch (DbUpdateException)
        {
            _db.ChangeTracker.Clear();
            return ChatApiResposta.TenteDeNovo();
        }
    }

    /// <summary>
    /// O PostgreSQL recusou um valor do evento (classe 22: por exemplo, caractere nulo em texto).
    /// Repetir a chamada daria o mesmo resultado, então a resposta é 400 e não 503.
    /// </summary>
    private static bool DadoRecusadoPeloBanco(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: { } codigo } && codigo.StartsWith("22", StringComparison.Ordinal);

    /// <summary>
    /// Localiza o canal pela chave pública e confere o segredo. Canal inexistente, inativo,
    /// de outro tipo ou com segredo errado são indistinguíveis para quem chama.
    /// </summary>
    private async Task<Canal?> AutenticarAsync(string chave, string token)
    {
        if (string.IsNullOrEmpty(chave) || chave.Length > 20 || string.IsNullOrEmpty(token) || token.Length > SegredoIntegracao.TamanhoMaximoToken)
        {
            return null;
        }

        var canal = await _db.Canais
            .AsNoTracking()
            .Include(c => c.ChatApi)
            .FirstOrDefaultAsync(c => c.Chave == chave && c.Tipo == TipoCanal.CHAT_API);

        var segredoConfere = SegredoIntegracao.Confere(token, canal?.ChatApi?.TokenHash);
        return canal is { Ativo: true } && segredoConfere ? canal : null;
    }

    private async Task<ChatApiResposta> ProcessarAsync(Canal canal, ChatApiEvento evento, string corpoJson)
    {
        switch (evento.Tipo)
        {
            case "typein":
                return await AvisarDigitandoAsync(canal, evento);

            case "seen":
                return await MarcarComoLidaAsync(canal, evento);

            case "start":
                return await IniciarAsync(canal, evento);

            case "stop":
                return await EncerrarAsync(canal, evento);

            case "rate":
                // A avaliação do atendimento entra na fase 4; até lá o evento fica só no registro.
                RegistrarEvento(canal, evento, corpoJson, TipoWebhookEvento.OUTRO);
                await _db.SaveChangesAsync();
                return ChatApiResposta.Aceito;

            case "text":
            case "photo":
            case "sticker":
            case "video":
            case "audio":
            case "document":
            case "location":
            case "keyboard":
                return await ReceberMensagemAsync(canal, evento, corpoJson);

            default:
                return ChatApiResposta.Rejeitado("Tipo de mensagem não suportado.");
        }
    }

    private async Task<ChatApiResposta> ReceberMensagemAsync(Canal canal, ChatApiEvento evento, string corpoJson)
    {
        var dados = MontarMensagem(evento, out var erro);
        if (dados is null)
        {
            return ChatApiResposta.Rejeitado(erro);
        }

        if (evento.MensagemId is not null)
        {
            var chaveDoEvento = ChaveDoEvento(canal, evento.MensagemId);
            var repetido = await _db.WebhookEventos.AsNoTracking().AnyAsync(w => w.ProviderEventId == chaveDoEvento)
                || await _mensagemEntradaService.JaRecebidaAsync(canal.Id, evento.MensagemId);

            if (repetido)
            {
                return ChatApiResposta.Aceito;
            }
        }

        RegistrarEvento(canal, evento, corpoJson, TipoWebhookEvento.MENSAGEM);
        var contato = await ResolverContatoAsync(canal, evento, criarSeNaoExistir: true);

        // Evento, contato, identidade, conversa e mensagem são gravados juntos: ou tudo, ou nada.
        await _mensagemEntradaService.RegistrarAsync(canal, contato!, dados with { ProviderChatId = evento.SenderId });
        return ChatApiResposta.Aceito;
    }

    private async Task<ChatApiResposta> IniciarAsync(Canal canal, ChatApiEvento evento)
    {
        var contato = await ResolverContatoAsync(canal, evento, criarSeNaoExistir: true);
        var conversa = await _mensagemEntradaService.AbrirConversaAsync(canal, contato!, evento.SenderId);
        await AvisarConversaAtualizadaAsync(canal, conversa);
        return ChatApiResposta.Aceito;
    }

    private async Task<ChatApiResposta> EncerrarAsync(Canal canal, ChatApiEvento evento)
    {
        var conversa = await BuscarConversaExistenteAsync(canal, evento.SenderId, rastrear: true);
        if (conversa is null || conversa.Status == StatusConversa.RESOLVIDA)
        {
            return ChatApiResposta.Aceito;
        }

        conversa.Status = StatusConversa.RESOLVIDA;
        conversa.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync();
        await AvisarConversaAtualizadaAsync(canal, conversa);
        return ChatApiResposta.Aceito;
    }

    private async Task<ChatApiResposta> AvisarDigitandoAsync(Canal canal, ChatApiEvento evento)
    {
        var conversa = await BuscarConversaExistenteAsync(canal, evento.SenderId, rastrear: false);
        if (conversa is not null)
        {
            await _hubContext.Clients.Group(ConversationsHub.GrupoDaEmpresa(canal.EmpresaId))
                .SendAsync("contatoDigitando", new { conversaId = conversa.Id });
        }

        return ChatApiResposta.Aceito;
    }

    private async Task<ChatApiResposta> MarcarComoLidaAsync(Canal canal, ChatApiEvento evento)
    {
        if (evento.MensagemId is null)
        {
            return ChatApiResposta.Rejeitado("O campo message.id é obrigatório para o tipo seen.");
        }

        // O id é o que o WhatsCRM enviou no evento do atendente. Só vale para mensagens deste canal.
        if (!Guid.TryParse(evento.MensagemId, out var mensagemId))
        {
            return ChatApiResposta.Aceito;
        }

        var mensagem = await _db.Mensagens.FirstOrDefaultAsync(m =>
            m.Id == mensagemId && m.Direcao == DirecaoMensagem.SAIDA && m.Conversa.CanalId == canal.Id);

        if (mensagem is null || !StatusMensagemRegras.PodeAvancar(mensagem.Status, StatusMensagem.LIDA))
        {
            return ChatApiResposta.Aceito;
        }

        mensagem.Status = StatusMensagem.LIDA;
        mensagem.LidaEm = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync();

        await _hubContext.Clients.Group(ConversationsHub.GrupoDaEmpresa(canal.EmpresaId))
            .SendAsync("mensagemAtualizada", new
            {
                conversaId = mensagem.ConversaId,
                mensagem = ConversaMapper.MapMensagem(mensagem)
            });

        return ChatApiResposta.Aceito;
    }

    private Task AvisarConversaAtualizadaAsync(Canal canal, Conversa conversa) =>
        _hubContext.Clients.Group(ConversationsHub.GrupoDaEmpresa(canal.EmpresaId))
            .SendAsync("conversaAtualizada", new { conversaId = conversa.Id, status = conversa.Status.ToString() });

    private async Task<Conversa?> BuscarConversaExistenteAsync(Canal canal, string idExterno, bool rastrear)
    {
        var contatoId = await _db.ContatoIdentidades.AsNoTracking()
            .Where(i => i.CanalId == canal.Id && i.IdExterno == idExterno)
            .Select(i => (Guid?)i.ContatoId)
            .FirstOrDefaultAsync();

        if (contatoId is null)
        {
            return null;
        }

        var consulta = _db.Conversas.Where(c => c.ContatoId == contatoId && c.CanalId == canal.Id);
        return await (rastrear ? consulta : consulta.AsNoTracking()).FirstOrDefaultAsync();
    }

    /// <summary>
    /// Identidade já conhecida no canal → contato com o mesmo telefone → contato novo.
    /// Dados informados depois só preenchem campos vazios; o que foi editado no sistema não é sobrescrito.
    /// </summary>
    private async Task<Contato?> ResolverContatoAsync(Canal canal, ChatApiEvento evento, bool criarSeNaoExistir)
    {
        var agora = DateTimeOffset.UtcNow;
        var nome = LimparNome(evento.SenderNome);
        var telefone = NormalizarTelefone(evento.SenderTelefone);
        var email = NormalizarEmail(evento.SenderEmail);
        var foto = UrlHttp(evento.SenderFoto);

        var identidade = await _db.ContatoIdentidades
            .Include(i => i.Contato)
            .FirstOrDefaultAsync(i => i.CanalId == canal.Id && i.IdExterno == evento.SenderId);

        if (identidade is not null)
        {
            if ((nome is not null && identidade.Nome != nome) || (foto is not null && identidade.FotoUrl != foto))
            {
                identidade.Nome = nome ?? identidade.Nome;
                identidade.FotoUrl = foto ?? identidade.FotoUrl;
                identidade.UpdatedAt = agora;
            }

            await PreencherCamposVaziosAsync(identidade.Contato, evento.SenderId, nome, telefone, email, agora);
            return identidade.Contato;
        }

        if (!criarSeNaoExistir)
        {
            return null;
        }

        Contato? contato = null;
        if (telefone is not null)
        {
            contato = await _db.Contatos.FirstOrDefaultAsync(c => c.EmpresaId == canal.EmpresaId && c.Telefone == telefone);
        }

        if (contato is null)
        {
            contato = new Contato
            {
                Id = Guid.NewGuid(),
                EmpresaId = canal.EmpresaId,
                Nome = nome ?? NomeProvisorio(evento.SenderId),
                Telefone = telefone,
                Email = email,
                CreatedAt = agora,
                UpdatedAt = agora
            };
            _db.Contatos.Add(contato);
        }
        else
        {
            await PreencherCamposVaziosAsync(contato, evento.SenderId, nome, telefone: null, email, agora);
        }

        _db.ContatoIdentidades.Add(new ContatoIdentidade
        {
            Id = Guid.NewGuid(),
            EmpresaId = canal.EmpresaId,
            ContatoId = contato.Id,
            CanalId = canal.Id,
            IdExterno = evento.SenderId,
            Nome = nome,
            FotoUrl = foto,
            CreatedAt = agora,
            UpdatedAt = agora
        });

        return contato;
    }

    private async Task PreencherCamposVaziosAsync(Contato contato, string idExterno, string? nome, string? telefone, string? email, DateTimeOffset agora)
    {
        var mudou = false;

        if (nome is not null && contato.Nome == NomeProvisorio(idExterno))
        {
            contato.Nome = nome;
            mudou = true;
        }

        if (telefone is not null && contato.Telefone is null)
        {
            var telefoneEmUso = await _db.Contatos.AsNoTracking()
                .AnyAsync(c => c.EmpresaId == contato.EmpresaId && c.Telefone == telefone);

            if (!telefoneEmUso)
            {
                contato.Telefone = telefone;
                mudou = true;
            }
        }

        if (email is not null && string.IsNullOrEmpty(contato.Email))
        {
            contato.Email = email;
            mudou = true;
        }

        if (mudou)
        {
            contato.UpdatedAt = agora;
        }
    }

    private void RegistrarEvento(Canal canal, ChatApiEvento evento, string corpoJson, TipoWebhookEvento tipo)
    {
        var agora = DateTimeOffset.UtcNow;
        _db.WebhookEventos.Add(new WebhookEvento
        {
            Id = Guid.NewGuid(),
            EmpresaId = canal.EmpresaId,
            ProviderEventId = evento.MensagemId is not null && tipo == TipoWebhookEvento.MENSAGEM
                ? ChaveDoEvento(canal, evento.MensagemId)
                : $"capi:{canal.Chave}:s:{Guid.NewGuid():N}",
            Tipo = tipo,
            Payload = corpoJson,
            Processado = true,
            CreatedAt = agora,
            ProcessedAt = agora
        });
    }

    /// <summary>Chave de repetição de um evento: única por canal e por id informado pelo sistema externo.</summary>
    private static string ChaveDoEvento(Canal canal, string mensagemId)
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(mensagemId)));
        return $"capi:{canal.Chave}:{hash[..40]}";
    }

    private static MensagemEntrada? MontarMensagem(ChatApiEvento evento, out string erro)
    {
        erro = string.Empty;
        var recebidaEm = DataDoEvento(evento.Data);

        switch (evento.Tipo)
        {
            case "text":
                if (string.IsNullOrWhiteSpace(evento.Texto))
                {
                    erro = "O campo message.text é obrigatório para o tipo text.";
                    return null;
                }

                if (evento.Texto.Length > TamanhoMaximoTexto)
                {
                    erro = "O campo message.text aceita até 4096 caracteres.";
                    return null;
                }

                return new MensagemEntrada(evento.MensagemId, TipoMensagem.TEXTO, evento.Texto, evento.Texto, recebidaEm);

            case "photo":
            case "sticker":
            case "video":
            case "audio":
            case "document":
                var url = UrlHttp(evento.Arquivo);
                if (url is null)
                {
                    erro = "O campo message.file é obrigatório e deve ser um endereço http ou https com até 2048 caracteres.";
                    return null;
                }

                if (evento.Texto is { Length: > TamanhoMaximoTexto })
                {
                    erro = "O campo message.text aceita até 4096 caracteres.";
                    return null;
                }

                var (tipo, rotulo) = evento.Tipo switch
                {
                    "video" => (TipoMensagem.VIDEO, "[vídeo]"),
                    "audio" => (TipoMensagem.AUDIO, "[áudio]"),
                    "document" => (TipoMensagem.DOCUMENTO, "[documento]"),
                    _ => (TipoMensagem.IMAGEM, "[imagem]")
                };

                var legenda = string.IsNullOrWhiteSpace(evento.Texto) ? null : evento.Texto;
                var nomeArquivo = LimparNomeDeArquivo(evento.ArquivoNome);
                var previa = legenda ?? (nomeArquivo is null ? rotulo : $"{rotulo} {nomeArquivo}");

                return new MensagemEntrada(
                    evento.MensagemId, tipo, legenda, previa, recebidaEm,
                    MidiaUrl: url,
                    MidiaNome: nomeArquivo,
                    MidiaMime: LimparMime(evento.ArquivoMime),
                    MidiaTamanho: evento.ArquivoTamanho is > 0 ? evento.ArquivoTamanho : null);

            case "location":
                if (evento.Latitude is not (>= -90 and <= 90) || evento.Longitude is not (>= -180 and <= 180))
                {
                    erro = "Os campos message.latitude (-90 a 90) e message.longitude (-180 a 180) são obrigatórios para o tipo location.";
                    return null;
                }

                var coordenadas = string.Create(CultureInfo.InvariantCulture, $"{evento.Latitude:0.######},{evento.Longitude:0.######}");
                return new MensagemEntrada(evento.MensagemId, TipoMensagem.LOCALIZACAO, coordenadas, "[localização]", recebidaEm);

            case "keyboard":
                var escolha = evento.OpcoesEscolhidas.Count > 0
                    ? string.Join(", ", evento.OpcoesEscolhidas)
                    : evento.Texto;

                if (string.IsNullOrWhiteSpace(escolha))
                {
                    erro = "O campo message.keyboard deve trazer a opção escolhida.";
                    return null;
                }

                if (escolha.Length > TamanhoMaximoTexto)
                {
                    escolha = escolha[..TamanhoMaximoTexto];
                }

                return new MensagemEntrada(evento.MensagemId, TipoMensagem.TEXTO, escolha, escolha, recebidaEm);

            default:
                erro = "Tipo de mensagem não suportado.";
                return null;
        }
    }

    /// <summary>Usa a data informada quando ela é plausível (segundos ou milissegundos Unix); senão, o momento do recebimento.</summary>
    private static DateTimeOffset DataDoEvento(long? data)
    {
        var agora = DateTimeOffset.UtcNow;
        if (data is null)
        {
            return agora;
        }

        var segundos = data.Value > 100_000_000_000 ? data.Value / 1000 : data.Value;
        if (segundos < InicioDoAno2000 || segundos > agora.ToUnixTimeSeconds() + 300)
        {
            return agora;
        }

        return DateTimeOffset.FromUnixTimeSeconds(segundos);
    }

    private static string NomeProvisorio(string idExterno)
    {
        var inicio = idExterno.Trim();
        return "Cliente " + (inicio.Length > 6 ? inicio[..6] : inicio);
    }

    private static string? LimparNome(string? nome)
    {
        if (string.IsNullOrWhiteSpace(nome))
        {
            return null;
        }

        var limpo = CaracteresDeControle().Replace(nome, " ").Trim();
        if (limpo.Length == 0)
        {
            return null;
        }

        return limpo.Length > 200 ? limpo[..200] : limpo;
    }

    /// <summary>
    /// Só aceita telefone em formato internacional: com "+" (8 a 15 dígitos) ou, sem "+",
    /// com 12 a 15 dígitos. Um número nacional sem código do país fica de fora para não
    /// ser confundido com o telefone de outro contato.
    /// </summary>
    private static string? NormalizarTelefone(string? telefone)
    {
        if (string.IsNullOrWhiteSpace(telefone))
        {
            return null;
        }

        var texto = telefone.Trim();
        var temMais = texto.StartsWith('+');
        var digitos = new string(texto.Where(char.IsAsciiDigit).ToArray());

        if (digitos.Length == 0 || digitos[0] == '0' || texto.Any(c => !char.IsAsciiDigit(c) && !" +-().".Contains(c)))
        {
            return null;
        }

        var tamanhoValido = temMais ? digitos.Length is >= 8 and <= 15 : digitos.Length is >= 12 and <= 15;
        return tamanhoValido ? "+" + digitos : null;
    }

    private static string? NormalizarEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return null;
        }

        var texto = email.Trim();
        return texto.Length <= 200 && MailAddress.TryCreate(texto, out var endereco) && endereco.Address == texto ? texto : null;
    }

    private static string? UrlHttp(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        var texto = url.Trim();
        if (texto.Length > TamanhoMaximoUrl || !Uri.TryCreate(texto, UriKind.Absolute, out var uri))
        {
            return null;
        }

        return uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp ? texto : null;
    }

    private static string? LimparNomeDeArquivo(string? nome)
    {
        if (string.IsNullOrWhiteSpace(nome))
        {
            return null;
        }

        var limpo = CaracteresDeControle().Replace(nome, " ").Replace('/', '_').Replace('\\', '_').Trim();
        if (limpo.Length == 0)
        {
            return null;
        }

        return limpo.Length > 255 ? limpo[..255] : limpo;
    }

    private static string? LimparMime(string? mime)
    {
        if (string.IsNullOrWhiteSpace(mime))
        {
            return null;
        }

        var texto = mime.Trim().ToLowerInvariant();
        return texto.Length <= 100 && TipoMime().IsMatch(texto) ? texto : null;
    }

    [GeneratedRegex(@"[\p{Cc}\p{Cf}]+")]
    private static partial Regex CaracteresDeControle();

    [GeneratedRegex(@"^[a-z0-9][a-z0-9!#$&^_.+-]{0,62}/[a-z0-9][a-z0-9!#$&^_.+-]{0,62}$")]
    private static partial Regex TipoMime();
}

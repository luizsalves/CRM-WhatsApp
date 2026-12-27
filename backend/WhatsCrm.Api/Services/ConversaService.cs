using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using WhatsCrm.Api.Data;
using WhatsCrm.Api.DTOs;
using WhatsCrm.Api.Entities;
using WhatsCrm.Api.Exceptions;
using WhatsCrm.Api.Hubs;
using WhatsCrm.Api.Integrations.ChatApi;
using WhatsCrm.Api.Interfaces;

namespace WhatsCrm.Api.Services;

public class ConversaService : IConversaService
{
    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;
    private readonly IWhatsappContaService _whatsappContaService;
    private readonly IWhatsAppCloudApiClient _whatsAppCloudApiClient;
    private readonly IHubContext<ConversationsHub> _hubContext;
    private readonly IEntregaSinal _entregaSinal;

    public ConversaService(
        AppDbContext db,
        ICurrentUserService currentUser,
        IWhatsappContaService whatsappContaService,
        IWhatsAppCloudApiClient whatsAppCloudApiClient,
        IHubContext<ConversationsHub> hubContext,
        IEntregaSinal entregaSinal)
    {
        _db = db;
        _currentUser = currentUser;
        _whatsappContaService = whatsappContaService;
        _whatsAppCloudApiClient = whatsAppCloudApiClient;
        _hubContext = hubContext;
        _entregaSinal = entregaSinal;
    }

    public async Task<PagedResult<ConversaResponse>> ListarAsync(StatusConversa? status, int pagina, int tamanhoPagina)
    {
        pagina = Math.Max(pagina, 1);
        tamanhoPagina = Math.Clamp(tamanhoPagina, 1, 100);

        var query = ConsultaDaEmpresa().AsNoTracking();

        if (status is not null)
        {
            query = query.Where(c => c.Status == status);
        }

        var total = await query.CountAsync();

        var conversas = await query
            .OrderByDescending(c => c.UltimaMensagemEm)
            .Skip((pagina - 1) * tamanhoPagina)
            .Take(tamanhoPagina)
            .ToListAsync();

        return new PagedResult<ConversaResponse>
        {
            Itens = conversas.Select(ConversaMapper.MapConversa).ToList(),
            Pagina = pagina,
            TamanhoPagina = tamanhoPagina,
            Total = total
        };
    }

    public async Task<ConversaResponse> ObterPorIdAsync(Guid id)
    {
        var conversa = await BuscarConversaDaEmpresaAsync(id);
        return ConversaMapper.MapConversa(conversa);
    }

    public async Task<PagedResult<MensagemResponse>> ListarMensagensAsync(Guid conversaId, int pagina, int tamanhoPagina)
    {
        var conversa = await BuscarConversaDaEmpresaAsync(conversaId);

        pagina = Math.Max(pagina, 1);
        tamanhoPagina = Math.Clamp(tamanhoPagina, 1, 200);

        var query = _db.Mensagens.AsNoTracking().Where(m => m.ConversaId == conversa.Id);
        var total = await query.CountAsync();

        var mensagens = await query
            .OrderByDescending(m => m.CreatedAt)
            .Skip((pagina - 1) * tamanhoPagina)
            .Take(tamanhoPagina)
            .ToListAsync();

        mensagens.Reverse();

        if (conversa.QuantidadeNaoLidas > 0)
        {
            conversa.QuantidadeNaoLidas = 0;

            // Zerar as não lidas e avisar o sistema externo de que o atendente leu são o mesmo fato:
            // os dois são gravados juntos.
            var avisoNaFila = await EnfileirarAvisoDeLeituraAsync(conversa);
            await _db.SaveChangesAsync();

            if (avisoNaFila)
            {
                _entregaSinal.Sinalizar();
            }
        }

        return new PagedResult<MensagemResponse>
        {
            Itens = mensagens.Select(ConversaMapper.MapMensagem).ToList(),
            Pagina = pagina,
            TamanhoPagina = tamanhoPagina,
            Total = total
        };
    }

    public async Task<MensagemResponse> EnviarMensagemAsync(Guid conversaId, EnviarMensagemRequest request)
    {
        var conversa = await BuscarConversaDaEmpresaAsync(conversaId);

        return conversa.Canal.Tipo switch
        {
            TipoCanal.WHATSAPP => await EnviarPeloWhatsappAsync(conversa, request.Texto),
            TipoCanal.CHAT_API => await EnviarPeloCanalDeApiAsync(conversa, request.Texto),
            _ => throw new ConflictAppException("Este canal ainda não permite responder pelo sistema.")
        };
    }

    public async Task<ConversaResponse> AtualizarResponsavelAsync(Guid conversaId, AtualizarResponsavelRequest request)
    {
        var conversa = await BuscarConversaDaEmpresaAsync(conversaId);

        if (request.ResponsavelUsuarioId is { } responsavelId)
        {
            // O responsável precisa ser um usuário ativo da mesma empresa da conversa.
            var usuarioValido = await _db.Usuarios.AsNoTracking()
                .AnyAsync(u => u.Id == responsavelId && u.EmpresaId == _currentUser.EmpresaId && u.Ativo);

            if (!usuarioValido)
            {
                throw new NotFoundAppException("Usuário não encontrado.");
            }
        }

        conversa.ResponsavelUsuarioId = request.ResponsavelUsuarioId;
        conversa.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync();
        return ConversaMapper.MapConversa(conversa);
    }

    public async Task<ConversaResponse> AtualizarStatusAsync(Guid conversaId, AtualizarStatusConversaRequest request)
    {
        var conversa = await BuscarConversaDaEmpresaAsync(conversaId);
        conversa.Status = request.Status;
        conversa.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync();
        return ConversaMapper.MapConversa(conversa);
    }

    /// <summary>WhatsApp (API oficial): o envio é feito na hora e a resposta já diz se deu certo.</summary>
    private async Task<MensagemResponse> EnviarPeloWhatsappAsync(Conversa conversa, string texto)
    {
        var contaDoCanal = conversa.Canal.WhatsappConta;
        var contaResolvida = conversa.Canal.Ativo && contaDoCanal is not null
            ? await _whatsappContaService.ResolverPorPhoneNumberIdAsync(contaDoCanal.PhoneNumberId)
            : null;

        // A conta usada no envio tem que ser exatamente a do canal desta conversa.
        if (contaResolvida is null || contaResolvida.Value.Conta.Id != contaDoCanal!.Id)
        {
            throw new ConflictAppException("O número de WhatsApp desta conversa está desconectado. Conecte o número novamente para responder.");
        }

        if (string.IsNullOrEmpty(conversa.Contato.Telefone))
        {
            throw new ConflictAppException("Este contato não tem telefone cadastrado.");
        }

        var telefoneDestino = conversa.Contato.Telefone.TrimStart('+');

        var agora = DateTimeOffset.UtcNow;
        var mensagem = NovaMensagemDeSaida(conversa, texto, agora);

        _db.Mensagens.Add(mensagem);
        await _db.SaveChangesAsync();

        try
        {
            var providerMessageId = await _whatsAppCloudApiClient.EnviarTextoAsync(
                contaResolvida.Value.Conta.PhoneNumberId, contaResolvida.Value.AccessToken, telefoneDestino, texto);

            mensagem.Status = StatusMensagem.ENVIADA;
            mensagem.ProviderMessageId = providerMessageId;
            mensagem.EnviadaEm = DateTimeOffset.UtcNow;

            // A prévia da conversa só reflete a mensagem depois de confirmado o envio —
            // uma falha não deve fazer parecer que aquela foi a última mensagem trocada.
            conversa.UltimaMensagemEm = agora;
            conversa.UltimaMensagemTexto = ConversaMapper.Previa(texto);
            conversa.UpdatedAt = agora;
        }
        catch (WhatsAppApiException)
        {
            mensagem.Status = StatusMensagem.FALHOU;
            await _db.SaveChangesAsync();
            throw;
        }

        await _db.SaveChangesAsync();

        var resposta = ConversaMapper.MapMensagem(mensagem);
        await AvisarNovaMensagemAsync(conversa.Id, resposta);
        return resposta;
    }

    /// <summary>
    /// Canal de API: a mensagem e a chamada ao sistema externo são gravadas juntas; quem envia é a
    /// fila de entregas. A mensagem fica "enviando" até a entrega dar certo ou esgotar as tentativas.
    /// </summary>
    private async Task<MensagemResponse> EnviarPeloCanalDeApiAsync(Conversa conversa, string texto)
    {
        if (!conversa.Canal.Ativo)
        {
            throw new ConflictAppException("Este canal está desativado. Ative o canal para responder.");
        }

        if (string.IsNullOrEmpty(conversa.Canal.ChatApi?.UrlSaidaProtegida))
        {
            throw new ConflictAppException("Configure o endereço do sistema externo nas configurações do canal para responder.");
        }

        if (string.IsNullOrEmpty(conversa.ProviderChatId))
        {
            throw new ConflictAppException("Esta conversa ainda não recebeu mensagens do sistema externo, então não há para quem responder.");
        }

        var atendente = await _db.Usuarios.AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == _currentUser.UsuarioId && u.EmpresaId == _currentUser.EmpresaId)
            ?? throw new UnauthorizedAppException("Sessão inválida.");

        var agora = DateTimeOffset.UtcNow;
        var mensagem = NovaMensagemDeSaida(conversa, texto, agora);

        _db.Mensagens.Add(mensagem);
        _db.IntegracaoEntregas.Add(new IntegracaoEntrega
        {
            EmpresaId = conversa.EmpresaId,
            Tipo = TipoIntegracaoEntrega.CHAT_API,
            CanalId = conversa.CanalId,
            ConversaId = conversa.Id,
            MensagemId = mensagem.Id,
            Evento = ChatApiEventoSaida.Texto,
            Corpo = ChatApiEventoSaida.MensagemDeTexto(atendente, conversa.ProviderChatId, mensagem.Id, texto, agora),
            Status = StatusIntegracaoEntrega.PENDENTE,
            ProximaTentativaEm = agora,
            CreatedAt = agora
        });

        await _db.SaveChangesAsync();
        _entregaSinal.Sinalizar();

        var resposta = ConversaMapper.MapMensagem(mensagem);
        await AvisarNovaMensagemAsync(conversa.Id, resposta);
        return resposta;
    }

    /// <summary>
    /// Avisa o sistema externo de que o atendente leu as mensagens do cliente (evento "seen").
    /// Devolve verdadeiro se um aviso entrou na fila; quem chama é que grava.
    /// </summary>
    private async Task<bool> EnfileirarAvisoDeLeituraAsync(Conversa conversa)
    {
        if (conversa.Canal.Tipo != TipoCanal.CHAT_API
            || !ConversaMapper.PodeEnviar(conversa.Canal)
            || string.IsNullOrEmpty(conversa.ProviderChatId))
        {
            return false;
        }

        var idDaUltimaMensagemDoCliente = await _db.Mensagens.AsNoTracking()
            .Where(m => m.ConversaId == conversa.Id && m.Direcao == DirecaoMensagem.ENTRADA && m.ProviderMessageId != null)
            .OrderByDescending(m => m.CreatedAt)
            .Select(m => m.ProviderMessageId)
            .FirstOrDefaultAsync();

        if (idDaUltimaMensagemDoCliente is null)
        {
            return false;
        }

        var atendente = await _db.Usuarios.AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == _currentUser.UsuarioId && u.EmpresaId == _currentUser.EmpresaId);

        if (atendente is null)
        {
            return false;
        }

        var agora = DateTimeOffset.UtcNow;
        _db.IntegracaoEntregas.Add(new IntegracaoEntrega
        {
            EmpresaId = conversa.EmpresaId,
            Tipo = TipoIntegracaoEntrega.CHAT_API,
            CanalId = conversa.CanalId,
            ConversaId = conversa.Id,
            Evento = ChatApiEventoSaida.Visto,
            Corpo = ChatApiEventoSaida.MensagemLida(atendente, conversa.ProviderChatId, idDaUltimaMensagemDoCliente),
            Status = StatusIntegracaoEntrega.PENDENTE,
            ProximaTentativaEm = agora,
            CreatedAt = agora
        });

        return true;
    }

    private Mensagem NovaMensagemDeSaida(Conversa conversa, string texto, DateTimeOffset agora) => new()
    {
        Id = Guid.NewGuid(),
        EmpresaId = conversa.EmpresaId,
        ConversaId = conversa.Id,
        Direcao = DirecaoMensagem.SAIDA,
        Tipo = TipoMensagem.TEXTO,
        Texto = texto,
        Status = StatusMensagem.ENVIANDO,
        EnviadaPorUsuarioId = _currentUser.UsuarioId,
        CreatedAt = agora
    };

    private Task AvisarNovaMensagemAsync(Guid conversaId, MensagemResponse mensagem) =>
        _hubContext.Clients.Group(ConversationsHub.GrupoDaEmpresa(_currentUser.EmpresaId))
            .SendAsync("novaMensagem", new { conversaId, mensagem });

    private IQueryable<Conversa> ConsultaDaEmpresa() => _db.Conversas
        .Include(c => c.Contato)
        .Include(c => c.Canal).ThenInclude(canal => canal.WhatsappConta)
        .Include(c => c.Canal).ThenInclude(canal => canal.ChatApi)
        .Where(c => c.EmpresaId == _currentUser.EmpresaId);

    private async Task<Conversa> BuscarConversaDaEmpresaAsync(Guid id)
    {
        var conversa = await ConsultaDaEmpresa().FirstOrDefaultAsync(c => c.Id == id);
        return conversa ?? throw new NotFoundAppException("Conversa não encontrada.");
    }
}

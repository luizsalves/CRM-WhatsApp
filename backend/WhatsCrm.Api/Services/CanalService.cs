using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using WhatsCrm.Api.Data;
using WhatsCrm.Api.DTOs;
using WhatsCrm.Api.Entities;
using WhatsCrm.Api.Exceptions;
using WhatsCrm.Api.Extensions;
using WhatsCrm.Api.Integrations;
using WhatsCrm.Api.Interfaces;

namespace WhatsCrm.Api.Services;

public class CanalService : ICanalService
{
    /// <summary>Caminho público do canal de API. O endereço completo é {caminho}/{chave}/{segredo}.</summary>
    public const string CaminhoChatApi = "/api/integracoes/chat";

    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;
    private readonly ICanalChatApiProtecao _protecao;
    private readonly IDestinoExternoValidator _validadorDeDestino;
    private readonly IntegracoesSettings _settings;

    public CanalService(
        AppDbContext db,
        ICurrentUserService currentUser,
        ICanalChatApiProtecao protecao,
        IDestinoExternoValidator validadorDeDestino,
        IOptions<IntegracoesSettings> settings)
    {
        _db = db;
        _currentUser = currentUser;
        _protecao = protecao;
        _validadorDeDestino = validadorDeDestino;
        _settings = settings.Value;
    }

    private bool PodeGerenciar =>
        _currentUser.Role is nameof(RoleUsuario.ADMINISTRADOR) or nameof(RoleUsuario.GESTOR);

    public async Task<IReadOnlyList<CanalResponse>> ListarAsync()
    {
        var canais = await ConsultaDaEmpresa()
            .AsNoTracking()
            .OrderBy(c => c.CreatedAt)
            .ToListAsync();

        return canais.Select(c => Mapear(c, comEnderecos: false)).ToList();
    }

    public async Task<CanalResponse> ObterAsync(Guid id)
    {
        var canal = await ConsultaDaEmpresa().AsNoTracking().FirstOrDefaultAsync(c => c.Id == id)
            ?? throw new NotFoundAppException("Canal não encontrado.");

        return Mapear(canal, comEnderecos: PodeGerenciar);
    }

    public async Task<CanalResponse> CriarChatApiAsync(CriarCanalChatApiRequest request)
    {
        ExigirGestao();

        var agora = DateTimeOffset.UtcNow;
        var token = SegredoIntegracao.GerarToken();

        var canal = new Canal
        {
            Id = Guid.NewGuid(),
            EmpresaId = _currentUser.EmpresaId,
            Tipo = TipoCanal.CHAT_API,
            Nome = NomeValido(request.Nome),
            Chave = SegredoIntegracao.GerarChave(),
            Ativo = true,
            CreatedAt = agora,
            UpdatedAt = agora
        };

        canal.ChatApi = new CanalChatApi
        {
            CanalId = canal.Id,
            TokenHash = SegredoIntegracao.Hash(token),
            TokenProtegido = _protecao.ProtegerToken(token),
            TokenGeradoEm = agora,
            UrlSaidaProtegida = ProtegerUrlSaida(request.UrlSaida)
        };

        _db.Canais.Add(canal);
        await _db.SaveChangesAsync();

        return Mapear(canal, comEnderecos: true);
    }

    public async Task<CanalResponse> AtualizarAsync(Guid id, AtualizarCanalRequest request)
    {
        ExigirGestao();

        var canal = await ConsultaDaEmpresa().FirstOrDefaultAsync(c => c.Id == id)
            ?? throw new NotFoundAppException("Canal não encontrado.");

        // Primeiro valida tudo; o canal só é alterado depois, para um erro não deixar mudança pela metade.
        var nome = NomeValido(request.Nome);
        var ativo = request.Ativo ?? canal.Ativo;
        string? urlSaidaProtegida = null;

        if (canal.Tipo == TipoCanal.CHAT_API)
        {
            urlSaidaProtegida = ProtegerUrlSaida(request.UrlSaida);
        }
        else if (!string.IsNullOrWhiteSpace(request.UrlSaida))
        {
            throw new ValidacaoAppException("Este tipo de canal não tem endereço de sistema externo.");
        }

        var agora = DateTimeOffset.UtcNow;

        canal.Nome = nome;
        canal.Ativo = ativo;
        canal.UpdatedAt = agora;

        if (canal.ChatApi is not null)
        {
            canal.ChatApi.UrlSaidaProtegida = urlSaidaProtegida;
        }

        // O webhook e o envio olham para a conta: canal e conta ficam sempre na mesma situação.
        if (canal.WhatsappConta is not null && canal.WhatsappConta.Ativo != ativo)
        {
            canal.WhatsappConta.Ativo = ativo;
            canal.WhatsappConta.UpdatedAt = agora;
        }

        await _db.SaveChangesAsync();

        return Mapear(canal, comEnderecos: true);
    }

    public async Task<CanalResponse> GerarNovoTokenAsync(Guid id)
    {
        ExigirGestao();

        var canal = await ConsultaDaEmpresa().FirstOrDefaultAsync(c => c.Id == id && c.Tipo == TipoCanal.CHAT_API);
        if (canal?.ChatApi is null)
        {
            throw new NotFoundAppException("Canal de API não encontrado.");
        }

        var agora = DateTimeOffset.UtcNow;
        var token = SegredoIntegracao.GerarToken();

        canal.ChatApi.TokenHash = SegredoIntegracao.Hash(token);
        canal.ChatApi.TokenProtegido = _protecao.ProtegerToken(token);
        canal.ChatApi.TokenGeradoEm = agora;
        canal.UpdatedAt = agora;

        await _db.SaveChangesAsync();

        return Mapear(canal, comEnderecos: true);
    }

    public async Task<PagedResult<EntregaResponse>> ListarEntregasAsync(Guid id, int pagina, int tamanhoPagina)
    {
        ExigirGestao();

        var canalExiste = await _db.Canais.AsNoTracking()
            .AnyAsync(c => c.Id == id && c.EmpresaId == _currentUser.EmpresaId);

        if (!canalExiste)
        {
            throw new NotFoundAppException("Canal não encontrado.");
        }

        pagina = Math.Max(pagina, 1);
        tamanhoPagina = Math.Clamp(tamanhoPagina, 1, 100);

        var consulta = _db.IntegracaoEntregas.AsNoTracking()
            .Where(e => e.EmpresaId == _currentUser.EmpresaId && e.CanalId == id);

        var total = await consulta.CountAsync();

        var entregas = await consulta
            .OrderByDescending(e => e.Id)
            .Skip((pagina - 1) * tamanhoPagina)
            .Take(tamanhoPagina)
            .ToListAsync();

        return new PagedResult<EntregaResponse>
        {
            Itens = entregas.Select(MapearEntrega).ToList(),
            Pagina = pagina,
            TamanhoPagina = tamanhoPagina,
            Total = total
        };
    }

    private IQueryable<Canal> ConsultaDaEmpresa() => _db.Canais
        .Include(c => c.WhatsappConta)
        .Include(c => c.ChatApi)
        .Where(c => c.EmpresaId == _currentUser.EmpresaId);

    private void ExigirGestao()
    {
        if (!PodeGerenciar)
        {
            throw new ForbiddenAppException("Somente administradores e gestores podem configurar canais.");
        }
    }

    private static string NomeValido(string? nome)
    {
        var limpo = nome?.Trim() ?? string.Empty;
        if (limpo.Length is 0 or > 100)
        {
            throw new ValidacaoAppException("Informe um nome de canal com até 100 caracteres.");
        }

        return limpo;
    }

    private string? ProtegerUrlSaida(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        var endereco = url.Trim();
        if (!_validadorDeDestino.UrlValida(endereco, out var erro))
        {
            throw new ValidacaoAppException(erro);
        }

        return _protecao.ProtegerUrlSaida(endereco);
    }

    private CanalResponse Mapear(Canal canal, bool comEnderecos) => new()
    {
        Id = canal.Id,
        Tipo = canal.Tipo,
        Nome = canal.Nome,
        Ativo = canal.Ativo,
        PodeEnviar = ConversaMapper.PodeEnviar(canal),
        CreatedAt = canal.CreatedAt,
        Whatsapp = canal.WhatsappConta is null
            ? null
            : new CanalWhatsappResponse
            {
                ContaId = canal.WhatsappConta.Id,
                NumeroExibicao = canal.WhatsappConta.NumeroExibicao
            },
        ChatApi = canal.ChatApi is null ? null : MapearChatApi(canal, canal.ChatApi, comEnderecos)
    };

    private CanalChatApiResponse MapearChatApi(Canal canal, CanalChatApi chatApi, bool comEnderecos)
    {
        var resposta = new CanalChatApiResponse
        {
            UrlSaidaConfigurada = !string.IsNullOrEmpty(chatApi.UrlSaidaProtegida),
            EnderecosVisiveis = comEnderecos
        };

        if (!comEnderecos)
        {
            return resposta;
        }

        resposta.SegredoGeradoEm = chatApi.TokenGeradoEm;

        var token = _protecao.RevelarToken(chatApi.TokenProtegido);
        if (token is null)
        {
            resposta.SegredoIlegivel = true;
        }
        else
        {
            var entrada = EnderecoPublico($"{CaminhoChatApi}/{canal.Chave}/{token}");
            resposta.UrlEntrada = entrada;
            resposta.UrlStatus = entrada + "/status";
        }

        if (resposta.UrlSaidaConfigurada)
        {
            resposta.UrlSaida = _protecao.RevelarUrlSaida(chatApi.UrlSaidaProtegida);
            resposta.UrlSaidaIlegivel = resposta.UrlSaida is null;
        }

        return resposta;
    }

    /// <summary>
    /// Com o endereço público configurado devolve a URL completa; sem ele, só o caminho,
    /// e a tela completa com o endereço em que o sistema está aberto.
    /// </summary>
    private string EnderecoPublico(string caminho)
    {
        var baseUrl = _settings.UrlPublicaBase?.Trim().TrimEnd('/');
        return string.IsNullOrEmpty(baseUrl) ? caminho : baseUrl + caminho;
    }

    private static EntregaResponse MapearEntrega(IntegracaoEntrega entrega) => new()
    {
        Id = entrega.Id,
        Evento = entrega.Evento,
        Status = entrega.Status,
        Tentativas = entrega.Tentativas,
        UltimoStatusHttp = entrega.UltimoStatusHttp,
        UltimoErro = entrega.UltimoErro,
        ConversaId = entrega.ConversaId,
        CreatedAt = entrega.CreatedAt,
        FinalizadaEm = entrega.FinalizadaEm,
        ProximaTentativaEm = entrega.Status == StatusIntegracaoEntrega.PENDENTE ? entrega.ProximaTentativaEm : null
    };
}

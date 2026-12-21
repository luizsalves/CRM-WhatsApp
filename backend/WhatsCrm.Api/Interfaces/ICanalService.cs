using WhatsCrm.Api.DTOs;

namespace WhatsCrm.Api.Interfaces;

public interface ICanalService
{
    /// <summary>Canais da empresa, sem nenhum endereço com segredo.</summary>
    Task<IReadOnlyList<CanalResponse>> ListarAsync();

    /// <summary>Detalhe do canal. Os endereços com segredo só vêm para Administrador e Gestor.</summary>
    Task<CanalResponse> ObterAsync(Guid id);

    Task<CanalResponse> CriarChatApiAsync(CriarCanalChatApiRequest request);
    Task<CanalResponse> AtualizarAsync(Guid id, AtualizarCanalRequest request);

    /// <summary>Troca o segredo do canal de API. O anterior deixa de valer na hora.</summary>
    Task<CanalResponse> GerarNovoTokenAsync(Guid id);

    Task<PagedResult<EntregaResponse>> ListarEntregasAsync(Guid id, int pagina, int tamanhoPagina);
}

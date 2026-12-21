using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WhatsCrm.Api.DTOs;
using WhatsCrm.Api.Entities;
using WhatsCrm.Api.Interfaces;

namespace WhatsCrm.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/canais")]
public class CanaisController : ControllerBase
{
    private const string Gestao = nameof(RoleUsuario.ADMINISTRADOR) + "," + nameof(RoleUsuario.GESTOR);

    private readonly ICanalService _canalService;

    public CanaisController(ICanalService canalService)
    {
        _canalService = canalService;
    }

    /// <summary>Canais da empresa. Não traz endereços com segredo.</summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<CanalResponse>>> Listar()
    {
        return Ok(await _canalService.ListarAsync());
    }

    /// <summary>Detalhe do canal. Os endereços com segredo só vêm para Administrador e Gestor.</summary>
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<CanalResponse>> Obter(Guid id)
    {
        return Ok(await _canalService.ObterAsync(id));
    }

    [HttpPost("chat-api")]
    [Authorize(Roles = Gestao)]
    public async Task<ActionResult<CanalResponse>> CriarChatApi([FromBody] CriarCanalChatApiRequest request)
    {
        var resultado = await _canalService.CriarChatApiAsync(request);
        return StatusCode(StatusCodes.Status201Created, resultado);
    }

    [HttpPut("{id:guid}")]
    [Authorize(Roles = Gestao)]
    public async Task<ActionResult<CanalResponse>> Atualizar(Guid id, [FromBody] AtualizarCanalRequest request)
    {
        return Ok(await _canalService.AtualizarAsync(id, request));
    }

    /// <summary>Troca o segredo do canal de API. O endereço anterior deixa de funcionar na hora.</summary>
    [HttpPost("{id:guid}/chat-api/novo-token")]
    [Authorize(Roles = Gestao)]
    public async Task<ActionResult<CanalResponse>> GerarNovoToken(Guid id)
    {
        return Ok(await _canalService.GerarNovoTokenAsync(id));
    }

    /// <summary>Últimas chamadas feitas ao sistema externo deste canal.</summary>
    [HttpGet("{id:guid}/entregas")]
    [Authorize(Roles = Gestao)]
    public async Task<ActionResult<PagedResult<EntregaResponse>>> ListarEntregas(
        Guid id, [FromQuery] int pagina = 1, [FromQuery] int tamanhoPagina = 20)
    {
        return Ok(await _canalService.ListarEntregasAsync(id, pagina, tamanhoPagina));
    }
}

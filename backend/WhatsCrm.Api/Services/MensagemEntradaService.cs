using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using WhatsCrm.Api.Data;
using WhatsCrm.Api.Entities;
using WhatsCrm.Api.Hubs;
using WhatsCrm.Api.Interfaces;

namespace WhatsCrm.Api.Services;

public class MensagemEntradaService : IMensagemEntradaService
{
    private readonly AppDbContext _db;
    private readonly IHubContext<ConversationsHub> _hubContext;

    public MensagemEntradaService(AppDbContext db, IHubContext<ConversationsHub> hubContext)
    {
        _db = db;
        _hubContext = hubContext;
    }

    public Task<bool> JaRecebidaAsync(Guid canalId, string providerMessageId)
    {
        // O id do provedor só é único dentro do canal: um sistema externo não pode
        // "ocupar" o id de uma mensagem de outro canal ou de outra empresa.
        return _db.Mensagens.AsNoTracking()
            .AnyAsync(m => m.ProviderMessageId == providerMessageId && m.Conversa.CanalId == canalId);
    }

    public async Task<Mensagem> RegistrarAsync(Canal canal, Contato contato, MensagemEntrada dados)
    {
        var agora = DateTimeOffset.UtcNow;
        var conversa = await ObterOuCriarConversaAsync(canal, contato, agora, dados.ProviderChatId);

        conversa.UltimaMensagemEm = dados.RecebidaEm;
        conversa.UltimaMensagemTexto = ConversaMapper.Previa(dados.Previa);
        conversa.QuantidadeNaoLidas++;
        conversa.UpdatedAt = agora;

        var mensagem = new Mensagem
        {
            Id = Guid.NewGuid(),
            EmpresaId = canal.EmpresaId,
            ConversaId = conversa.Id,
            ProviderMessageId = dados.ProviderMessageId,
            Direcao = DirecaoMensagem.ENTRADA,
            Tipo = dados.Tipo,
            Texto = dados.Texto,
            Status = StatusMensagem.RECEBIDA,
            RecebidaEm = dados.RecebidaEm,
            CreatedAt = agora,
            MidiaUrl = dados.MidiaUrl,
            MidiaNome = dados.MidiaNome,
            MidiaMime = dados.MidiaMime,
            MidiaTamanho = dados.MidiaTamanho
        };

        _db.Mensagens.Add(mensagem);
        await _db.SaveChangesAsync();

        await _hubContext.Clients.Group(ConversationsHub.GrupoDaEmpresa(canal.EmpresaId))
            .SendAsync("novaMensagem", new
            {
                conversaId = conversa.Id,
                mensagem = ConversaMapper.MapMensagem(mensagem)
            });

        return mensagem;
    }

    public async Task<Conversa> AbrirConversaAsync(Canal canal, Contato contato, string? providerChatId = null)
    {
        var agora = DateTimeOffset.UtcNow;
        var conversa = await ObterOuCriarConversaAsync(canal, contato, agora, providerChatId);
        await _db.SaveChangesAsync();
        return conversa;
    }

    private async Task<Conversa> ObterOuCriarConversaAsync(Canal canal, Contato contato, DateTimeOffset agora, string? providerChatId)
    {
        var conversa = await _db.Conversas
            .FirstOrDefaultAsync(c => c.ContatoId == contato.Id && c.CanalId == canal.Id);

        if (conversa is null)
        {
            conversa = new Conversa
            {
                Id = Guid.NewGuid(),
                EmpresaId = canal.EmpresaId,
                ContatoId = contato.Id,
                CanalId = canal.Id,
                ProviderChatId = providerChatId,
                Status = StatusConversa.ABERTA,
                UltimaMensagemEm = agora,
                QuantidadeNaoLidas = 0,
                CreatedAt = agora,
                UpdatedAt = agora
            };
            _db.Conversas.Add(conversa);
            return conversa;
        }

        if (conversa.Status == StatusConversa.RESOLVIDA)
        {
            conversa.Status = StatusConversa.ABERTA;
            conversa.UpdatedAt = agora;
        }

        // As respostas vão para quem falou por último nesta conversa.
        if (providerChatId is not null && conversa.ProviderChatId != providerChatId)
        {
            conversa.ProviderChatId = providerChatId;
            conversa.UpdatedAt = agora;
        }

        return conversa;
    }
}

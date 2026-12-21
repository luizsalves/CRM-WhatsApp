using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using WhatsCrm.Api.Data;
using WhatsCrm.Api.Entities;
using WhatsCrm.Api.Hubs;
using WhatsCrm.Api.Integrations.WhatsApp;
using WhatsCrm.Api.Interfaces;

namespace WhatsCrm.Api.Services;

public class WebhookProcessingService : IWebhookProcessingService
{
    private readonly AppDbContext _db;
    private readonly IMensagemEntradaService _mensagemEntradaService;
    private readonly IHubContext<ConversationsHub> _hubContext;
    private readonly ILogger<WebhookProcessingService> _logger;

    public WebhookProcessingService(
        AppDbContext db,
        IMensagemEntradaService mensagemEntradaService,
        IHubContext<ConversationsHub> hubContext,
        ILogger<WebhookProcessingService> logger)
    {
        _db = db;
        _mensagemEntradaService = mensagemEntradaService;
        _hubContext = hubContext;
        _logger = logger;
    }

    public async Task ProcessarAsync(string payloadJson)
    {
        var payload = JsonSerializer.Deserialize<WhatsAppWebhookPayload>(payloadJson);
        if (payload?.Entry is null)
        {
            return;
        }

        foreach (var entry in payload.Entry)
        {
            foreach (var change in entry.Changes ?? Enumerable.Empty<WebhookChange>())
            {
                var value = change.Value;
                var phoneNumberId = value?.Metadata?.PhoneNumberId;
                if (value is null || string.IsNullOrEmpty(phoneNumberId))
                {
                    continue;
                }

                var whatsappConta = await _db.WhatsappContas
                    .Include(w => w.Canal)
                    .FirstOrDefaultAsync(w => w.PhoneNumberId == phoneNumberId && w.Ativo);

                if (whatsappConta is null)
                {
                    _logger.LogWarning("Webhook recebido para phone_number_id {PhoneNumberId} sem WhatsappConta correspondente.", phoneNumberId);
                    continue;
                }

                foreach (var mensagemRecebida in value.Messages ?? Enumerable.Empty<WebhookMessage>())
                {
                    await ProcessarMensagemRecebidaAsync(whatsappConta, value, mensagemRecebida);
                }

                foreach (var status in value.Statuses ?? Enumerable.Empty<WebhookStatus>())
                {
                    await ProcessarStatusAsync(whatsappConta, status);
                }
            }
        }
    }

    private async Task ProcessarMensagemRecebidaAsync(WhatsappConta whatsappConta, WebhookValue value, WebhookMessage mensagemRecebida)
    {
        if (string.IsNullOrEmpty(mensagemRecebida.From) || string.IsNullOrEmpty(mensagemRecebida.Id))
        {
            return;
        }

        if (await _mensagemEntradaService.JaRecebidaAsync(whatsappConta.CanalId, mensagemRecebida.Id))
        {
            return;
        }

        var telefone = "+" + mensagemRecebida.From;
        var nomePerfil = value.Contacts?.FirstOrDefault(c => c.WaId == mensagemRecebida.From)?.Profile?.Name;
        var agora = DateTimeOffset.UtcNow;

        var contato = await _db.Contatos
            .FirstOrDefaultAsync(c => c.EmpresaId == whatsappConta.EmpresaId && c.Telefone == telefone);

        if (contato is null)
        {
            contato = new Contato
            {
                Id = Guid.NewGuid(),
                EmpresaId = whatsappConta.EmpresaId,
                Nome = string.IsNullOrWhiteSpace(nomePerfil) ? telefone : nomePerfil,
                Telefone = telefone,
                CreatedAt = agora,
                UpdatedAt = agora
            };
            _db.Contatos.Add(contato);
        }

        var textoMensagem = mensagemRecebida.Type == "text" ? mensagemRecebida.Text?.Body : $"[{mensagemRecebida.Type}]";

        await _mensagemEntradaService.RegistrarAsync(whatsappConta.Canal, contato, new MensagemEntrada(
            ProviderMessageId: mensagemRecebida.Id,
            Tipo: MapearTipo(mensagemRecebida.Type),
            Texto: textoMensagem,
            Previa: textoMensagem ?? string.Empty,
            RecebidaEm: ConverterTimestamp(mensagemRecebida.Timestamp) ?? agora));
    }

    private async Task ProcessarStatusAsync(WhatsappConta whatsappConta, WebhookStatus status)
    {
        if (string.IsNullOrEmpty(status.Id) || string.IsNullOrEmpty(status.Status))
        {
            return;
        }

        // Só mensagens do canal desta conta: o id do provedor não identifica a empresa sozinho.
        var mensagem = await _db.Mensagens
            .FirstOrDefaultAsync(m => m.ProviderMessageId == status.Id && m.Conversa.CanalId == whatsappConta.CanalId);
        if (mensagem is null)
        {
            return;
        }

        var novoStatus = status.Status.ToUpperInvariant() switch
        {
            "SENT" => StatusMensagem.ENVIADA,
            "DELIVERED" => StatusMensagem.ENTREGUE,
            "READ" => StatusMensagem.LIDA,
            "FAILED" => StatusMensagem.FALHOU,
            _ => (StatusMensagem?)null
        };

        if (novoStatus is null || !StatusMensagemRegras.PodeAvancar(mensagem.Status, novoStatus.Value))
        {
            return;
        }

        mensagem.Status = novoStatus.Value;
        if (novoStatus == StatusMensagem.LIDA)
        {
            mensagem.LidaEm = ConverterTimestamp(status.Timestamp) ?? DateTimeOffset.UtcNow;
        }

        await _db.SaveChangesAsync();

        await _hubContext.Clients.Group(ConversationsHub.GrupoDaEmpresa(whatsappConta.EmpresaId))
            .SendAsync("mensagemAtualizada", new
            {
                conversaId = mensagem.ConversaId,
                mensagem = ConversaMapper.MapMensagem(mensagem)
            });
    }

    private static TipoMensagem MapearTipo(string? tipo) => tipo switch
    {
        "text" => TipoMensagem.TEXTO,
        "image" => TipoMensagem.IMAGEM,
        "document" => TipoMensagem.DOCUMENTO,
        "audio" => TipoMensagem.AUDIO,
        "video" => TipoMensagem.VIDEO,
        "location" => TipoMensagem.LOCALIZACAO,
        _ => TipoMensagem.TEXTO
    };

    private static DateTimeOffset? ConverterTimestamp(string? timestampUnix)
    {
        if (string.IsNullOrEmpty(timestampUnix) || !long.TryParse(timestampUnix, NumberStyles.Integer, CultureInfo.InvariantCulture, out var segundos))
        {
            return null;
        }

        return DateTimeOffset.FromUnixTimeSeconds(segundos);
    }
}

using WhatsCrm.Api.Entities;

namespace WhatsCrm.Api.Interfaces;

/// <summary>Dados de uma mensagem recebida, já validados por quem conhece o formato do canal.</summary>
public record MensagemEntrada(
    string? ProviderMessageId,
    TipoMensagem Tipo,
    string? Texto,
    string Previa,
    DateTimeOffset RecebidaEm,
    string? MidiaUrl = null,
    string? MidiaNome = null,
    string? MidiaMime = null,
    long? MidiaTamanho = null,
    string? ProviderChatId = null);

/// <summary>
/// Caminho único de "mensagem recebida": conversa do contato no canal → mensagem → aviso em tempo real.
/// Usado por todos os canais (WhatsApp e canal de API).
/// </summary>
public interface IMensagemEntradaService
{
    /// <summary>Verdadeiro se o canal já tem uma mensagem com aquele id do provedor.</summary>
    Task<bool> JaRecebidaAsync(Guid canalId, string providerMessageId);

    /// <summary>
    /// Grava a mensagem na conversa do contato naquele canal (criando ou reabrindo a conversa),
    /// salva tudo o que estiver pendente no contexto e avisa a equipe.
    /// </summary>
    Task<Mensagem> RegistrarAsync(Canal canal, Contato contato, MensagemEntrada dados);

    /// <summary>Garante uma conversa aberta do contato no canal, sem criar mensagem, e salva.</summary>
    Task<Conversa> AbrirConversaAsync(Canal canal, Contato contato, string? providerChatId = null);
}

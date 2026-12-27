using WhatsCrm.Api.DTOs;
using WhatsCrm.Api.Entities;

namespace WhatsCrm.Api.Services;

/// <summary>Conversão única de entidades de conversa para as respostas da API e os avisos em tempo real.</summary>
public static class ConversaMapper
{
    public const int TamanhoMaximoPrevia = 200;

    public static MensagemResponse MapMensagem(Mensagem mensagem) => new()
    {
        Id = mensagem.Id,
        ConversaId = mensagem.ConversaId,
        Direcao = mensagem.Direcao,
        Tipo = mensagem.Tipo,
        Texto = mensagem.Texto,
        Status = mensagem.Status,
        EnviadaEm = mensagem.EnviadaEm,
        RecebidaEm = mensagem.RecebidaEm,
        LidaEm = mensagem.LidaEm,
        CreatedAt = mensagem.CreatedAt,
        EnviadaPorUsuarioId = mensagem.EnviadaPorUsuarioId,
        Midia = mensagem.MidiaUrl is null
            ? null
            : new MidiaResponse
            {
                Url = mensagem.MidiaUrl,
                Nome = mensagem.MidiaNome,
                Mime = mensagem.MidiaMime,
                Tamanho = mensagem.MidiaTamanho
            }
    };

    /// <summary>Exige a conversa carregada com Contato e Canal (com seus detalhes).</summary>
    public static ConversaResponse MapConversa(Conversa conversa) => new()
    {
        Id = conversa.Id,
        Contato = new ContatoResumoResponse
        {
            Id = conversa.Contato.Id,
            Nome = conversa.Contato.Nome,
            Telefone = conversa.Contato.Telefone
        },
        Canal = new CanalResumoResponse
        {
            Id = conversa.Canal.Id,
            Tipo = conversa.Canal.Tipo,
            Nome = conversa.Canal.Nome,
            PodeEnviar = PodeEnviar(conversa.Canal)
        },
        ResponsavelUsuarioId = conversa.ResponsavelUsuarioId,
        Status = conversa.Status,
        UltimaMensagemEm = conversa.UltimaMensagemEm,
        UltimaMensagemTexto = conversa.UltimaMensagemTexto,
        QuantidadeNaoLidas = conversa.QuantidadeNaoLidas
    };

    /// <summary>O canal consegue levar uma resposta do atendente até o contato?</summary>
    public static bool PodeEnviar(Canal canal) => canal.Ativo && canal.Tipo switch
    {
        TipoCanal.WHATSAPP => canal.WhatsappConta is { Ativo: true },
        TipoCanal.CHAT_API => !string.IsNullOrEmpty(canal.ChatApi?.UrlSaidaProtegida),
        _ => false
    };

    /// <summary>A prévia da conversa cabe em 200 caracteres no banco.</summary>
    public static string? Previa(string? texto)
    {
        if (string.IsNullOrEmpty(texto) || texto.Length <= TamanhoMaximoPrevia)
        {
            return texto;
        }

        return string.Concat(texto.AsSpan(0, TamanhoMaximoPrevia - 1), "…");
    }
}

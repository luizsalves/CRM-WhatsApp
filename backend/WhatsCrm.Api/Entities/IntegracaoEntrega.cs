namespace WhatsCrm.Api.Entities;

public enum TipoIntegracaoEntrega
{
    CHAT_API,
    WEBHOOK,
    BOT
}

public enum StatusIntegracaoEntrega
{
    PENDENTE,
    ENTREGUE,
    FALHOU
}

/// <summary>
/// Chamada HTTP do WhatsCRM para um sistema externo, guardada em fila até dar certo
/// ou esgotar as tentativas. É gravada na mesma transação do fato que a originou.
/// </summary>
public class IntegracaoEntrega
{
    public long Id { get; set; }
    public Guid EmpresaId { get; set; }
    public TipoIntegracaoEntrega Tipo { get; set; }
    public Guid? CanalId { get; set; }
    public Guid? DestinoId { get; set; }

    /// <summary>Define a ordem: entregas da mesma conversa saem uma de cada vez, da mais antiga para a mais nova.</summary>
    public Guid? ConversaId { get; set; }

    /// <summary>Mensagem cujo status depende do resultado desta entrega.</summary>
    public Guid? MensagemId { get; set; }

    public string Evento { get; set; } = string.Empty;

    /// <summary>O JSON exatamente como será enviado.</summary>
    public string Corpo { get; set; } = string.Empty;

    public StatusIntegracaoEntrega Status { get; set; } = StatusIntegracaoEntrega.PENDENTE;
    public int Tentativas { get; set; }
    public DateTimeOffset ProximaTentativaEm { get; set; }

    /// <summary>Reserva temporária de quem está enviando; expira sozinha se o processo cair no meio.</summary>
    public DateTimeOffset? ReservadaAte { get; set; }

    public int? UltimoStatusHttp { get; set; }
    public string? UltimoErro { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? FinalizadaEm { get; set; }
}

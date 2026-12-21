using System.ComponentModel.DataAnnotations;
using WhatsCrm.Api.Entities;

namespace WhatsCrm.Api.DTOs;

public class CanalResponse
{
    public Guid Id { get; set; }
    public TipoCanal Tipo { get; set; }
    public string Nome { get; set; } = string.Empty;
    public bool Ativo { get; set; }

    /// <summary>As respostas da equipe conseguem sair por este canal.</summary>
    public bool PodeEnviar { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Preenchido nos canais do tipo WHATSAPP.</summary>
    public CanalWhatsappResponse? Whatsapp { get; set; }

    /// <summary>Preenchido nos canais do tipo CHAT_API.</summary>
    public CanalChatApiResponse? ChatApi { get; set; }
}

public class CanalWhatsappResponse
{
    public Guid ContaId { get; set; }
    public string NumeroExibicao { get; set; } = string.Empty;
}

public class CanalChatApiResponse
{
    public bool UrlSaidaConfigurada { get; set; }

    /// <summary>
    /// Verdadeiro quando o usuário pode ver os endereços com segredo (Administrador e Gestor, no detalhe do canal).
    /// Falso: os três endereços abaixo vêm nulos.
    /// </summary>
    public bool EnderecosVisiveis { get; set; }

    /// <summary>Endereço que o sistema externo chama para entregar eventos. Contém o segredo do canal.</summary>
    public string? UrlEntrada { get; set; }

    /// <summary>Endereço que o sistema externo consulta para saber se há atendente online.</summary>
    public string? UrlStatus { get; set; }

    /// <summary>Endereço do sistema externo que recebe as respostas da equipe.</summary>
    public string? UrlSaida { get; set; }

    public DateTimeOffset? SegredoGeradoEm { get; set; }

    /// <summary>O segredo guardado não pôde ser lido: é preciso gerar um novo.</summary>
    public bool SegredoIlegivel { get; set; }

    /// <summary>O endereço de saída guardado não pôde ser lido: é preciso informá-lo de novo.</summary>
    public bool UrlSaidaIlegivel { get; set; }
}

public class CriarCanalChatApiRequest
{
    [Required(ErrorMessage = "O nome do canal é obrigatório.")]
    [MaxLength(100, ErrorMessage = "O nome do canal aceita até 100 caracteres.")]
    public string Nome { get; set; } = string.Empty;

    [MaxLength(2048, ErrorMessage = "O endereço aceita até 2048 caracteres.")]
    public string? UrlSaida { get; set; }
}

public class AtualizarCanalRequest
{
    [Required(ErrorMessage = "O nome do canal é obrigatório.")]
    [MaxLength(100, ErrorMessage = "O nome do canal aceita até 100 caracteres.")]
    public string Nome { get; set; } = string.Empty;

    [Required(ErrorMessage = "Informe se o canal está ativo.")]
    public bool? Ativo { get; set; }

    /// <summary>Somente no canal de API. Vazio remove o endereço de saída.</summary>
    [MaxLength(2048, ErrorMessage = "O endereço aceita até 2048 caracteres.")]
    public string? UrlSaida { get; set; }
}

public class EntregaResponse
{
    public long Id { get; set; }
    public string Evento { get; set; } = string.Empty;
    public StatusIntegracaoEntrega Status { get; set; }
    public int Tentativas { get; set; }
    public int? UltimoStatusHttp { get; set; }
    public string? UltimoErro { get; set; }
    public Guid? ConversaId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? FinalizadaEm { get; set; }

    /// <summary>Preenchido enquanto a entrega está pendente.</summary>
    public DateTimeOffset? ProximaTentativaEm { get; set; }
}

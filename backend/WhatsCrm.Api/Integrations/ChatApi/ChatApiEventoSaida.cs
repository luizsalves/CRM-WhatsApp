using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using WhatsCrm.Api.Entities;

namespace WhatsCrm.Api.Integrations.ChatApi;

/// <summary>
/// Monta os eventos que o WhatsCRM envia ao integrador (atendente → cliente), no mesmo
/// formato { sender, recipient, message } usado na entrada.
/// </summary>
public static class ChatApiEventoSaida
{
    public const string Texto = "text";
    public const string Visto = "seen";

    // Mantém acentos e demais letras como estão; continua escapando o que é sensível em HTML.
    private static readonly JsonSerializerOptions Opcoes = new()
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)
    };

    /// <summary>Mensagem de texto do atendente. O id é o da mensagem no WhatsCRM: é ele que volta no evento "seen".</summary>
    public static string MensagemDeTexto(Usuario atendente, string idDoClienteNoIntegrador, Guid mensagemId, string texto, DateTimeOffset data) =>
        JsonSerializer.Serialize(new
        {
            sender = Remetente(atendente),
            recipient = new { id = idDoClienteNoIntegrador },
            message = new
            {
                type = Texto,
                id = mensagemId.ToString(),
                date = data.ToUnixTimeSeconds(),
                text = texto
            }
        }, Opcoes);

    /// <summary>Aviso de que o atendente leu as mensagens do cliente até a mensagem informada.</summary>
    public static string MensagemLida(Usuario atendente, string idDoClienteNoIntegrador, string idDaMensagemDoCliente) =>
        JsonSerializer.Serialize(new
        {
            sender = Remetente(atendente),
            recipient = new { id = idDoClienteNoIntegrador },
            message = new { type = Visto, id = idDaMensagemDoCliente }
        }, Opcoes);

    private static object Remetente(Usuario atendente) => new
    {
        id = atendente.Numero.ToString(CultureInfo.InvariantCulture),
        name = atendente.Nome,
        email = atendente.Email
    };
}

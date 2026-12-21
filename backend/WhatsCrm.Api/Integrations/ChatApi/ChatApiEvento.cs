using System.Globalization;
using System.Text.Json;

namespace WhatsCrm.Api.Integrations.ChatApi;

/// <summary>
/// Evento recebido de um sistema externo pelo canal de API, no formato
/// { sender, recipient, message }. A leitura é tolerante: campos desconhecidos são ignorados
/// e um campo com tipo inesperado é tratado como ausente.
/// </summary>
public sealed class ChatApiEvento
{
    private const int ProfundidadeMaxima = 16;

    public string SenderId { get; private init; } = string.Empty;
    public string? SenderNome { get; private init; }
    public string? SenderTelefone { get; private init; }
    public string? SenderEmail { get; private init; }
    public string? SenderFoto { get; private init; }

    public string Tipo { get; private init; } = string.Empty;
    public string? MensagemId { get; private init; }
    public long? Data { get; private init; }
    public string? Texto { get; private init; }
    public string? Arquivo { get; private init; }
    public string? ArquivoNome { get; private init; }
    public string? ArquivoMime { get; private init; }
    public long? ArquivoTamanho { get; private init; }
    public double? Latitude { get; private init; }
    public double? Longitude { get; private init; }
    public IReadOnlyList<string> OpcoesEscolhidas { get; private init; } = Array.Empty<string>();

    /// <summary>Lê o corpo. Em caso de erro devolve nulo e a descrição, pronta para ser devolvida ao sistema externo.</summary>
    public static ChatApiEvento? Ler(string corpoJson, out string erro)
    {
        erro = string.Empty;

        JsonDocument documento;
        try
        {
            documento = JsonDocument.Parse(corpoJson, new JsonDocumentOptions { MaxDepth = ProfundidadeMaxima });
        }
        catch (JsonException)
        {
            erro = "O corpo da requisição não é um JSON válido.";
            return null;
        }

        using (documento)
        {
            try
            {
                return Extrair(documento.RootElement, out erro);
            }
            catch (InvalidOperationException)
            {
                // Texto com par substituto incompleto: o JSON é sintaticamente válido, mas o texto não é.
                erro = "O corpo contém texto com codificação inválida.";
                return null;
            }
        }
    }

    private static ChatApiEvento? Extrair(JsonElement raiz, out string erro)
    {
        erro = string.Empty;

        if (raiz.ValueKind != JsonValueKind.Object)
        {
            erro = "O corpo da requisição deve ser um objeto JSON.";
            return null;
        }

        if (!raiz.TryGetProperty("sender", out var sender) || sender.ValueKind != JsonValueKind.Object)
        {
            erro = "O campo sender é obrigatório.";
            return null;
        }

        var senderId = LerTextoOuNumero(sender, "id");
        if (string.IsNullOrWhiteSpace(senderId) || senderId.Length > 255)
        {
            erro = "O campo sender.id é obrigatório e aceita até 255 caracteres.";
            return null;
        }

        if (!raiz.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object)
        {
            erro = "O campo message é obrigatório.";
            return null;
        }

        var tipo = LerTexto(message, "type");
        if (string.IsNullOrWhiteSpace(tipo))
        {
            erro = "O campo message.type é obrigatório.";
            return null;
        }

        var mensagemId = LerTextoOuNumero(message, "id");
        if (mensagemId is { Length: > 500 })
        {
            erro = "O campo message.id aceita até 500 caracteres.";
            return null;
        }

        return new ChatApiEvento
        {
            SenderId = senderId,
            SenderNome = LerTexto(sender, "name"),
            SenderTelefone = LerTextoOuNumero(sender, "phone"),
            SenderEmail = LerTexto(sender, "email"),
            SenderFoto = LerTexto(sender, "photo"),
            Tipo = tipo.Trim().ToLowerInvariant(),
            MensagemId = string.IsNullOrWhiteSpace(mensagemId) ? null : mensagemId,
            Data = LerInteiro(message, "date"),
            Texto = LerTexto(message, "text"),
            Arquivo = LerTexto(message, "file"),
            ArquivoNome = LerTexto(message, "file_name"),
            ArquivoMime = LerTexto(message, "mime_type"),
            ArquivoTamanho = LerInteiro(message, "file_size"),
            Latitude = LerDecimal(message, "latitude"),
            Longitude = LerDecimal(message, "longitude"),
            OpcoesEscolhidas = LerOpcoes(message)
        };
    }

    private static IReadOnlyList<string> LerOpcoes(JsonElement message)
    {
        if (!message.TryGetProperty("keyboard", out var teclado) || teclado.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<string>();
        }

        var opcoes = new List<string>();
        foreach (var tecla in teclado.EnumerateArray())
        {
            if (tecla.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            // Mesma prioridade de exibição do protocolo: texto, depois título, depois id.
            var rotulo = LerTexto(tecla, "text") ?? LerTexto(tecla, "title") ?? LerTextoOuNumero(tecla, "id");
            if (!string.IsNullOrWhiteSpace(rotulo))
            {
                opcoes.Add(rotulo.Trim());
            }
        }

        return opcoes;
    }

    private static string? LerTexto(JsonElement objeto, string nome) =>
        objeto.TryGetProperty(nome, out var valor) && valor.ValueKind == JsonValueKind.String ? valor.GetString() : null;

    private static string? LerTextoOuNumero(JsonElement objeto, string nome)
    {
        if (!objeto.TryGetProperty(nome, out var valor))
        {
            return null;
        }

        return valor.ValueKind switch
        {
            JsonValueKind.String => valor.GetString(),
            JsonValueKind.Number => valor.GetRawText(),
            _ => null
        };
    }

    private static long? LerInteiro(JsonElement objeto, string nome)
    {
        if (!objeto.TryGetProperty(nome, out var valor))
        {
            return null;
        }

        if (valor.ValueKind == JsonValueKind.Number)
        {
            if (valor.TryGetInt64(out var inteiro))
            {
                return inteiro;
            }

            return valor.TryGetDouble(out var real) && real is >= long.MinValue and <= long.MaxValue ? (long)real : null;
        }

        return valor.ValueKind == JsonValueKind.String
            && long.TryParse(valor.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var deTexto)
            ? deTexto
            : null;
    }

    private static double? LerDecimal(JsonElement objeto, string nome)
    {
        if (!objeto.TryGetProperty(nome, out var valor))
        {
            return null;
        }

        if (valor.ValueKind == JsonValueKind.Number && valor.TryGetDouble(out var numero))
        {
            return numero;
        }

        return valor.ValueKind == JsonValueKind.String
            && double.TryParse(valor.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var deTexto)
            ? deTexto
            : null;
    }
}

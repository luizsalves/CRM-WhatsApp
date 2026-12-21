using WhatsCrm.Api.Data;
using WhatsCrm.Api.Entities;
using WhatsCrm.Api.Integrations;

namespace WhatsCrm.Api.Tests.TestUtils;

/// <summary>Cria registros de apoio para os testes. Quem chama é que salva o contexto.</summary>
public static class Semente
{
    public const string TokenPadrao = "segredo-do-canal-de-teste";
    public const string UrlSaidaPadrao = "https://integrador.exemplo.com/eventos";

    private static int _contador;

    private static int Proximo() => Interlocked.Increment(ref _contador);

    public static Usuario Usuario(
        AppDbContext db, Guid empresaId, long numero = 1, string nome = "Ana Souza",
        RoleUsuario role = RoleUsuario.ADMINISTRADOR, bool ativo = true)
    {
        var agora = DateTimeOffset.UtcNow;
        var usuario = new Usuario
        {
            Id = Guid.NewGuid(),
            EmpresaId = empresaId,
            Numero = numero,
            Nome = nome,
            Email = $"usuario{Proximo()}@teste.local",
            SenhaHash = "hash",
            Role = role,
            Ativo = ativo,
            CreatedAt = agora,
            UpdatedAt = agora
        };

        db.Usuarios.Add(usuario);
        return usuario;
    }

    /// <summary>Canal de API já com o segredo e o endereço de saída no formato do <see cref="FakeCanalChatApiProtecao"/>.</summary>
    public static Canal CanalChatApi(
        AppDbContext db, Guid empresaId, string token = TokenPadrao, string? urlSaida = UrlSaidaPadrao,
        bool ativo = true, string? chave = null, string nome = "Site")
    {
        var agora = DateTimeOffset.UtcNow;
        var canal = new Canal
        {
            Id = Guid.NewGuid(),
            EmpresaId = empresaId,
            Tipo = TipoCanal.CHAT_API,
            Nome = nome,
            Chave = chave ?? SegredoIntegracao.GerarChave(),
            Ativo = ativo,
            CreatedAt = agora,
            UpdatedAt = agora
        };

        canal.ChatApi = new CanalChatApi
        {
            CanalId = canal.Id,
            TokenHash = SegredoIntegracao.Hash(token),
            TokenProtegido = "t:" + token,
            TokenGeradoEm = agora,
            UrlSaidaProtegida = urlSaida is null ? null : "u:" + urlSaida
        };

        db.Canais.Add(canal);
        return canal;
    }

    public static Canal CanalWhatsapp(
        AppDbContext db, Guid empresaId, string phoneNumberId = "111222333", bool ativo = true,
        string numeroExibicao = "+55 11 90000-0001", string accessTokenCriptografado = "token")
    {
        var agora = DateTimeOffset.UtcNow;
        var canal = new Canal
        {
            Id = Guid.NewGuid(),
            EmpresaId = empresaId,
            Tipo = TipoCanal.WHATSAPP,
            Nome = numeroExibicao,
            Chave = SegredoIntegracao.GerarChave(),
            Ativo = ativo,
            CreatedAt = agora,
            UpdatedAt = agora
        };

        canal.WhatsappConta = new WhatsappConta
        {
            Id = Guid.NewGuid(),
            EmpresaId = empresaId,
            CanalId = canal.Id,
            Canal = canal,
            PhoneNumberId = phoneNumberId,
            WabaId = "waba-1",
            NumeroExibicao = numeroExibicao,
            AccessTokenCriptografado = accessTokenCriptografado,
            Ativo = ativo,
            CreatedAt = agora,
            UpdatedAt = agora
        };

        db.Canais.Add(canal);
        return canal;
    }

    public static Contato Contato(AppDbContext db, Guid empresaId, string nome = "Cliente", string? telefone = "+5511988887777")
    {
        var agora = DateTimeOffset.UtcNow;
        var contato = new Contato
        {
            Id = Guid.NewGuid(),
            EmpresaId = empresaId,
            Nome = nome,
            Telefone = telefone,
            CreatedAt = agora,
            UpdatedAt = agora
        };

        db.Contatos.Add(contato);
        return contato;
    }

    public static Conversa Conversa(
        AppDbContext db, Canal canal, Contato contato, string? providerChatId = "cliente-1",
        int naoLidas = 0, StatusConversa status = StatusConversa.ABERTA)
    {
        var agora = DateTimeOffset.UtcNow;
        var conversa = new Conversa
        {
            Id = Guid.NewGuid(),
            EmpresaId = canal.EmpresaId,
            ContatoId = contato.Id,
            Contato = contato,
            CanalId = canal.Id,
            Canal = canal,
            ProviderChatId = providerChatId,
            Status = status,
            UltimaMensagemEm = agora.AddMinutes(-10),
            UltimaMensagemTexto = "mensagem anterior",
            QuantidadeNaoLidas = naoLidas,
            CreatedAt = agora.AddMinutes(-10),
            UpdatedAt = agora.AddMinutes(-10)
        };

        db.Conversas.Add(conversa);
        return conversa;
    }

    public static Mensagem Mensagem(
        AppDbContext db, Conversa conversa, DirecaoMensagem direcao, string texto = "Olá",
        StatusMensagem? status = null, string? providerMessageId = null, DateTimeOffset? criadaEm = null)
    {
        var mensagem = new Mensagem
        {
            Id = Guid.NewGuid(),
            EmpresaId = conversa.EmpresaId,
            ConversaId = conversa.Id,
            Conversa = conversa,
            ProviderMessageId = providerMessageId,
            Direcao = direcao,
            Tipo = TipoMensagem.TEXTO,
            Texto = texto,
            Status = status ?? (direcao == DirecaoMensagem.ENTRADA ? StatusMensagem.RECEBIDA : StatusMensagem.ENVIANDO),
            CreatedAt = criadaEm ?? DateTimeOffset.UtcNow
        };

        db.Mensagens.Add(mensagem);
        return mensagem;
    }

    /// <summary>Entrega de canal de API ligada (ou não) a uma mensagem.</summary>
    public static IntegracaoEntrega Entrega(
        AppDbContext db, Conversa conversa, DateTimeOffset agora, Mensagem? mensagem = null,
        string evento = "text", string corpo = "{\"message\":{\"type\":\"text\"}}")
    {
        var entrega = new IntegracaoEntrega
        {
            EmpresaId = conversa.EmpresaId,
            Tipo = TipoIntegracaoEntrega.CHAT_API,
            CanalId = conversa.CanalId,
            ConversaId = conversa.Id,
            MensagemId = mensagem?.Id,
            Evento = evento,
            Corpo = corpo,
            Status = StatusIntegracaoEntrega.PENDENTE,
            ProximaTentativaEm = agora,
            CreatedAt = agora
        };

        db.IntegracaoEntregas.Add(entrega);
        return entrega;
    }
}

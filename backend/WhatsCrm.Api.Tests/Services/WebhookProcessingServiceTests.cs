using Microsoft.Extensions.Logging.Abstractions;
using WhatsCrm.Api.Data;
using WhatsCrm.Api.Entities;
using WhatsCrm.Api.Services;
using WhatsCrm.Api.Tests.TestUtils;

namespace WhatsCrm.Api.Tests.Services;

public class WebhookProcessingServiceTests
{
    private static string BuildPayloadJson(string phoneNumberId, string from, string profileName, string messageId, string texto)
    {
        return $$"""
        {
          "object": "whatsapp_business_account",
          "entry": [{
            "id": "waba-1",
            "changes": [{
              "field": "messages",
              "value": {
                "metadata": { "display_phone_number": "0000000000", "phone_number_id": "{{phoneNumberId}}" },
                "contacts": [{ "profile": { "name": "{{profileName}}" }, "wa_id": "{{from}}" }],
                "messages": [{
                  "from": "{{from}}",
                  "id": "{{messageId}}",
                  "timestamp": "1700000000",
                  "type": "text",
                  "text": { "body": "{{texto}}" }
                }]
              }
            }]
          }]
        }
        """;
    }

    private static string BuildStatusJson(string phoneNumberId, string messageId, string status)
    {
        return $$"""
        {
          "object": "whatsapp_business_account",
          "entry": [{
            "id": "waba-1",
            "changes": [{
              "field": "messages",
              "value": {
                "metadata": { "display_phone_number": "0000000000", "phone_number_id": "{{phoneNumberId}}" },
                "statuses": [{ "id": "{{messageId}}", "status": "{{status}}", "timestamp": "1700000100", "recipient_id": "5511988887777" }]
              }
            }]
          }]
        }
        """;
    }

    private static async Task<(AppDbContext Db, WhatsappConta Conta, Guid EmpresaId)> CriarContextoComContaAsync()
    {
        var db = DbContextFactory.CreateInMemory();
        var empresaId = Guid.NewGuid();

        var canal = Semente.CanalWhatsapp(db, empresaId);
        await db.SaveChangesAsync();

        return (db, canal.WhatsappConta!, empresaId);
    }

    private static WebhookProcessingService CriarService(AppDbContext db, FakeHubContext? hub = null)
    {
        hub ??= new FakeHubContext();
        return new WebhookProcessingService(db, new MensagemEntradaService(db, hub), hub, NullLogger<WebhookProcessingService>.Instance);
    }

    [Fact]
    public async Task ProcessarAsync_ComMensagemNova_CriaContatoConversaEMensagem()
    {
        var (db, conta, empresaId) = await CriarContextoComContaAsync();
        var service = CriarService(db);

        var payload = BuildPayloadJson(conta.PhoneNumberId, "5511988887777", "Cliente Novo", "wamid.AAA", "Ola");
        await service.ProcessarAsync(payload);

        Assert.Single(db.Contatos);
        Assert.Single(db.Conversas);
        Assert.Single(db.Mensagens);
        Assert.Equal("Cliente Novo", db.Contatos.Single().Nome);
        Assert.Equal(1, db.Conversas.Single().QuantidadeNaoLidas);

        // A conversa nasce no canal da conta e na empresa dona da conta.
        var conversa = db.Conversas.Single();
        Assert.Equal(conta.CanalId, conversa.CanalId);
        Assert.Equal(empresaId, conversa.EmpresaId);
        Assert.Equal(empresaId, db.Mensagens.Single().EmpresaId);
        Assert.Equal(empresaId, db.Contatos.Single().EmpresaId);
    }

    [Fact]
    public async Task ProcessarAsync_ComMesmoProviderMessageId_NaoDuplicaMensagem()
    {
        var (db, conta, _) = await CriarContextoComContaAsync();
        var service = CriarService(db);

        var payload = BuildPayloadJson(conta.PhoneNumberId, "5511988887777", "Cliente Novo", "wamid.AAA", "Ola");
        await service.ProcessarAsync(payload);
        await service.ProcessarAsync(payload);

        Assert.Single(db.Mensagens);
        Assert.Equal(1, db.Conversas.Single().QuantidadeNaoLidas);
    }

    [Fact]
    public async Task ProcessarAsync_ComSegundaMensagemDoMesmoContato_ReaproveitaConversa()
    {
        var (db, conta, _) = await CriarContextoComContaAsync();
        var service = CriarService(db);

        await service.ProcessarAsync(BuildPayloadJson(conta.PhoneNumberId, "5511988887777", "Cliente Novo", "wamid.AAA", "Ola"));
        await service.ProcessarAsync(BuildPayloadJson(conta.PhoneNumberId, "5511988887777", "Cliente Novo", "wamid.BBB", "Tudo bem?"));

        Assert.Single(db.Contatos);
        Assert.Single(db.Conversas);
        Assert.Equal(2, db.Mensagens.Count());
        Assert.Equal(2, db.Conversas.Single().QuantidadeNaoLidas);
        Assert.Equal("Tudo bem?", db.Conversas.Single().UltimaMensagemTexto);
    }

    [Fact]
    public async Task ProcessarAsync_ComPhoneNumberIdDesconhecido_NaoCriaNada()
    {
        var (db, _, _) = await CriarContextoComContaAsync();
        var service = CriarService(db);

        var payload = BuildPayloadJson("phone-number-inexistente", "5511988887777", "Cliente Novo", "wamid.AAA", "Ola");
        await service.ProcessarAsync(payload);

        Assert.Empty(db.Contatos);
        Assert.Empty(db.Conversas);
        Assert.Empty(db.Mensagens);
    }

    [Fact]
    public async Task ProcessarAsync_ComContaDesativada_NaoCriaNada()
    {
        var (db, conta, _) = await CriarContextoComContaAsync();
        conta.Ativo = false;
        conta.Canal.Ativo = false;
        await db.SaveChangesAsync();
        var service = CriarService(db);

        await service.ProcessarAsync(BuildPayloadJson(conta.PhoneNumberId, "5511988887777", "Cliente Novo", "wamid.AAA", "Ola"));

        Assert.Empty(db.Conversas);
        Assert.Empty(db.Mensagens);
    }

    [Fact]
    public async Task ProcessarAsync_MesmoIdDeMensagemEmDoisNumeros_CadaEmpresaRecebeASua()
    {
        using var db = DbContextFactory.CreateInMemory();
        var empresaA = Guid.NewGuid();
        var empresaB = Guid.NewGuid();
        var canalA = Semente.CanalWhatsapp(db, empresaA, phoneNumberId: "numero-a");
        var canalB = Semente.CanalWhatsapp(db, empresaB, phoneNumberId: "numero-b", numeroExibicao: "+55 11 90000-0002");
        await db.SaveChangesAsync();
        var service = CriarService(db);

        // O id que o provedor dá à mensagem não pode servir para uma empresa "apagar" a mensagem da outra.
        await service.ProcessarAsync(BuildPayloadJson("numero-a", "5511988887777", "Cliente", "wamid.IGUAL", "para A"));
        await service.ProcessarAsync(BuildPayloadJson("numero-b", "5511988887777", "Cliente", "wamid.IGUAL", "para B"));

        Assert.Equal(2, db.Mensagens.Count());
        Assert.Equal(2, db.Contatos.Count());

        var conversaA = db.Conversas.Single(c => c.EmpresaId == empresaA);
        var conversaB = db.Conversas.Single(c => c.EmpresaId == empresaB);
        Assert.Equal(canalA.Id, conversaA.CanalId);
        Assert.Equal(canalB.Id, conversaB.CanalId);
        Assert.Equal("para A", conversaA.UltimaMensagemTexto);
        Assert.Equal("para B", conversaB.UltimaMensagemTexto);
        Assert.Equal(empresaA, db.Mensagens.Single(m => m.ConversaId == conversaA.Id).EmpresaId);
        Assert.Equal(empresaB, db.Mensagens.Single(m => m.ConversaId == conversaB.Id).EmpresaId);
    }

    [Fact]
    public async Task ProcessarAsync_ComStatusDeLeitura_AtualizaAMensagemEnviada()
    {
        var (db, conta, empresaId) = await CriarContextoComContaAsync();
        var conversa = Semente.Conversa(db, conta.Canal, Semente.Contato(db, empresaId));
        var mensagem = Semente.Mensagem(db, conversa, DirecaoMensagem.SAIDA, status: StatusMensagem.ENVIADA, providerMessageId: "wamid.ENVIADA.1");
        await db.SaveChangesAsync();
        var hub = new FakeHubContext();
        var service = CriarService(db, hub);

        await service.ProcessarAsync(BuildStatusJson(conta.PhoneNumberId, "wamid.ENVIADA.1", "read"));

        Assert.Equal(StatusMensagem.LIDA, mensagem.Status);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1700000100), mensagem.LidaEm);
        Assert.Contains(hub.FakeClients.Grupo.Chamadas, c => c.Method == "mensagemAtualizada");
    }

    [Fact]
    public async Task ProcessarAsync_ComStatusForaDeOrdem_NaoVoltaOStatus()
    {
        var (db, conta, empresaId) = await CriarContextoComContaAsync();
        var conversa = Semente.Conversa(db, conta.Canal, Semente.Contato(db, empresaId));
        var mensagem = Semente.Mensagem(db, conversa, DirecaoMensagem.SAIDA, status: StatusMensagem.ENVIADA, providerMessageId: "wamid.ENVIADA.1");
        await db.SaveChangesAsync();
        var service = CriarService(db);

        await service.ProcessarAsync(BuildStatusJson(conta.PhoneNumberId, "wamid.ENVIADA.1", "read"));
        await service.ProcessarAsync(BuildStatusJson(conta.PhoneNumberId, "wamid.ENVIADA.1", "delivered"));
        await service.ProcessarAsync(BuildStatusJson(conta.PhoneNumberId, "wamid.ENVIADA.1", "failed"));

        Assert.Equal(StatusMensagem.LIDA, mensagem.Status);
    }

    [Fact]
    public async Task ProcessarAsync_ComStatusDeMensagemDeOutroNumero_NaoAlteraNada()
    {
        using var db = DbContextFactory.CreateInMemory();
        var empresaA = Guid.NewGuid();
        var empresaB = Guid.NewGuid();
        Semente.CanalWhatsapp(db, empresaA, phoneNumberId: "numero-a");
        var canalB = Semente.CanalWhatsapp(db, empresaB, phoneNumberId: "numero-b", numeroExibicao: "+55 11 90000-0002");
        var conversaB = Semente.Conversa(db, canalB, Semente.Contato(db, empresaB));
        var mensagemDeB = Semente.Mensagem(db, conversaB, DirecaoMensagem.SAIDA, status: StatusMensagem.ENVIADA, providerMessageId: "wamid.DE.B");
        await db.SaveChangesAsync();
        var hub = new FakeHubContext();
        var service = CriarService(db, hub);

        // O aviso chega pelo número da empresa A citando o id de uma mensagem da empresa B.
        await service.ProcessarAsync(BuildStatusJson("numero-a", "wamid.DE.B", "failed"));

        Assert.Equal(StatusMensagem.ENVIADA, mensagemDeB.Status);
        Assert.Empty(hub.FakeClients.Grupo.Chamadas);
    }
}

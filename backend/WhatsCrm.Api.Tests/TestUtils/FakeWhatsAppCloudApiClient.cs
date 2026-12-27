using WhatsCrm.Api.Exceptions;
using WhatsCrm.Api.Interfaces;

namespace WhatsCrm.Api.Tests.TestUtils;

public class FakeWhatsAppCloudApiClient : IWhatsAppCloudApiClient
{
    public List<(string PhoneNumberId, string AccessToken, string TelefoneDestino, string Texto)> Envios { get; } = new();

    public bool Falhar { get; set; }

    public Task<string> EnviarTextoAsync(string phoneNumberId, string accessToken, string telefoneDestino, string texto)
    {
        Envios.Add((phoneNumberId, accessToken, telefoneDestino, texto));

        if (Falhar)
        {
            throw new WhatsAppApiException("Falha simulada no envio.");
        }

        return Task.FromResult("wamid.ENVIADA." + Envios.Count);
    }
}

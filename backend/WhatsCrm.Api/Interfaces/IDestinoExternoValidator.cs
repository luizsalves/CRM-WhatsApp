using System.Net;

namespace WhatsCrm.Api.Interfaces;

public interface IDestinoExternoValidator
{
    /// <summary>Confere o formato do endereço e recusa destinos internos pelo nome. A mensagem de erro pode ser exibida ao usuário.</summary>
    bool UrlValida(string? url, out string erro);

    /// <summary>Confere o IP efetivamente conectado (depois da resolução de nomes).</summary>
    bool EnderecoPermitido(IPAddress endereco);
}

using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Options;
using WhatsCrm.Api.Extensions;
using WhatsCrm.Api.Interfaces;

namespace WhatsCrm.Api.Integrations.Saida;

/// <summary>
/// Decide se um endereço informado por uma empresa pode receber chamadas do servidor.
/// Impede que a fila de entregas seja usada para alcançar a rede interna (SSRF).
/// </summary>
public class DestinoExternoValidator : IDestinoExternoValidator
{
    private const int TamanhoMaximoUrl = 2048;

    private static readonly string[] SufixosInternos = { ".local", ".localhost", ".internal", ".lan", ".home", ".intranet" };

    private readonly IntegracoesSettings _settings;

    public DestinoExternoValidator(IOptions<IntegracoesSettings> settings)
    {
        _settings = settings.Value;
    }

    public bool UrlValida(string? url, out string erro)
    {
        erro = string.Empty;

        if (string.IsNullOrWhiteSpace(url) || url.Length > TamanhoMaximoUrl)
        {
            erro = "Informe um endereço válido com até 2048 caracteres.";
            return false;
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            erro = "O endereço informado não é válido.";
            return false;
        }

        var https = uri.Scheme == Uri.UriSchemeHttps;
        var http = uri.Scheme == Uri.UriSchemeHttp;
        if (!https && !(http && _settings.PermitirHttp))
        {
            erro = "O endereço precisa começar com https://.";
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            erro = "O endereço não pode conter usuário e senha.";
            return false;
        }

        if (_settings.PermitirRedeInterna)
        {
            return true;
        }

        if (!HostPermitido(uri))
        {
            erro = "O endereço precisa ser público: endereços internos e locais não são aceitos.";
            return false;
        }

        return true;
    }

    public bool EnderecoPermitido(IPAddress endereco) => _settings.PermitirRedeInterna || EnderecoPublico(endereco);

    private static bool HostPermitido(Uri uri)
    {
        if (uri.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6)
        {
            return IPAddress.TryParse(uri.Host.Trim('[', ']'), out var ip) && EnderecoPublico(ip);
        }

        var host = uri.IdnHost.TrimEnd('.').ToLowerInvariant();

        // Nome sem ponto é sempre interno: é assim que os serviços do Docker se enxergam (postgres, api, evolution).
        if (host.Length == 0 || !host.Contains('.') || host == "localhost")
        {
            return false;
        }

        return !SufixosInternos.Any(host.EndsWith);
    }

    /// <summary>Verdadeiro apenas para endereços roteáveis na internet.</summary>
    public static bool EnderecoPublico(IPAddress endereco)
    {
        if (endereco.IsIPv4MappedToIPv6)
        {
            endereco = endereco.MapToIPv4();
        }

        if (endereco.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = endereco.GetAddressBytes();
            return b[0] switch
            {
                0 => false,                                   // "esta rede"
                10 => false,                                  // privada
                100 when b[1] >= 64 && b[1] <= 127 => false,  // CGNAT
                127 => false,                                 // loopback
                169 when b[1] == 254 => false,                // link local (inclui metadados de nuvem)
                172 when b[1] >= 16 && b[1] <= 31 => false,   // privada
                192 when b[1] == 0 && b[2] == 0 => false,     // atribuições IETF
                192 when b[1] == 0 && b[2] == 2 => false,     // documentação
                192 when b[1] == 168 => false,                // privada
                198 when b[1] == 18 || b[1] == 19 => false,   // testes de desempenho
                198 when b[1] == 51 && b[2] == 100 => false,  // documentação
                203 when b[1] == 0 && b[2] == 113 => false,   // documentação
                >= 224 => false,                              // multicast e reservados
                _ => true
            };
        }

        if (endereco.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (endereco.Equals(IPAddress.IPv6None) || endereco.Equals(IPAddress.IPv6Any) || IPAddress.IsLoopback(endereco))
            {
                return false;
            }

            if (endereco.IsIPv6LinkLocal || endereco.IsIPv6SiteLocal || endereco.IsIPv6Multicast || endereco.IsIPv6UniqueLocal)
            {
                return false;
            }

            var b = endereco.GetAddressBytes();

            // ::/96 (IPv4 "compatível", em desuso): ::127.0.0.1 não pode passar por público.
            if (b.Take(12).All(x => x == 0))
            {
                return false;
            }

            // 2001:db8::/32 (documentação)
            if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0d && b[3] == 0xb8)
            {
                return false;
            }

            // 2001::/23 (atribuições de protocolo da IETF, inclui o túnel Teredo, que embute um IPv4).
            if (b[0] == 0x20 && b[1] == 0x01 && b[2] <= 0x01)
            {
                return false;
            }

            // 2002::/16 (túnel 6to4): vale o IPv4 embutido.
            if (b[0] == 0x20 && b[1] == 0x02)
            {
                return EnderecoPublico(new IPAddress(b.Skip(2).Take(4).ToArray()));
            }

            if (b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xff && b[3] == 0x9b)
            {
                // 64:ff9b::/96 (NAT64): vale o IPv4 embutido.
                if (b.Skip(4).Take(8).All(x => x == 0))
                {
                    return EnderecoPublico(new IPAddress(b.Skip(12).ToArray()));
                }

                // 64:ff9b:1::/48 (NAT64 de uso local).
                if (b[4] == 0x00 && b[5] == 0x01)
                {
                    return false;
                }
            }

            // 100::/64 (descarte).
            if (b[0] == 0x01 && b.Skip(1).Take(7).All(x => x == 0))
            {
                return false;
            }

            return true;
        }

        return false;
    }
}

using System.Net;
using System.Net.Sockets;
using WhatsCrm.Api.Interfaces;

namespace WhatsCrm.Api.Integrations.Saida;

/// <summary>
/// Abre a conexão TCP das chamadas de saída conferindo o IP depois da resolução de nomes.
/// É aqui que um nome público apontando para um IP interno é barrado.
/// </summary>
public static class ConexaoSegura
{
    public static SocketsHttpHandler CriarHandler(IDestinoExternoValidator validator) => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        ConnectTimeout = TimeSpan.FromSeconds(5),
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        ConnectCallback = (contexto, ct) => ConectarAsync(validator, contexto.DnsEndPoint, ct)
    };

    private static async ValueTask<Stream> ConectarAsync(IDestinoExternoValidator validator, DnsEndPoint destino, CancellationToken cancellationToken)
    {
        var enderecos = await Dns.GetHostAddressesAsync(destino.Host, cancellationToken);
        var permitidos = enderecos.Where(validator.EnderecoPermitido).ToArray();

        // Basta um endereço interno na resposta do DNS para recusar o destino inteiro.
        if (permitidos.Length == 0 || permitidos.Length != enderecos.Length)
        {
            throw new DestinoNaoPermitidoException();
        }

        Exception? ultimaFalha = null;
        foreach (var endereco in permitidos)
        {
            var socket = new Socket(endereco.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(endereco, destino.Port), cancellationToken);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (Exception ex) when (ex is SocketException or OperationCanceledException)
            {
                socket.Dispose();
                ultimaFalha = ex;
                if (ex is OperationCanceledException)
                {
                    throw;
                }
            }
        }

        throw ultimaFalha ?? new SocketException((int)SocketError.HostUnreachable);
    }
}

using System.Collections.Concurrent;
using WhatsCrm.Api.Interfaces;

namespace WhatsCrm.Api.Services;

/// <summary>
/// Presença em memória: vale para uma instância da API. Com mais de uma instância,
/// trocar por uma implementação que registre no banco (SPEC-015, regra 6).
/// </summary>
public class PresencaService : IPresencaService
{
    private readonly ConcurrentDictionary<string, (Guid EmpresaId, Guid UsuarioId)> _conexoes = new();

    public void Conectar(string connectionId, Guid empresaId, Guid usuarioId)
    {
        _conexoes[connectionId] = (empresaId, usuarioId);
    }

    public void Desconectar(string connectionId)
    {
        _conexoes.TryRemove(connectionId, out _);
    }

    public bool HaAtendenteOnline(Guid empresaId)
    {
        foreach (var conexao in _conexoes.Values)
        {
            if (conexao.EmpresaId == empresaId)
            {
                return true;
            }
        }

        return false;
    }
}

namespace WhatsCrm.Api.Interfaces;

/// <summary>Quem está com o sistema aberto agora (conexões com o hub de conversas).</summary>
public interface IPresencaService
{
    void Conectar(string connectionId, Guid empresaId, Guid usuarioId);
    void Desconectar(string connectionId);
    bool HaAtendenteOnline(Guid empresaId);
}

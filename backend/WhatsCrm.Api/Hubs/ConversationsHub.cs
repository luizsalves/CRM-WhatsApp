using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using WhatsCrm.Api.Interfaces;

namespace WhatsCrm.Api.Hubs;

[Authorize]
public class ConversationsHub : Hub
{
    private readonly ICurrentUserService _currentUser;
    private readonly IPresencaService _presenca;

    public ConversationsHub(ICurrentUserService currentUser, IPresencaService presenca)
    {
        _currentUser = currentUser;
        _presenca = presenca;
    }

    public static string GrupoDaEmpresa(Guid empresaId) => $"empresa-{empresaId}";

    public override async Task OnConnectedAsync()
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, GrupoDaEmpresa(_currentUser.EmpresaId));

        // Quem está com o sistema aberto conta como "equipe online" para os canais de API.
        _presenca.Conectar(Context.ConnectionId, _currentUser.EmpresaId, _currentUser.UsuarioId);

        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        _presenca.Desconectar(Context.ConnectionId);
        await base.OnDisconnectedAsync(exception);
    }
}

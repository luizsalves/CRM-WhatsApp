namespace WhatsCrm.Api.Entities;

/// <summary>O status de uma mensagem enviada só anda para a frente, mesmo que os avisos cheguem fora de ordem.</summary>
public static class StatusMensagemRegras
{
    public static bool PodeAvancar(StatusMensagem atual, StatusMensagem novo)
    {
        if (atual == novo || atual == StatusMensagem.RECEBIDA || novo == StatusMensagem.RECEBIDA)
        {
            return false;
        }

        // Uma falha pode ser informada depois de "enviada", mas nunca depois de entregue ou lida.
        if (novo == StatusMensagem.FALHOU)
        {
            return atual is StatusMensagem.ENVIANDO or StatusMensagem.ENVIADA;
        }

        return Ordem(novo) > Ordem(atual);
    }

    private static int Ordem(StatusMensagem status) => status switch
    {
        StatusMensagem.ENVIANDO => 0,
        StatusMensagem.FALHOU => 1,
        StatusMensagem.ENVIADA => 2,
        StatusMensagem.ENTREGUE => 3,
        StatusMensagem.LIDA => 4,
        _ => -1
    };
}

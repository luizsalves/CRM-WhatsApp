using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using WhatsCrm.Api.Data;
using WhatsCrm.Api.Entities;
using WhatsCrm.Api.Hubs;
using WhatsCrm.Api.Interfaces;

namespace WhatsCrm.Api.Services;

public class EntregaIntegracaoProcessor : IEntregaIntegracaoProcessor
{
    public const int TamanhoDoLote = 20;
    public const int EnviosEmParalelo = 4;

    /// <summary>Espera antes de cada nova tentativa. Esgotadas, a entrega falha.</summary>
    public static readonly IReadOnlyList<TimeSpan> EsperasEntreTentativas = new[]
    {
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(20),
        TimeSpan.FromSeconds(60)
    };

    // Maior que o pior caso de um lote (20 envios, 4 por vez, até 10 s cada), para a reserva
    // não vencer com o envio ainda em andamento.
    private static readonly TimeSpan DuracaoDaReserva = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan PrazoDeGuarda = TimeSpan.FromDays(30);

    private readonly AppDbContext _db;
    private readonly IIntegracaoHttpClient _http;
    private readonly ICanalChatApiProtecao _protecao;
    private readonly IHubContext<ConversationsHub> _hubContext;
    private readonly TimeProvider _tempo;
    private readonly ILogger<EntregaIntegracaoProcessor> _logger;

    public EntregaIntegracaoProcessor(
        AppDbContext db,
        IIntegracaoHttpClient http,
        ICanalChatApiProtecao protecao,
        IHubContext<ConversationsHub> hubContext,
        TimeProvider tempo,
        ILogger<EntregaIntegracaoProcessor> logger)
    {
        _db = db;
        _http = http;
        _protecao = protecao;
        _hubContext = hubContext;
        _tempo = tempo;
        _logger = logger;
    }

    private sealed record Destino(string? Url, string? Erro);

    private sealed record Resultado(int? StatusHttp, string? Erro, bool Definitivo)
    {
        public bool Sucesso => StatusHttp is >= 200 and <= 299;
    }

    public async Task<int> ProcessarLoteAsync(CancellationToken cancellationToken)
    {
        var agora = _tempo.GetUtcNow();

        // Uma mensagem só sai depois das mensagens anteriores da mesma conversa:
        // enquanto a mais antiga estiver pendente (inclusive aguardando nova tentativa), as seguintes esperam.
        // Eventos sem mensagem (como "seen") não esperam nem seguram ninguém.
        var candidatas = await _db.IntegracaoEntregas
            .Where(e => e.Tipo == TipoIntegracaoEntrega.CHAT_API
                && e.Status == StatusIntegracaoEntrega.PENDENTE
                && e.ProximaTentativaEm <= agora
                && (e.ReservadaAte == null || e.ReservadaAte < agora))
            .Where(e => e.MensagemId == null || !_db.IntegracaoEntregas.Any(anterior =>
                anterior.Tipo == TipoIntegracaoEntrega.CHAT_API
                && anterior.ConversaId == e.ConversaId
                && anterior.MensagemId != null
                && anterior.Status == StatusIntegracaoEntrega.PENDENTE
                && anterior.Id < e.Id))
            .OrderBy(e => e.Id)
            .Take(TamanhoDoLote)
            .ToListAsync(cancellationToken);

        if (candidatas.Count == 0)
        {
            return 0;
        }

        var reservadas = await ReservarAsync(candidatas, agora, cancellationToken);
        if (reservadas.Count == 0)
        {
            return 0;
        }

        var destinos = await CarregarDestinosAsync(reservadas, cancellationToken);
        var resultados = await EnviarAsync(reservadas, destinos, cancellationToken);

        foreach (var (entrega, resultado) in resultados)
        {
            await RegistrarResultadoAsync(entrega, resultado, cancellationToken);
        }

        return reservadas.Count;
    }

    public async Task<int> LimparAntigasAsync(CancellationToken cancellationToken)
    {
        var limite = _tempo.GetUtcNow() - PrazoDeGuarda;

        return await _db.IntegracaoEntregas
            .Where(e => e.Status != StatusIntegracaoEntrega.PENDENTE && e.FinalizadaEm != null && e.FinalizadaEm < limite)
            .ExecuteDeleteAsync(cancellationToken);
    }

    /// <summary>
    /// Marca cada entrega como "em envio" por um tempo. A reserva é o campo de concorrência:
    /// se outra instância reservou primeiro, a gravação falha e a entrega fica com ela.
    /// A reserva vence sozinha, então nada fica preso se o processo cair no meio do envio.
    /// </summary>
    private async Task<List<IntegracaoEntrega>> ReservarAsync(List<IntegracaoEntrega> candidatas, DateTimeOffset agora, CancellationToken cancellationToken)
    {
        // Em segundos inteiros, para o valor gravado ser exatamente o que fica em memória.
        var ate = DateTimeOffset.FromUnixTimeSeconds(agora.ToUnixTimeSeconds()) + DuracaoDaReserva;
        var reservadas = new List<IntegracaoEntrega>(candidatas.Count);

        foreach (var entrega in candidatas)
        {
            entrega.ReservadaAte = ate;
            try
            {
                await _db.SaveChangesAsync(cancellationToken);
                reservadas.Add(entrega);
            }
            catch (DbUpdateConcurrencyException)
            {
                Descartar(entrega);
            }
        }

        return reservadas;
    }

    private async Task<Dictionary<Guid, Destino>> CarregarDestinosAsync(List<IntegracaoEntrega> entregas, CancellationToken cancellationToken)
    {
        var canalIds = entregas.Where(e => e.CanalId is not null).Select(e => e.CanalId!.Value).Distinct().ToList();

        var canais = await _db.Canais.AsNoTracking()
            .Include(c => c.ChatApi)
            .Where(c => canalIds.Contains(c.Id))
            .ToListAsync(cancellationToken);

        var destinos = new Dictionary<Guid, Destino>();
        foreach (var canal in canais)
        {
            destinos[canal.Id] = ResolverDestino(canal);
        }

        return destinos;
    }

    private Destino ResolverDestino(Canal canal)
    {
        if (!canal.Ativo)
        {
            return new Destino(null, "O canal está desativado.");
        }

        if (string.IsNullOrEmpty(canal.ChatApi?.UrlSaidaProtegida))
        {
            return new Destino(null, "O canal está sem endereço do sistema externo.");
        }

        var url = _protecao.RevelarUrlSaida(canal.ChatApi.UrlSaidaProtegida);
        return url is null
            ? new Destino(null, "Não foi possível ler o endereço do sistema externo. Salve o endereço novamente no canal.")
            : new Destino(url, null);
    }

    private async Task<(IntegracaoEntrega Entrega, Resultado Resultado)[]> EnviarAsync(
        List<IntegracaoEntrega> entregas, Dictionary<Guid, Destino> destinos, CancellationToken cancellationToken)
    {
        using var vagas = new SemaphoreSlim(EnviosEmParalelo);

        var envios = entregas.Select(async entrega =>
        {
            var destino = entrega.CanalId is not null && destinos.TryGetValue(entrega.CanalId.Value, out var encontrado)
                ? encontrado
                : new Destino(null, "O canal desta entrega não existe mais.");

            if (destino.Url is null)
            {
                return (entrega, new Resultado(null, destino.Erro, Definitivo: true));
            }

            await vagas.WaitAsync(cancellationToken);
            try
            {
                var http = await _http.PostJsonAsync(destino.Url, entrega.Corpo, cancellationToken);
                return (entrega, new Resultado(http.StatusHttp, http.Erro, http.RecusaDefinitiva));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Uma falha inesperada em um envio não pode derrubar o lote: os outros já saíram
                // e precisam ter o resultado registrado. Esta entrega volta para nova tentativa.
                _logger.LogError(ex, "Falha inesperada ao enviar a entrega {EntregaId}.", entrega.Id);
                return (entrega, new Resultado(null, "Falha inesperada ao enviar.", Definitivo: false));
            }
            finally
            {
                vagas.Release();
            }
        });

        return await Task.WhenAll(envios);
    }

    private async Task RegistrarResultadoAsync(IntegracaoEntrega entrega, Resultado resultado, CancellationToken cancellationToken)
    {
        var agora = _tempo.GetUtcNow();

        entrega.Tentativas++;
        entrega.UltimoStatusHttp = resultado.StatusHttp;
        entrega.UltimoErro = Limitar(resultado.Erro, 300);
        entrega.ReservadaAte = null;

        if (resultado.Sucesso)
        {
            entrega.Status = StatusIntegracaoEntrega.ENTREGUE;
            entrega.FinalizadaEm = agora;
        }
        else if (resultado.Definitivo || entrega.Tentativas > EsperasEntreTentativas.Count)
        {
            entrega.Status = StatusIntegracaoEntrega.FALHOU;
            entrega.FinalizadaEm = agora;
        }
        else
        {
            entrega.ProximaTentativaEm = agora + EsperasEntreTentativas[entrega.Tentativas - 1];
        }

        Mensagem? mensagem = null;
        var mensagemMudou = false;

        if (entrega.MensagemId is not null && entrega.Status != StatusIntegracaoEntrega.PENDENTE)
        {
            mensagem = await _db.Mensagens
                .Include(m => m.Conversa)
                .FirstOrDefaultAsync(m => m.Id == entrega.MensagemId, cancellationToken);

            if (mensagem is not null)
            {
                mensagemMudou = AplicarNaMensagem(mensagem, resultado.Sucesso, agora);
            }
        }

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // A reserva venceu e outra instância assumiu esta entrega: vale o resultado dela.
            Descartar(entrega);
            if (mensagem is not null)
            {
                Descartar(mensagem.Conversa);
                Descartar(mensagem);
            }

            return;
        }

        if (mensagem is not null && mensagemMudou)
        {
            await _hubContext.Clients.Group(ConversationsHub.GrupoDaEmpresa(mensagem.EmpresaId))
                .SendAsync("mensagemAtualizada", new
                {
                    conversaId = mensagem.ConversaId,
                    mensagem = ConversaMapper.MapMensagem(mensagem)
                }, cancellationToken);
        }
    }

    /// <summary>Leva o resultado da entrega para a mensagem. Devolve verdadeiro se algo visível mudou.</summary>
    private static bool AplicarNaMensagem(Mensagem mensagem, bool sucesso, DateTimeOffset agora)
    {
        if (!sucesso)
        {
            if (!StatusMensagemRegras.PodeAvancar(mensagem.Status, StatusMensagem.FALHOU))
            {
                return false;
            }

            mensagem.Status = StatusMensagem.FALHOU;
            return true;
        }

        var mudou = false;

        // O aviso de leitura do cliente pode chegar antes deste resultado: nesse caso o status já está à frente.
        if (StatusMensagemRegras.PodeAvancar(mensagem.Status, StatusMensagem.ENVIADA))
        {
            mensagem.Status = StatusMensagem.ENVIADA;
            mudou = true;
        }

        if (mensagem.EnviadaEm is null)
        {
            mensagem.EnviadaEm = agora;
            mudou = true;
        }

        // A prévia da conversa só reflete a mensagem depois de confirmado o envio,
        // e nunca volta atrás de uma mensagem mais nova.
        var conversa = mensagem.Conversa;
        if (conversa.UltimaMensagemEm <= mensagem.CreatedAt)
        {
            conversa.UltimaMensagemEm = mensagem.CreatedAt;
            conversa.UltimaMensagemTexto = ConversaMapper.Previa(mensagem.Texto);
            conversa.UpdatedAt = agora;
        }

        return mudou;
    }

    private void Descartar(object entidade) => _db.Entry(entidade).State = EntityState.Detached;

    private static string? Limitar(string? texto, int tamanho) =>
        texto is { Length: var n } && n > tamanho ? texto[..tamanho] : texto;
}

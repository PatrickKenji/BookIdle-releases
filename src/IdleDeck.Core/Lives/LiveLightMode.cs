namespace IdleDeck.Core.Lives;

/// <summary>
/// Modo leve das lives de uma conta: assistir sem vídeo (página mínima que só avisa "estou assistindo"), medido em
/// 2026-12-05 na Kick: rende +10 igual ao player com ~22 MB contra ~290 MB. Como o site pode mudar a qualquer hora,
/// o saldo é a prova: no modo leve, um canal assistido que fica <c>semGanho</c> sem subir faz a conta voltar para a
/// página com vídeo; depois de <c>tentarDeNovo</c> o modo leve é tentado outra vez (com a receita que a página com
/// vídeo reaprendeu do site). O relógio de cada canal começa quando ele aparece, recomeça a cada ganho (ou quando o
/// saldo cai, porque a pessoa gastou pontos) e é esquecido quando o canal sai.
/// </summary>
public sealed class LiveLightMode(TimeSpan semGanho, TimeSpan tentarDeNovo, bool disponivel = true)
{
    private readonly Dictionary<string, (long Pontos, DateTime Desde)> _canais = [];
    private DateTime? _tentarEm;

    /// <summary>Assistir sem vídeo agora.</summary>
    public bool Light { get; private set; } = disponivel;

    /// <summary>
    /// Anota os saldos dos canais assistidos agora (null = não deu para ler). Devolve o motivo quando o modo muda
    /// (a conta deve reabrir as páginas no modo novo) ou null quando nada muda.
    /// </summary>
    public string? Observe(DateTime agora, IReadOnlyDictionary<string, long?> saldos)
    {
        if (!disponivel) return null;
        if (!Light)
        {
            if (_tentarEm is not { } quando || agora < quando) return null;
            Light = true;
            _canais.Clear();
            _tentarEm = null;
            Acompanhar(agora, saldos);
            return $"tentando de novo assistir sem vídeo (passaram {tentarDeNovo.TotalHours:0} h)";
        }

        foreach (var canal in _canais.Keys.Where(c => !saldos.ContainsKey(c)).ToList()) _canais.Remove(canal);
        foreach (var (canal, pontos) in saldos)
        {
            if (pontos is not { } p) continue;
            if (!_canais.TryGetValue(canal, out var antes) || p != antes.Pontos) { _canais[canal] = (p, agora); continue; }
            if (agora - antes.Desde < semGanho) continue;
            Light = false;
            _tentarEm = agora + tentarDeNovo;
            _canais.Clear();
            return $"{canal}: {(agora - antes.Desde).TotalMinutes:0} min sem pontos assistindo sem vídeo; voltando para a página com vídeo " +
                   $"(tenta sem vídeo de novo em {tentarDeNovo.TotalHours:0} h)";
        }
        return null;
    }

    private void Acompanhar(DateTime agora, IReadOnlyDictionary<string, long?> saldos)
    {
        foreach (var (canal, pontos) in saldos)
            if (pontos is { } p) _canais[canal] = (p, agora);
    }
}

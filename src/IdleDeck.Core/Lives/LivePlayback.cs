namespace IdleDeck.Core.Lives;

/// <summary>
/// Decide quando reabrir do zero a página de uma live que não mostra imagem. A primeira vez depois de
/// <see cref="Thresholds"/>[0] checagens seguidas sem imagem (abrir a live normalmente já leva duas ou três); se não
/// resolver, espera cada vez mais, para não ficar recarregando à toa um canal que não toca (ex.: live só para inscritos).
/// </summary>
public sealed class LivePlayback
{
    private static readonly int[] Thresholds = [4, 10, 30];
    private readonly Dictionary<string, (int Bad, int Reopens)> _state = [];

    /// <summary>Anota uma checagem do canal. <c>true</c> = reabrir a página agora.</summary>
    public bool Check(string channel, bool hasImage)
    {
        if (hasImage)
        {
            _state.Remove(channel);
            return false;
        }
        var (bad, reopens) = _state.GetValueOrDefault(channel);
        bad++;
        if (bad < Thresholds[Math.Min(reopens, Thresholds.Length - 1)])
        {
            _state[channel] = (bad, reopens);
            return false;
        }
        _state[channel] = (0, reopens + 1);
        return true;
    }

    /// <summary>Esquece os canais que não estão mais sendo assistidos.</summary>
    public void Keep(IReadOnlyCollection<string> watching)
    {
        foreach (var channel in _state.Keys.Where(c => !watching.Contains(c)).ToList()) _state.Remove(channel);
    }
}

using System.Text.Json;

namespace IdleDeck.Core.Hunt;

public enum HuntRisk { Seguro, Arriscado, UmHit }

/// <summary>Uma hunt no ranking de uma conta (valores por hora).</summary>
public record HuntLine(
    string Slug, string Nome, int Nivel, string? Regiao, bool Liberada, bool Atual, bool Inviavel,
    double KillsH, double LutaS, double XpPokemonH, double XpTreinadorH, double OuroH, double LiquidoH,
    double CustoPocoesH, double CustoRevivesH, double CustoBolasH, double PocoesH, double MortesH,
    HuntRisk Risco, double MaiorGolpePct, double DanoPorAbatePct, string? Golpe,
    bool Outland = false, double TokensH = 0, double FragmentosH = 0,
    IReadOnlyList<HuntPreyEfeito>? Prey = null, HuntSemPrey? SemPrey = null)
{
    /// <summary>O ganho de XP/h do prey nesta hunt (0,25 = +25%); null sem prey aqui ou sem base para comparar.</summary>
    public double? GanhoXpPrey => SemPrey is { Inviavel: false, XpPokemonH: > 0 } s && !Inviavel ? XpPokemonH / s.XpPokemonH - 1 : null;
}

/// <summary>
/// Um bônus do prey contra um pokémon selvagem: <c>dano</c> (+v% de dano nele), <c>defesa</c> (ele bate v% menos),
/// <c>captura</c> (+v% de chance) ou <c>spawn</c> (+v dele em cada onda). Cartela 0 ou 1; estrelas de 1 a 5.
/// </summary>
public record HuntPreyEfeito(int Cartela, int PokeId, string? Nome, string Bonus, int Est, double Valor);

/// <summary>A mesma hunt calculada sem o prey (para mostrar quanto ele rende).</summary>
public record HuntSemPrey(bool Inviavel, double XpPokemonH, double LiquidoH, double KillsH);

/// <summary>Um prey ativo na conta hoje, com as hunts onde o pokémon dele aparece (melhor XP/h primeiro).</summary>
public record HuntPrey(int Cartela, int PokeId, string? Nome, string Bonus, int Est, double Valor, IReadOnlyList<HuntPreyHunt> Hunts);

public record HuntPreyHunt(string Slug, string Nome, bool Liberada);

/// <summary>
/// O degrau de Outland em vigor na conta (o jogo poda o escolhido pelo nível), a chance de cada raro por abate já
/// multiplicada (degrau × Loot Boost), o degrau que o nível já libera quando a conta está num mais baixo, e o próximo.
/// </summary>
public record HuntOutland(
    int Tier, string Rotulo, double Mult, double ChanceBoss,
    double MultLoot = 1, IReadOnlyList<HuntOutlandRaro>? Raros = null,
    HuntOutlandDegrau? PeloNivel = null, HuntOutlandDegrau? Proximo = null);

/// <summary>Um drop raro da Outland: <c>boss</c>, <c>chave</c>, <c>shiny</c>, <c>bicicleta</c> ou <c>osso</c>, com a chance por abate.</summary>
public record HuntOutlandRaro(string Chave, string Nome, double Chance);

/// <summary>Um degrau da escada da Outland (a partir de que nível do treinador e quanto multiplica os raros).</summary>
public record HuntOutlandDegrau(int Tier, string Rotulo, double Mult, int Nivel);

/// <summary>
/// O pokémon em campo. <c>AoeFonte</c>: de onde vêm os alvos por golpe — <c>manual</c> (fixado no painel),
/// <c>medido</c> (na hunt atual), <c>media</c> (medido em outras hunts), <c>padrao</c> (palpite) ou <c>sem</c>.
/// </summary>
public record HuntPokemon(string? Nome, int Level, string[] Tipos, double HpMax, string? ZMove, bool Aoe, double AoeAlvos,
    string? AoeFonte = null, int AoeGolpes = 0, bool Desmoralizado = false);

/// <summary>Do abate ao golpe seguinte, medido na batalha da conta (null = ainda sem amostra: vale a regra do jogo).</summary>
public record HuntCaminhada(double? MedidaMs, int Amostras);

/// <summary>O que o script do /hunt manda de uma conta: um relatório ou um aviso.</summary>
public abstract record HuntMessage
{
    /// <summary>Lê o <c>data</c> de <c>{ module: 'hunt', data }</c>. Devolve null se não for reconhecível.</summary>
    public static HuntMessage? Parse(JsonElement data)
    {
        try
        {
            if (data.ValueKind != JsonValueKind.Object) return null;
            return Str(data, "tipo") switch
            {
                "status" => new HuntStatus(Str(data, "texto") ?? ""),
                "relatorio" => HuntReport.From(data),
                _ => null,
            };
        }
        catch (Exception e) when (e is InvalidOperationException or FormatException or KeyNotFoundException)
        {
            return null;
        }
    }

    internal static string? Str(JsonElement o, string nome) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    internal static double Num(JsonElement o, string nome) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;

    internal static bool Bool(JsonElement o, string nome) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.True;

    internal static bool Obj(JsonElement o, string nome, out JsonElement v) =>
        o.TryGetProperty(nome, out v) && v.ValueKind == JsonValueKind.Object;
}

public record HuntStatus(string Texto) : HuntMessage;

public record HuntReport(
    DateTime GeradoEm, string? VersaoJogo, int TreinadorLevel, HuntPokemon? Pokemon,
    double BonusXpPokemon, double BonusXpTreinador, string? BikeRaridade, string? Pocao, double Limiar,
    string? HuntAtual, IReadOnlyList<HuntLine> PorXp, IReadOnlyList<HuntLine> PorOuro,
    string? DiaSazonal = null, bool HeroiDoDia = false,
    int BuffGinasioPct = 0, HuntOutland? Outland = null, IReadOnlyList<HuntLine>? PorOutland = null,
    HuntCaminhada? Caminhada = null, IReadOnlyList<HuntPrey>? Prey = null) : HuntMessage
{
    /// <summary>O nome do tipo em português (o jogo manda em inglês: FIRE, WATER…).</summary>
    public static string TipoEmPortugues(string tipo) => tipo switch
    {
        "NORMAL" => Loc.T("Normal"), "FIRE" => Loc.T("Fogo"), "WATER" => Loc.T("Água"), "GRASS" => Loc.T("Planta"), "ELECTRIC" => Loc.T("Elétrico"),
        "ICE" => Loc.T("Gelo"), "FIGHTING" => Loc.T("Lutador"), "POISON" => Loc.T("Veneno"), "GROUND" => Loc.T("Terra"), "FLYING" => Loc.T("Voador"),
        "PSYCHIC" => Loc.T("Psíquico"), "BUG" => Loc.T("Inseto"), "ROCK" => Loc.T("Pedra"), "GHOST" => Loc.T("Fantasma"), "DRAGON" => Loc.T("Dragão"),
        "DARK" => Loc.T("Sombrio"), "STEEL" => Loc.T("Aço"), "FAIRY" => Loc.T("Fada"), _ => tipo,
    };

    internal static HuntReport? From(JsonElement d)
    {
        var porXp = Lines(d, "porXp");
        var porOuro = Lines(d, "porOuro");
        if (porXp is null || porOuro is null) return null;

        HuntPokemon? pokemon = null;
        if (Obj(d, "pokemon", out var p))
        {
            var tipos = p.TryGetProperty("tipos", out var t) && t.ValueKind == JsonValueKind.Array
                ? t.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToArray()
                : [];
            pokemon = new HuntPokemon(Str(p, "nome"), (int)Num(p, "level"), tipos, Num(p, "hpMax"), Str(p, "zMove"),
                Bool(p, "aoe"), Math.Max(1, Num(p, "aoeAlvos")), Str(p, "aoeFonte"), (int)Num(p, "aoeGolpes"), Bool(p, "desmoralizado"));
        }

        var gerado = Num(d, "geradoEm");
        Obj(d, "treinador", out var tr);
        Obj(d, "bonusXp", out var bonus);
        Obj(d, "bike", out var bike);
        return new HuntReport(
            gerado > 0 ? DateTimeOffset.FromUnixTimeMilliseconds((long)gerado).UtcDateTime : DateTime.UtcNow,
            Str(d, "versaoJogo"),
            (int)Num(tr, "level"),
            pokemon,
            Num(bonus, "pokemon"), Num(bonus, "treinador"),
            Str(bike, "raridade"),
            Str(d, "pocao"),
            Num(d, "limiar"),
            Str(d, "huntAtual"),
            porXp, porOuro,
            Str(d, "diaSazonal"), Bool(d, "heroiDoDia"),
            (int)Num(d, "buffGinasioPct"),
            Obj(d, "outland", out var o) ? LerOutland(o) : null,
            Lines(d, "porOutland") ?? [],
            Obj(d, "caminhada", out var cam)
                ? new HuntCaminhada(cam.TryGetProperty("medidaMs", out var ms) && ms.ValueKind == JsonValueKind.Number ? ms.GetDouble() : null,
                    (int)Num(cam, "amostras"))
                : null,
            Arr(d, "prey").Select(x => new HuntPrey((int)Num(x, "cartela"), (int)Num(x, "pokeId"), Str(x, "nome"), Str(x, "bonus") ?? "",
                (int)Num(x, "est"), Num(x, "valor"),
                Arr(x, "hunts").Select(h => new HuntPreyHunt(Str(h, "slug") ?? "", Str(h, "nome") ?? "", Bool(h, "liberada"))).ToList())).ToList());
    }

    private static HuntOutland LerOutland(JsonElement o)
    {
        var raros = o.TryGetProperty("raros", out var arr) && arr.ValueKind == JsonValueKind.Array
            ? arr.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object && Str(x, "chave") is not null)
                .Select(x => new HuntOutlandRaro(Str(x, "chave")!, Str(x, "nome") ?? "", Num(x, "chance"))).ToList()
            : [];
        var multLoot = Num(o, "multLoot");
        return new HuntOutland((int)Num(o, "tier"), Str(o, "rotulo") ?? "", Num(o, "mult"), Num(o, "chanceBoss"),
            multLoot > 0 ? multLoot : 1, raros, Degrau(o, "peloNivel"), Degrau(o, "proximo"));
    }

    private static HuntOutlandDegrau? Degrau(JsonElement o, string nome) =>
        Obj(o, nome, out var d) ? new HuntOutlandDegrau((int)Num(d, "tier"), Str(d, "rotulo") ?? "", Num(d, "mult"), (int)Num(d, "nivel")) : null;

    /// <summary>null quando o campo existe mas não é lista (mensagem inválida); vazio quando falta.</summary>
    private static List<HuntLine>? Lines(JsonElement d, string nome)
    {
        if (!d.TryGetProperty(nome, out var arr)) return [];
        if (arr.ValueKind != JsonValueKind.Array) return null;
        return arr.EnumerateArray().Where(l => l.ValueKind == JsonValueKind.Object).Select(l => new HuntLine(
            Str(l, "slug") ?? "", Str(l, "nome") ?? "", (int)Num(l, "nivel"), Str(l, "regiao"),
            Bool(l, "liberada"), Bool(l, "atual"), Bool(l, "inviavel"),
            Num(l, "killsH"), Num(l, "lutaS"), Num(l, "xpPokemonH"), Num(l, "xpTreinadorH"), Num(l, "ouroH"), Num(l, "liquidoH"),
            Num(l, "custoPocoesH"), Num(l, "custoRevivesH"), Num(l, "custoBolasH"), Num(l, "pocoesH"), Num(l, "mortesH"),
            Str(l, "risco") switch { "umHit" => HuntRisk.UmHit, "arriscado" => HuntRisk.Arriscado, _ => HuntRisk.Seguro },
            Num(l, "maiorGolpePct"), Num(l, "danoPorAbatePct"), Str(l, "golpe"),
            Bool(l, "outland"), Num(l, "tokensH"), Num(l, "fragmentosH"),
            Arr(l, "prey").Select(x => new HuntPreyEfeito((int)Num(x, "cartela"), (int)Num(x, "pokeId"), Str(x, "nome"), Str(x, "bonus") ?? "",
                (int)Num(x, "est"), Num(x, "valor"))).ToList(),
            Obj(l, "semPrey", out var sp) ? new HuntSemPrey(Bool(sp, "inviavel"), Num(sp, "xpPokemonH"), Num(sp, "liquidoH"), Num(sp, "killsH")) : null)).ToList();
    }

    /// <summary>Os objetos de uma lista (vazio quando falta ou não é lista).</summary>
    private static IEnumerable<JsonElement> Arr(JsonElement o, string nome) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(nome, out var a) && a.ValueKind == JsonValueKind.Array
            ? a.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object)
            : [];
}

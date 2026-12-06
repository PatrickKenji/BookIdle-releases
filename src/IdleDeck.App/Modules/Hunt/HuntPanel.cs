using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using IdleDeck.Core.Hunt;

namespace IdleDeck.App.Modules.Hunt;

/// <summary>
/// Painel do /hunt (aberto numa <see cref="ModuleWindow"/>): em cima, um card por conta do perfil selecionado
/// (pokémon em campo, melhor hunt por XP/h e por gold/h líquido); embaixo, o ranking completo da conta escolhida.
/// </summary>
public sealed class HuntPanel : DockPanel
{
    private static CultureInfo Br => Loc.Culture;

    /// <summary>Largura da barra de rolagem do tema: o cabeçalho desconta o mesmo espaço que as linhas.</summary>
    private const double LarguraBarra = 8;

    private enum TipoColuna { Texto, Numero }

    private readonly record struct Coluna(string Titulo, GridLength Largura, TipoColuna Tipo);

    private static readonly Coluna[] Colunas =
    [
        new(Loc.T("Hunt"), new GridLength(2.2, GridUnitType.Star), TipoColuna.Texto),
        new(Loc.T("Nv"), new GridLength(52), TipoColuna.Numero),
        new("XP/h", new GridLength(1, GridUnitType.Star), TipoColuna.Numero),
        new(Loc.T("Gold líq./h"), new GridLength(1, GridUnitType.Star), TipoColuna.Numero),
        new(Loc.T("Abates/h"), new GridLength(84), TipoColuna.Numero),
        new(Loc.T("s/abate"), new GridLength(68), TipoColuna.Numero),
        new(Loc.T("Poções/h"), new GridLength(76), TipoColuna.Numero),
        new(Loc.T("Risco"), new GridLength(98), TipoColuna.Texto),
        new(Loc.T("Golpe"), new GridLength(1.4, GridUnitType.Star), TipoColuna.Texto),
    ];

    private readonly HuntModule _modulo;
    private readonly IModuleHostServices _host;
    private readonly UniformGrid _cards = new() { Columns = 2, Margin = new Thickness(0, 0, 0, 4) };
    private readonly StackPanel _barra = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
    private readonly StackPanel _tituloCards = Titulo(Loc.T("melhor hunt por conta"));
    private readonly StackPanel _tituloRanking = Titulo(Loc.T("ranking da conta escolhida"));
    private readonly StackPanel _linhas = new();
    private readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Visible };
    private readonly Border _cabecalho;
    private int? _selecionada;
    private bool _porOuro;
    private bool _outland;
    private bool _bloqueadas;

    public HuntPanel(HuntModule modulo, IModuleHostServices host)
    {
        _modulo = modulo;
        _host = host;
        _cabecalho = Cabecalho();

        foreach (var fixo in new UIElement[] { _tituloCards, _cards, _tituloRanking, _barra, _cabecalho })
            SetDock(fixo, Dock.Top);
        foreach (var elemento in new UIElement[] { _tituloCards, _cards, _tituloRanking, _barra, _cabecalho })
            Children.Add(elemento);
        // O cabeçalho fica fora do ScrollViewer (para não sumir ao rolar), então desconta o vão real da barra.
        _scroll.Content = _linhas;
        _scroll.SizeChanged += (_, _) => AlinharCabecalho();
        _scroll.ScrollChanged += (_, e) => { if (e.ViewportWidthChange != 0) AlinharCabecalho(); };
        Children.Add(_scroll);
        Atualizar();
    }

    /// <summary>Mede o vão que a barra de rolagem ocupa e aplica no cabeçalho: as colunas casam em pixel.</summary>
    private void AlinharCabecalho()
    {
        if (_scroll.ViewportWidth <= 0 || _scroll.ActualWidth <= 0) return;
        var barra = _scroll.ActualWidth - _scroll.ViewportWidth;
        if (Math.Abs(_cabecalho.Margin.Right - barra) < 0.5) return;
        _cabecalho.Margin = new Thickness(0, 0, barra, 6);
    }

    private Brush Cor(string chave) => (Brush)Application.Current.Resources[chave];

    public void Atualizar()
    {
        var contas = _host.ContasDoPerfilSelecionado();
        if (_selecionada is null || !contas.Contains(_selecionada.Value)) _selecionada = contas.FirstOrDefault(c => _modulo.Ultimos.ContainsKey(c), contas.FirstOrDefault());

        _cards.Children.Clear();
        foreach (var id in contas) _cards.Children.Add(Card(id));
        _tituloCards.Visibility = contas.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        _barra.Children.Clear();
        _linhas.Children.Clear();
        if (_selecionada is not { } sel || !_modulo.Ultimos.TryGetValue(sel, out var u) || u.Mensagem is not HuntReport r)
        {
            MostrarRanking(false);
            _linhas.Children.Add(Texto(contas.Count == 0
                ? Loc.T("Nenhuma conta neste perfil.")
                : Loc.T("Abra o jogo nas contas e coloque um pokémon em campo: as hunts aparecem aqui."), muted: true));
            return;
        }

        MostrarRanking(true);
        _barra.Children.Add(Alternar("XP/h", !_outland && !_porOuro, () => { _outland = false; _porOuro = false; Atualizar(); }));
        _barra.Children.Add(Alternar(Loc.T("Gold/h líquido"), !_outland && _porOuro, () => { _outland = false; _porOuro = true; Atualizar(); }));
        _barra.Children.Add(Alternar(Loc.T("Outland (tokens)"), _outland, () => { _outland = true; Atualizar(); }));
        _cabecalho.Child = Grade(CelulasDoCabecalho(_outland));
        var bloq = new CheckBox { Content = Loc.T("mostrar bloqueadas"), IsChecked = _bloqueadas, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        bloq.Click += (_, _) => { _bloqueadas = bloq.IsChecked == true; Atualizar(); };
        _barra.Children.Add(bloq);
        if (r.Pokemon is { Aoe: true } pk) AdicionarAjusteAoe(sel, pk);
        _barra.Children.Add(Texto(_outland ? ResumoOutland(r) : Resumo(r), muted: true, margem: new Thickness(14, 0, 0, 0)));

        if (_outland) _linhas.Children.Add(BlocoOutland(r));
        var lista = (_outland ? r.PorOutland ?? [] : _porOuro ? r.PorOuro : r.PorXp).Where(l => _bloqueadas || l.Liberada).ToList();
        if (lista.Count == 0) _linhas.Children.Add(Texto(Loc.T("Nenhuma hunt liberada para o nível deste treinador."), muted: true));
        var raros = r.Outland?.Raros ?? [];
        for (var i = 0; i < lista.Count; i++) _linhas.Children.Add(LinhaDaHunt(lista[i], i, raros));
    }

    /// <summary>Sem relatório da conta escolhida não há tabela: some com o título, os filtros e o cabeçalho.</summary>
    private void MostrarRanking(bool visivel)
    {
        var v = visivel ? Visibility.Visible : Visibility.Collapsed;
        _tituloRanking.Visibility = v;
        _barra.Visibility = v;
        _cabecalho.Visibility = v;
    }

    private static string Resumo(HuntReport r)
    {
        var partes = new List<string> { Loc.T("bônus XP ×{0}", r.BonusXpPokemon.ToString("0.##", Br)) };
        if (r.BikeRaridade is { } bike) partes.Add(Loc.T("bike {0}", bike));
        if (r.Caminhada is { MedidaMs: { } ms }) partes.Add(Loc.T("do abate ao próximo golpe: {0} s (medido)", (ms / 1000).ToString("0.0", Br)));
        else if (r.Caminhada is { } cam) partes.Add(Loc.T("caminhada estimada (medindo: {0}/15)", cam.Amostras));
        if (r.Pokemon is { Desmoralizado: true }) partes.Add(Loc.T("Desmoralizado: −10% de dano"));
        partes.Add(r.Pocao is { } p ? Loc.T("poção: {0} (limiar {1:P0})", p, r.Limiar) : Loc.T("sem poção automática"));
        if (r.BuffGinasioPct > 0) partes.Add(Loc.T("pódio de ginásio +{0}%", r.BuffGinasioPct));
        if (r.DiaSazonal is { Length: > 0 } dia) partes.Add(Loc.T("dia sazonal: {0}", HuntReport.TipoEmPortugues(dia)) + (r.HeroiDoDia ? Loc.T(" (seu pokémon ×2)") : ""));
        foreach (var y in r.Prey ?? []) partes.Add(Loc.T("🎯 prey: {0}", TextoDoPrey(y.Nome, y.PokeId, y.Bonus, y.Est, y.Valor)));
        if (r.Prey is { Count: 0 }) partes.Add(Loc.T("sem prey hoje"));
        return string.Join(" · ", partes);
    }

    /// <summary>"Pikachu: +30% de dano ★3".</summary>
    private static string TextoDoPrey(string? nome, int pokeId, string bonus, int est, double valor)
    {
        var v = valor.ToString("0.##", Br);
        var efeito = bonus switch
        {
            "dano" => Loc.T("+{0}% de dano nele", v),
            "defesa" => Loc.T("−{0}% de dano dele", v),
            "captura" => Loc.T("+{0}% de captura", v),
            "spawn" => Loc.T("+{0} por onda", v),
            _ => bonus,
        };
        return $"{nome ?? "#" + pokeId}: {efeito} {new string('★', Math.Clamp(est, 0, 5))}";
    }

    /// <summary>"+12% XP/h com o prey" nesta hunt (ou o que o prey faz, quando não dá para comparar).</summary>
    private static string GanhoDoPrey(HuntLine l)
    {
        if (l.GanhoXpPrey is { } g)
            return Loc.T("prey nesta hunt: {0} XP/h ({1} → {2})", (g >= 0 ? "+" : "") + g.ToString("P0", Br),
                Compacto(l.SemPrey!.XpPokemonH), Compacto(l.XpPokemonH));
        if (l.SemPrey is { Inviavel: true } && !l.Inviavel) return Loc.T("prey nesta hunt: sem ele o pokémon não mata aqui");
        return Loc.T("prey nesta hunt (não muda XP nem gold)");
    }

    /// <summary>Na Outland toda hunt é nível 150: o que separa uma da outra é a velocidade de limpar. As chances vêm do degrau em vigor.</summary>
    private static string ResumoOutland(HuntReport r)
    {
        if (r.Outland is not { } o) return Loc.T("Outland: o jogo não mandou o degrau.");
        var melhor = r.PorOutland?.FirstOrDefault(l => l.Liberada && !l.Inviavel);
        var partes = new List<string> { Loc.T("{0} (×{1}) em vigor", o.Rotulo, Mult(o.Mult)) };
        if (o.MultLoot > 1) partes.Add(Loc.T("Loot Boost ×{0}", Mult(o.MultLoot)));
        if (melhor is { TokensH: > 0 }) partes.Add(Loc.T("melhor: 1 token a cada {0:0.#} h", 1 / melhor.TokensH));
        return string.Join(" · ", partes);
    }

    private static string Mult(double v) => v.ToString("0.##", Br);

    /// <summary>O nome do raro no idioma do app (o token tem nome próprio no jogo e fica igual).</summary>
    private static string NomeDoRaro(HuntOutlandRaro x) => x.Chave switch
    {
        "boss" => "Bronze Boss Token",
        "chave" => Loc.T("Fragmento de Chave"),
        "shiny" => Loc.T("Fragmento de Shiny Stone"),
        "bicicleta" => Loc.T("Fragmento de Bicicleta"),
        "osso" => Loc.T("Osso do Sacrifício"),
        _ => x.Nome,
    };

    /// <summary>"1 em 2.222" por abate.</summary>
    private static string UmEm(double chance) => chance > 0 ? Loc.T("1 em {0}", (1 / chance).ToString("N0", Br)) : "—";

    /// <summary>Quantos saem por hora: "2,4/h" quando passa de 1, senão "1 a cada 7,5 h" (ou em dias, quando passa de 2 dias).</summary>
    private static string Ritmo(double porHora)
    {
        if (porHora <= 0) return "—";
        if (porHora >= 1) return Loc.T("{0}/h", porHora.ToString("0.##", Br));
        var horas = 1 / porHora;
        return horas > 48 ? Loc.T("1 a cada {0} dias", (horas / 24).ToString("0.#", Br)) : Loc.T("1 a cada {0} h", horas.ToString("0.#", Br));
    }

    /// <summary>
    /// Em cima da lista da Outland: a chance de cada raro por abate e quanto sai na melhor hunt; o degrau que o nível
    /// do treinador já libera (quando a conta está num mais baixo) e o próximo degrau da escada.
    /// </summary>
    private StackPanel BlocoOutland(HuntReport r)
    {
        var painel = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        if (r.Outland is not { } o) return painel;
        var melhor = r.PorOutland?.FirstOrDefault(l => l.Liberada && !l.Inviavel);
        var raros = o.Raros ?? [];
        if (raros.Count > 0)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 6), HorizontalAlignment = HorizontalAlignment.Left };
            for (var c = 0; c < 3; c++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            void Celula(UIElement e, int linha, int coluna)
            {
                Grid.SetRow(e, linha);
                Grid.SetColumn(e, coluna);
                g.Children.Add(e);
            }
            var titulos = new[]
            {
                Loc.T("Drop da Outland"), Loc.T("Chance por abate"),
                melhor is null ? Loc.T("Na melhor hunt") : Loc.T("Na melhor hunt ({0})", melhor.Nome),
            };
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (var c = 0; c < titulos.Length; c++) Celula(Texto(titulos[c], muted: true, bold: true, margem: new Thickness(0, 0, 18, 2)), 0, c);
            for (var i = 0; i < raros.Count; i++)
            {
                var x = raros[i];
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Celula(Texto(NomeDoRaro(x), cor: x.Chave == "boss" ? "Orange" : null, margem: new Thickness(0, 0, 18, 1)), i + 1, 0);
                Celula(Texto(UmEm(x.Chance), margem: new Thickness(0, 0, 18, 1)), i + 1, 1);
                Celula(Texto(melhor is null ? "—" : Ritmo(melhor.KillsH * x.Chance), muted: true, margem: new Thickness(0, 0, 18, 1)), i + 1, 2);
            }
            painel.Children.Add(g);
        }
        var multipl = Loc.T("× {0} do degrau", Mult(o.Mult)) + (o.MultLoot > 1 ? Loc.T(" × {0} do Loot Boost", Mult(o.MultLoot)) : "");
        painel.Children.Add(Texto(Loc.T("Chances já multiplicadas: {0}.", multipl), muted: true));
        if (o.PeloNivel is { } p)
            painel.Children.Add(Texto(Loc.T("Seu nível ({0}) já libera a {1} (×{2}): troque na Outland do jogo para ter ×{3} nos raros.",
                r.TreinadorLevel.ToString("N0", Br), p.Rotulo, Mult(p.Mult), Mult(p.Mult / Math.Max(0.01, o.Mult))), cor: "Orange"));
        painel.Children.Add(o.Proximo is { } n
            ? Texto(Loc.T("Próximo degrau: {0} (×{1}) no nível {2}.", n.Rotulo, Mult(n.Mult), n.Nivel.ToString("N0", Br)), muted: true)
            : Texto(Loc.T("Seu nível já alcança o último degrau da Outland."), muted: true));
        return painel;
    }

    /// <summary>Alvos por golpe do TM AoE: o −/+ fixa à mão; "auto" volta ao medido na batalha da conta.</summary>
    private void AdicionarAjusteAoe(int contaId, HuntPokemon pk)
    {
        var alvos = (int)Math.Round(pk.AoeAlvos);
        _barra.Children.Add(Texto(Loc.T("AoE: alvos por golpe"), muted: true, margem: new Thickness(14, 0, 4, 0)));
        _barra.Children.Add(Botao("−", async () => await _modulo.DefinirAoeAsync(contaId, Math.Max(1, alvos - 1))));
        _barra.Children.Add(Texto(pk.AoeAlvos.ToString("0.#", Br), bold: true, margem: new Thickness(6, 0, 6, 0)));
        _barra.Children.Add(Botao("+", async () => await _modulo.DefinirAoeAsync(contaId, Math.Min(16, alvos + 1))));
        var fonte = pk.AoeFonte switch
        {
            "manual" => Loc.T("(fixado à mão)"),
            "medido" => Loc.T("(medido nesta hunt)"),
            "media" => Loc.T("(média medida em outras hunts)"),
            _ => Loc.T("(palpite, medindo: {0}/20 golpes)", pk.AoeGolpes),
        };
        _barra.Children.Add(Texto(fonte, muted: true, margem: new Thickness(6, 0, 0, 0)));
        if (pk.AoeFonte == "manual") _barra.Children.Add(Botao(Loc.T("auto"), async () => await _modulo.DefinirAoeAsync(contaId, 0)));
    }

    private Border Card(int contaId)
    {
        var nome = _host.NomeDaConta(contaId) ?? Loc.T("Conta");
        var corpo = new StackPanel();
        corpo.Children.Add(Texto(nome, bold: true));
        if (_modulo.Ultimos.TryGetValue(contaId, out var u) && u.Mensagem is HuntReport r)
        {
            var pk = r.Pokemon;
            var selos = new List<string>();
            if (pk?.ZMove is { } z) selos.Add($"Z-{z}");
            if (pk?.Aoe == true) selos.Add($"AoE×{pk.AoeAlvos.ToString("0.#", Br)}");
            if (r.BikeRaridade is { } b) selos.Add($"🚲 {b}");
            corpo.Children.Add(Texto(Loc.T("{0} · Nv {1}  {2}", pk?.Nome ?? "—", pk?.Level, string.Join(" ", selos)), muted: true));
            var xp = r.PorXp.FirstOrDefault(l => l.Liberada && !l.Inviavel);
            var ouro = r.PorOuro.FirstOrDefault(l => l.Liberada && !l.Inviavel);
            corpo.Children.Add(Texto(xp is null ? "XP: —" : Loc.T("★ XP: {0} · {1}/h", xp.Nome, Compacto(xp.XpPokemonH)), cor: "Yellow"));
            corpo.Children.Add(Texto(ouro is null ? "Gold: —" : Loc.T("💰 Gold: {0} · {1}/h", ouro.Nome, Compacto(ouro.LiquidoH)), cor: "Green"));
            var outland = r.PorOutland?.FirstOrDefault(l => l.Liberada && !l.Inviavel);
            if (outland is { TokensH: > 0 })
                corpo.Children.Add(Texto(Loc.T("🪙 Outland: {0} · {1:0.##} tokens/h", outland.Nome, outland.TokensH), cor: "Orange"));
            foreach (var p in r.Prey ?? [])
            {
                var onde = p.Hunts.FirstOrDefault(h => h.Liberada) ?? p.Hunts.FirstOrDefault();
                var linha = onde is null ? null : r.PorXp.FirstOrDefault(l => l.Slug == onde.Slug);
                var ganho = linha?.GanhoXpPrey is { } g ? $" ({(g >= 0 ? "+" : "")}{g.ToString("P0", Br)} XP/h)" : "";
                corpo.Children.Add(Texto(Loc.T("🎯 {0}", TextoDoPrey(p.Nome, p.PokeId, p.Bonus, p.Est, p.Valor))
                    + (onde is null ? Loc.T(" · em nenhuma hunt") : $" · {onde.Nome}{(onde.Liberada ? "" : " 🔒")}{ganho}"), cor: "Purple"));
            }
            corpo.Children.Add(Texto(u.Aviso ?? Loc.T("atualizado {0}", Idade(u.Recebido)), muted: true));
        }
        else if (u is { Mensagem: HuntStatus s })
        {
            corpo.Children.Add(Texto(TextoDoStatus(s.Texto), muted: true));
        }
        else
        {
            corpo.Children.Add(Texto(Loc.T("Esperando o jogo…"), muted: true));
        }

        var card = new Border
        {
            Style = (Style)Application.Current.Resources["ArcadeCard"],
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(0, 0, 8, 8),
            Cursor = Cursors.Hand,
            Child = corpo,
            BorderBrush = Cor(contaId == _selecionada ? "Purple" : "Outline"),
            Background = Cor(contaId == _selecionada ? "CardActive" : "Card"),
        };
        card.MouseLeftButtonUp += (_, _) => { _selecionada = contaId; Atualizar(); };
        return card;
    }

    /// <summary>Barra de títulos: mesma grade e mesmas larguras das linhas, descontando a barra de rolagem.</summary>
    private Border Cabecalho()
    {
        return new Border
        {
            Background = Cor("Pill"),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(6, 5, 6, 5),
            Margin = new Thickness(0, 0, LarguraBarra, 6),
            Child = Grade(CelulasDoCabecalho(false)),
        };
    }

    /// <summary>Na lista da Outland a coluna Nv (sempre 150) dá lugar ao token/h.</summary>
    private UIElement[] CelulasDoCabecalho(bool outland) => Colunas
        .Select((c, i) => Texto(outland && i == 1 ? Loc.T("Token/h") : c.Titulo, muted: true, bold: true, direita: c.Tipo == TipoColuna.Numero))
        .ToArray<UIElement>();

    /// <summary>Uma hunt do ranking. Linhas alternadas (zebra) para o olho não pular de linha.</summary>
    private Border LinhaDaHunt(HuntLine l, int indice, IReadOnlyList<HuntOutlandRaro> raros)
    {
        var nome = l.Nome + (l.Prey is { Count: > 0 } ? "  🎯" : "") + (l.Atual ? Loc.T("  ◀ aqui") : "") + (l.Liberada ? "" : "  🔒");
        var risco = l.Inviavel ? Loc.T("não mata") : l.Risco switch
        {
            HuntRisk.UmHit => Loc.T("⚠ 1 golpe mata"),
            HuntRisk.Arriscado => Loc.T("arriscado"),
            _ => Loc.T("seguro"),
        };
        var celulas = new UIElement[]
        {
            Texto(nome, bold: l.Atual),
            _outland
                ? Texto(l.Inviavel ? "—" : l.TokensH.ToString("0.##", Br), cor: "Orange", direita: true)
                : Texto(l.Nivel.ToString("N0", Br), muted: true, direita: true),
            Texto(l.Inviavel ? "—" : Compacto(l.XpPokemonH), cor: _porOuro ? null : "Yellow", direita: true),
            Texto(l.Inviavel ? "—" : Compacto(l.LiquidoH), cor: _porOuro ? "Green" : null, direita: true),
            Texto(l.Inviavel ? "—" : l.KillsH.ToString("N0", Br), direita: true),
            Texto(l.Inviavel ? "—" : l.LutaS.ToString("0.0", Br), direita: true),
            Texto(l.PocoesH > 0 ? l.PocoesH.ToString("0.#", Br) : "—", muted: true, direita: true),
            Texto(risco, cor: l.Inviavel || l.Risco == HuntRisk.UmHit ? "Err" : l.Risco == HuntRisk.Arriscado ? "Orange" : null),
            Texto(l.Golpe ?? "—", muted: true),
        };

        var zebra = indice % 2 == 0 ? Brushes.Transparent : Cor("Card");
        var borda = new Border
        {
            Background = zebra,
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(6, 3, 6, 3),
            Margin = new Thickness(0, 0, 0, 2),
            Child = Grade(celulas),
            Opacity = l.Liberada && !l.Inviavel ? 1 : 0.55,
        };
        borda.ToolTip = l.Inviavel ? Loc.T("O pokémon não consegue derrubar estes selvagens.")
            : l.Outland ? string.Join("\n", raros.Select(x => $"{NomeDoRaro(x)}: {Ritmo(l.KillsH * x.Chance)}"))
                + (raros.Count > 0 ? "\n" : "")
                + Loc.T("Gold bruto {0}/h − poções {1} − revives {2} − bolas {3}\nmaior golpe do selvagem {4:P0} do seu HP · mortes/h {5:0.##}",
                    Compacto(l.OuroH), Compacto(l.CustoPocoesH), Compacto(l.CustoRevivesH), Compacto(l.CustoBolasH), l.MaiorGolpePct, l.MortesH)
            : Loc.T("Gold bruto {0}/h − poções {1} − revives {2} − bolas {3}\nXP do treinador {4}/h · maior golpe do selvagem {5:P0} do seu HP · mortes/h {6:0.##}",
                Compacto(l.OuroH), Compacto(l.CustoPocoesH), Compacto(l.CustoRevivesH), Compacto(l.CustoBolasH),
                Compacto(l.XpTreinadorH), l.MaiorGolpePct, l.MortesH);
        if (l.Prey is { Count: > 0 } prey)
            borda.ToolTip = string.Join("\n", prey.Select(x => "🎯 " + TextoDoPrey(x.Nome, x.PokeId, x.Bonus, x.Est, x.Valor)))
                + "\n" + GanhoDoPrey(l) + "\n" + borda.ToolTip;
        // Realce ao passar o mouse (a zebra volta quando ele sai).
        var realce = Cor("Pill");
        borda.MouseEnter += (_, _) => borda.Background = realce;
        borda.MouseLeave += (_, _) => borda.Background = zebra;
        return borda;
    }

    private static Grid Grade(params UIElement[] celulas)
    {
        var g = new Grid();
        foreach (var coluna in Colunas) g.ColumnDefinitions.Add(new ColumnDefinition { Width = coluna.Largura });
        for (var i = 0; i < celulas.Length; i++)
        {
            Grid.SetColumn(celulas[i], i);
            g.Children.Add(celulas[i]);
        }
        return g;
    }

    private static StackPanel Titulo(string texto)
    {
        var painel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        painel.Children.Add(new TextBlock
        {
            Text = texto.ToUpperInvariant(),
            Style = (Style)Application.Current.Resources["SectionTitle"],
            Margin = new Thickness(0),
        });
        return painel;
    }

    private TextBlock Texto(string texto, bool muted = false, bool bold = false, string? cor = null, Thickness? margem = null, bool direita = false) => new()
    {
        Text = texto,
        FontSize = 12,
        FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
        Foreground = Cor(cor ?? (muted ? "Muted" : "Text")),
        TextTrimming = TextTrimming.CharacterEllipsis,
        TextAlignment = direita ? TextAlignment.Right : TextAlignment.Left,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = margem ?? new Thickness(0, 0, 6, 0),
    };

    private Button Alternar(string texto, bool ativo, Action aoClicar)
    {
        var b = new Button { Content = texto, Style = (Style)Application.Current.Resources[ativo ? "ArcadeSelectedButton" : "ArcadeButton"] };
        b.Click += (_, _) => aoClicar();
        return b;
    }

    private static Button Botao(string texto, Func<Task> aoClicar)
    {
        var b = new Button { Content = texto, Padding = new Thickness(9, 1, 9, 1), Margin = new Thickness(0) };
        b.Click += async (_, _) => await aoClicar();
        return b;
    }

    /// <summary>900 mil, 1,2 mi, 3,4 bi — como o jogo mostra números grandes.</summary>
    public static string Compacto(double v)
    {
        var a = Math.Abs(v);
        return a switch
        {
            >= 1e9 => (v / 1e9).ToString("0.#", Br) + Loc.T(" bi"),
            >= 1e6 => (v / 1e6).ToString("0.#", Br) + Loc.T(" mi"),
            >= 1e3 => (v / 1e3).ToString("0.#", Br) + Loc.T(" mil"),
            _ => v.ToString("0", Br),
        };
    }

    /// <summary>Os avisos vêm em português do script da página do jogo; os que levam um detalhe no fim se reconhecem pelo começo.</summary>
    private static string TextoDoStatus(string texto)
    {
        if (texto == "Coloque um pokémon em campo") return Loc.T("Coloque um pokémon em campo");
        if (texto == "Esperando o jogo conectar…") return Loc.T("Esperando o jogo conectar…");
        if (texto.StartsWith("Não consegui ler o estado do jogo (estado-delta): ", StringComparison.Ordinal))
            return Loc.T("Não consegui ler o estado do jogo (estado-delta): {0}", texto["Não consegui ler o estado do jogo (estado-delta): ".Length..]);
        if (texto.StartsWith("Erro no cálculo: ", StringComparison.Ordinal))
            return Loc.T("Erro no cálculo: {0}", texto["Erro no cálculo: ".Length..]);
        return texto;
    }

    private static string Idade(DateTime quando)
    {
        var s = (DateTime.Now - quando).TotalSeconds;
        return s < 60 ? Loc.T("agora") : s < 3600 ? Loc.T("há {0:0} min", s / 60) : Loc.T("há {0:0} h", s / 3600);
    }
}

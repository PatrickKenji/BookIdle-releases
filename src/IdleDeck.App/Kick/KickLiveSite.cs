using System.Net.Http;
using IdleDeck.App.Browser;
using IdleDeck.App.Lives;
using IdleDeck.Core.Kick;
using Microsoft.Web.WebView2.Core;

namespace IdleDeck.App.Kick;

/// <summary>
/// As lives da Kick. Modo leve (padrão, provado em 2026-12-05): a página mínima (<see cref="MinimaScript"/>), a ficha do
/// canal em kick.com, que só faz a conexão de espectador e avisa "estou assistindo" — rende +10 igual ao player, com
/// ~22 MB em vez de ~290 MB. Se o saldo parar de subir, o <see cref="LiveWatcher"/> volta para a página normal do canal
/// (kick.com/canal, muda, vídeo tocando), cujo "ouvido" (<see cref="EscutaScript"/>) reaprende como o site pede o token
/// e avisa (<see cref="KickReceita"/>) para a próxima tentativa sem vídeo.
/// Ao vivo vem da API pública da Kick; o saldo, com a sessão da conta (<see cref="KickApi"/>).
/// </summary>
public sealed class KickLiveSite : ILiveSite
{
    public string Name => "Kick";
    public int PageWidth => 480;
    public int PageHeight => 270;

    public bool SupportsLight => Environment.GetEnvironmentVariable("BOOKIDLE_KICK_LEVE") != "0";

    /// <summary>Leve: só a ficha do canal (página mínima, sem o site). Normal: a página do canal com o player.</summary>
    public string PageUrl(string channel, bool light) => light
        ? $"https://kick.com/api/v2/channels/{Uri.EscapeDataString(channel.ToLowerInvariant())}/info"
        : "https://kick.com/" + channel;

    private readonly Dictionary<string, long?> _saldos = [];
    public IReadOnlyDictionary<string, long?> Balances => _saldos;

    /// <summary>
    /// Embrulha o WebSocket da página: o que vai e vem de *.kick.com continua igual, e um resumo vai para o app.
    /// Nunca manda o token nem o conteúdo: só tipos, nomes de evento, nomes de campo e tempos.
    /// </summary>
    private const string EscutaScript = """
        (() => {
          // na página mínima não há o que ouvir: o pedido e a conexão são os nossos (ela mesma anota o que importa)
          if (window.top !== window || window.__bookidleEscuta || /^\/api\/v2\/channels\/[^/]+\/info\/?$/i.test(location.pathname)) return;
          window.__bookidleEscuta = true;
          const enviar = (texto) => { try { window.chrome.webview.postMessage(JSON.stringify({ escutaKick: String(texto).slice(0, 400) })); } catch {} };
          const receita = (o) => { try { window.chrome.webview.postMessage(JSON.stringify({ receitaKick: o })); } catch {} };
          const ultimo = new Map();
          const contagem = new Map();
          const campos = (o) => (o && typeof o === 'object' ? Object.keys(o).sort().join(',') : typeof o);
          function resumo(dados) {
            let m; try { m = JSON.parse(dados); } catch { return { chave: 'nao-json', texto: `texto de ${String(dados).length} letras` }; }
            const msg = m?.data?.message;
            const nome = (msg && typeof msg === 'object' ? msg.name : null) ?? m?.event ?? '';
            const extra = msg && typeof msg === 'object'
              ? ` campos da mensagem=[${campos(msg)}]` + ('vod_id' in msg ? ` vod_id=${msg.vod_id ? 'preenchido' : 'vazio'}` : '')
              : ` campos=[${campos(m)}] campos de data=[${campos(m?.data)}]`;
            return { chave: `${m?.type ?? '?'}|${nome}`, texto: `type=${m?.type ?? '?'}${nome ? ` name=${nome}` : ''}${extra}` };
          }
          function anotar(sentido, dados) {
            const r = resumo(dados);
            if (sentido === 'enviou' && r.chave.includes('tracking.')) {
              try { receita({ campos: Object.keys(JSON.parse(dados)?.data?.message ?? {}) }); } catch {}
            }
            const k = sentido + '|' + r.chave;
            const agora = Date.now();
            const antes = ultimo.get(k);
            ultimo.set(k, agora);
            const n = (contagem.get(k) ?? 0) + 1;
            contagem.set(k, n);
            const intervalo = antes ? ` (+${((agora - antes) / 1000).toFixed(1)} s desde o anterior)` : '';
            // O aviso de "assistindo" vai sempre (é o que importa); o resto só na 1ª, 2ª e a cada 50 vezes.
            if (r.chave.includes('tracking.') || n <= 2 || n % 50 === 0) enviar(`${sentido} ${r.texto}${intervalo} [nº ${n}]`);
          }
          const Real = window.WebSocket;
          function Escutado(url, protocols) {
            const ws = protocols === undefined ? new Real(url) : new Real(url, protocols);
            let alvo = null;
            try { const u = new URL(String(url), location.href); if (u.host.endsWith('kick.com')) alvo = u.host + u.pathname; } catch {}
            if (!alvo) return ws;
            enviar(`conexão aberta: ${alvo}`);
            const envio = ws.send.bind(ws);
            ws.send = (dados) => { try { anotar('enviou', dados); } catch {} return envio(dados); };
            ws.addEventListener('message', (ev) => { try { if (typeof ev.data === 'string') anotar('recebeu', ev.data); } catch {} });
            ws.addEventListener('close', (ev) => enviar(`conexão fechada: ${alvo} (código ${ev.code})`));
            return ws;
          }
          Escutado.prototype = Real.prototype;
          Object.assign(Escutado, { CONNECTING: 0, OPEN: 1, CLOSING: 2, CLOSED: 3 });
          window.WebSocket = Escutado;

          // O pedido do token de espectador: só método, NOMES dos cabeçalhos, credenciais, status e campos da resposta.
          const ehToken = (u) => String(u).includes('/viewer/v1/token');
          const nomes = (h) => {
            try {
              if (!h) return '';
              if (typeof h.forEach === 'function' && !Array.isArray(h)) { const l = []; h.forEach((_, k) => l.push(k)); return l.sort().join(','); }
              return (Array.isArray(h) ? h.map((p) => p[0]) : Object.keys(h)).map((k) => String(k).toLowerCase()).sort().join(',');
            } catch { return '?'; }
          };
          const camposResposta = async (r) => { try { const j = await r.clone().json(); return `${campos(j)} | data=[${campos(j?.data)}]`; } catch { return 'não-json'; } };
          const fetchReal = window.fetch;
          window.fetch = function (entrada, init) {
            const url = typeof entrada === 'string' ? entrada : entrada?.url;
            const p = fetchReal.apply(this, arguments);
            if (ehToken(url)) {
              const hs = nomes(init?.headers ?? entrada?.headers);
              // a receita do site (client-token e plataforma são do site, iguais para todo mundo; a sessão nunca sai daqui)
              try {
                const h = new Headers(init?.headers ?? entrada?.headers ?? {});
                receita({ clientToken: h.get('x-client-token'), plataforma: h.get('x-app-platform'), cabecalhos: hs.split(',').filter(Boolean) });
              } catch {}
              p.then(async (r) => enviar(`token por fetch: ${init?.method ?? 'GET'} cabeçalhos=[${hs}] credentials=${init?.credentials ?? 'padrão'} → ${r.status} campos=${await camposResposta(r)}`),
                (e) => enviar(`token por fetch falhou: ${e.message}`));
            }
            return p;
          };
          const abrir = XMLHttpRequest.prototype.open, cab = XMLHttpRequest.prototype.setRequestHeader, mandar = XMLHttpRequest.prototype.send;
          XMLHttpRequest.prototype.open = function (m, u) { this.__bi = ehToken(u) ? { m, hs: [] } : null; return abrir.apply(this, arguments); };
          XMLHttpRequest.prototype.setRequestHeader = function (k) { if (this.__bi) this.__bi.hs.push(String(k).toLowerCase()); return cab.apply(this, arguments); };
          XMLHttpRequest.prototype.send = function () {
            const bi = this.__bi;
            if (bi) this.addEventListener('loadend', () => {
              let c = 'não-json'; try { const j = JSON.parse(this.responseText); c = `${campos(j)} | data=[${campos(j?.data)}]`; } catch {}
              enviar(`token por XHR: ${bi.m} cabeçalhos=[${bi.hs.sort().join(',')}] withCredentials=${this.withCredentials} → ${this.status} campos=${c}`);
            });
            return mandar.apply(this, arguments);
          };
        })();
        """;

    public async Task SetupPageAsync(BrowserHost host, CoreWebView2 core, Action<string> log)
    {
        core.WebMessageReceived += (_, e) =>
        {
            string? json;
            try { json = e.TryGetWebMessageAsString(); } catch (ArgumentException) { return; }
            if (json is null || !(json.Contains("escutaKick", StringComparison.Ordinal) || json.Contains("receitaKick", StringComparison.Ordinal))) return;
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                var raiz = doc.RootElement;
                if (raiz.TryGetProperty("escutaKick", out var t) && t.GetString() is { } texto) log("[escuta] " + texto);
                if (raiz.TryGetProperty("receitaKick", out var r))
                {
                    static string? Texto(System.Text.Json.JsonElement o, string k) =>
                        o.TryGetProperty(k, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() : null;
                    static string[]? Lista(System.Text.Json.JsonElement o, string k) =>
                        o.TryGetProperty(k, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.Array
                            ? [.. v.EnumerateArray().Where(x => x.ValueKind == System.Text.Json.JsonValueKind.String).Select(x => x.GetString()!.ToLowerInvariant())]
                            : null;
                    foreach (var nota in KickReceita.Aprender(Texto(r, "clientToken"), Texto(r, "plataforma"), Lista(r, "cabecalhos"), Lista(r, "campos")))
                        log("[receita] " + nota);
                }
            }
            catch (System.Text.Json.JsonException) { /* não era nosso */ }
        };
        // os dois scripts vão em toda página; cada um só age no seu endereço (a página troca de modo sem ser recriada)
        await core.AddScriptToExecuteOnDocumentCreatedAsync(EscutaScript);
        await core.AddScriptToExecuteOnDocumentCreatedAsync(MinimaScript
            .Replace("\"__RECEITA__\"", KickReceita.Atual.ParaScript(), StringComparison.Ordinal)
            .Replace("\"__TOKEN__\"", System.Text.Json.JsonSerializer.Serialize(_token ?? ""), StringComparison.Ordinal));
    }

    /// <summary>
    /// Só na página mínima (a ficha do canal, em kick.com): lê channel_id, livestream_id e vod_id da ficha, pede o token
    /// de espectador (websockets.kick.com/viewer/v1/token, com os cabeçalhos do site: <see cref="KickReceita"/>), abre a conexão e manda o que o player mandava: aviso na hora e a cada intervalo da Kick
    /// (settings/global; 120 s se faltar), handshake a cada 15 s e ping a cada 30 s. Caiu: reconecta em 15 s com
    /// token novo. Só tempos, campos e status vão para o log (nunca o token).
    /// </summary>
    private const string MinimaScript = """
        (() => {
          if (window.top !== window || !/^\/api\/v2\/channels\/[^/]+\/info\/?$/i.test(location.pathname)) return;
          if (window.__bookidleMinima) return;
          window.__bookidleMinima = true;
          const enviar = (texto) => { try { window.chrome.webview.postMessage(JSON.stringify({ escutaKick: '[página mínima] ' + texto })); } catch {} };
          const RECEITA = "__RECEITA__";
          const tokenDoApp = "__TOKEN__";
          const sessao = () => {
            const m = /(?:^|;\s*)session_token=([^;]+)/.exec(document.cookie);
            return m ? decodeURIComponent(m[1]) : tokenDoApp;
          };
          const timers = [];
          const parar = () => { while (timers.length) clearInterval(timers.pop()); };
          async function intervaloMs() {
            try {
              const r = await fetch('/api/internal/settings/global', { credentials: 'include' });
              const s = Number((await r.json())?.events?.['tracking.user.watch.livestream']?.interval);
              if (s >= 30 && s <= 300) return s * 1000;
            } catch {}
            return 120000;
          }
          async function conectar() {
            parar();
            try {
              const r = await fetch(location.href, { credentials: 'include', cache: 'no-store' });
              if (!r.ok) { enviar(`ficha do canal: ${r.status}`); return setTimeout(conectar, 60000); }
              const info = await r.json();
              const live = info?.livestream;
              if (!info?.id || !live?.id) { enviar('canal sem live agora'); return setTimeout(conectar, 60000); }
              const sess = sessao();
              // Os mesmos cabeçalhos do site (medido 2026-12-05: accept, authorization, x-app-platform, x-client-token, x-request-id);
              // X-Chatroom/X-User-Id dos projetos da pesquisa fazem o CORS recusar.
              const cab = { Accept: 'application/json', 'X-App-Platform': RECEITA.plataforma, 'X-Client-Token': RECEITA.clientToken, 'X-Request-Id': crypto.randomUUID() };
              if (sess) cab.Authorization = 'Bearer ' + sess;
              const t = await fetch('https://websockets.kick.com/viewer/v1/token', { headers: cab, credentials: 'include' });
              let tj = null; try { tj = await t.json(); } catch {}
              const wsToken = tj?.data?.token ?? tj?.data?.websocket_token ?? tj?.token ?? tj?.websocket_token;
              enviar(`token de espectador: ${t.status}${wsToken ? ' (ok)' : ' (sem token na resposta)'} sessão=${sess ? (sess === tokenDoApp ? 'do app' : 'do cookie') : 'nenhuma'}`);
              if (!wsToken) return setTimeout(conectar, 60000);
              const msg = { name: 'tracking.user.watch.livestream', channel_id: info.id, livestream_id: live.id };
              if (typeof live.vod_id === 'string' && live.vod_id) msg.vod_id = live.vod_id;
              const ms = await intervaloMs();
              const ws = new WebSocket('wss://websockets.kick.com/viewer/v1/connect?token=' + encodeURIComponent(wsToken));
              const mandar = (o) => { if (ws.readyState === 1) ws.send(JSON.stringify(o)); };
              ws.addEventListener('open', () => {
                enviar(`conectado: aviso a cada ${ms / 1000} s, handshake 15 s, ping 30 s, campos=[${Object.keys(msg).sort().join(',')}]`);
                mandar({ type: 'user_event', data: { message: msg } });
                mandar({ type: 'channel_handshake', data: { message: { channelId: info.id } } });
                timers.push(setInterval(() => mandar({ type: 'user_event', data: { message: msg } }), ms));
                timers.push(setInterval(() => mandar({ type: 'channel_handshake', data: { message: { channelId: info.id } } }), 15000));
                timers.push(setInterval(() => mandar({ type: 'ping' }), 30000));
              });
              ws.addEventListener('message', (ev) => { try { if (JSON.parse(ev.data)?.type === 'ping') mandar({ type: 'pong' }); } catch {} });
              ws.addEventListener('close', (ev) => { enviar(`conexão caiu (código ${ev.code}), reconectando em 15 s`); parar(); setTimeout(conectar, 15000); });
            } catch (e) { enviar('falhou: ' + e.message); setTimeout(conectar, 60000); }
          }
          conectar();
        })();
        """;

    /// <summary>A sessão da conta (a mesma do saldo), guardada na leitura de ao vivo, para a página mínima se o cookie não vier.</summary>
    private string? _token;

    public async Task<IReadOnlySet<string>> ReadLiveAsync(string token, IReadOnlyList<string> channels, Action<string> log, CancellationToken ct)
    {
        _token = token;
        var errors = new List<string>();
        var live = await KickApi.ReadLiveAsync(channels, errors, ct);
        if (errors.Count > 0) log("não deu para ver se estão ao vivo: " + string.Join(" | ", errors));
        return live;
    }

    public async Task<string> ReadBalancesAsync(string token, IReadOnlyList<string> watching, CancellationToken ct)
    {
        var parts = new List<string>();
        _saldos.Clear();
        foreach (var channel in watching)
        {
            try
            {
                var pontos = await KickApi.ReadPointsAsync(token, channel, ct);
                _saldos[channel] = pontos;
                parts.Add($"{channel}={pontos?.ToString() ?? "?"}");
            }
            catch (Exception e) when (e is HttpRequestException or FormatException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                _saldos[channel] = null;
                parts.Add($"{channel}=? ({e.Message})");
            }
        }
        return string.Join(" | ", parts);
    }
}

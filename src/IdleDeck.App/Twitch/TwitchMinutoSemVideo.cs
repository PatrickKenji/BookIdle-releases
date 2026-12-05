using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using IdleDeck.Core.Twitch;

namespace IdleDeck.App.Twitch;

/// <summary>
/// A Twitch sem vídeo e sem página (provado em 2026-12-05: rende +12 a cada ~5 min, igual ao player), como fazem os
/// miners abertos. A cada checagem (uma por minuto), para cada canal assistido: garante uma sessão de vídeo (token de
/// reprodução pela API do site → lista do usher → menor qualidade, renovada a cada 10 min), faz um HEAD no último
/// pedaço do vídeo (sem baixar) e manda o "minute-watched" para o servidor de estatísticas do site.
/// O log leva só status e contagens (nunca chaves).
/// </summary>
internal sealed partial class TwitchMinutoSemVideo(Action<string> log)
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private const string Agente = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36";

    private sealed class Canal
    {
        public string? ListaMenor;   // endereço da lista de pedaços da menor qualidade
        public DateTime ListaEm;
        public int Enviados;
    }

    private readonly Dictionary<string, Canal> _canais = new(StringComparer.OrdinalIgnoreCase);
    private string? _usuarioId, _usuarioLogin, _spadeUrl;

    public async Task MinutoAsync(string token, IReadOnlyList<string> assistindo, CancellationToken ct)
    {
        foreach (var c in _canais.Keys.Where(c => !assistindo.Contains(c, StringComparer.OrdinalIgnoreCase)).ToList()) _canais.Remove(c);
        foreach (var canal in assistindo)
        {
            if (!_canais.TryGetValue(canal, out var estado)) _canais[canal] = estado = new Canal();
            await MinutoAsync(token, canal, estado, ct);
        }
    }

    private async Task MinutoAsync(string token, string canal, Canal estado, CancellationToken ct)
    {
        try
        {
            _usuarioId ??= await UsuarioAsync(token, ct);
            var (canalId, transmissaoId, jogo, jogoId) = await CanalAsync(token, canal, ct);
            if (transmissaoId is null) return; // encerrou agora: a checagem seguinte tira o canal
            _spadeUrl ??= await SpadeUrlAsync(ct);

            if (estado.ListaMenor is null || DateTime.UtcNow - estado.ListaEm > TimeSpan.FromMinutes(10))
            {
                estado.ListaMenor = await ListaMenorAsync(token, canal, ct);
                estado.ListaEm = DateTime.UtcNow;
            }
            var head = await HeadUltimoPedacoAsync(estado.ListaMenor, ct);

            var props = new Dictionary<string, object?>
            {
                ["channel_id"] = canalId, ["broadcast_id"] = transmissaoId, ["player"] = "site", ["user_id"] = _usuarioId,
                ["live"] = true, ["channel"] = canal, ["login"] = _usuarioLogin, ["game"] = jogo, ["game_id"] = jogoId,
            };
            var json = JsonSerializer.Serialize(new[] { new { @event = "minute-watched", properties = props } });
            using var req = new HttpRequestMessage(HttpMethod.Post, _spadeUrl)
            {
                Content = new FormUrlEncodedContent([new("data", Convert.ToBase64String(Encoding.UTF8.GetBytes(json)))]),
            };
            req.Headers.UserAgent.ParseAdd(Agente);
            using var r = await Http.SendAsync(req, ct);
            estado.Enviados++;
            if (estado.Enviados <= 2 || estado.Enviados % 60 == 0 || !r.IsSuccessStatusCode)
                log($"{canal}: minuto assistido sem vídeo → {(int)r.StatusCode}, pedaço do vídeo → {head} [nº {estado.Enviados}]");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or FormatException
                                      or KeyNotFoundException or InvalidOperationException && !ct.IsCancellationRequested)
        {
            log($"{canal}: minuto sem vídeo falhou: {e.GetType().Name}: {e.Message}");
            estado.ListaMenor = null;
        }
    }

    private static async Task<JsonElement> GqlAsync(string token, object corpo, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://gql.twitch.tv/gql")
        {
            Content = new StringContent(JsonSerializer.Serialize(corpo), Encoding.UTF8, "application/json"),
        };
        req.Headers.Add("Client-Id", TwitchGql.ClientId);
        req.Headers.Add("Authorization", "OAuth " + token);
        using var r = await Http.SendAsync(req, ct);
        var texto = await r.Content.ReadAsStringAsync(ct);
        if (!r.IsSuccessStatusCode) throw new HttpRequestException($"API da Twitch {(int)r.StatusCode}");
        using var doc = JsonDocument.Parse(texto);
        if (!doc.RootElement.TryGetProperty("data", out var d) || d.ValueKind != JsonValueKind.Object)
            throw new FormatException("API da Twitch sem dados (" + (doc.RootElement.TryGetProperty("errors", out var er) ? er.ToString()[..Math.Min(150, er.ToString().Length)] : "?") + ")");
        return d.Clone();
    }

    private async Task<string> UsuarioAsync(string token, CancellationToken ct)
    {
        var d = await GqlAsync(token, new { query = "query{currentUser{id login}}" }, ct);
        var u = d.GetProperty("currentUser");
        _usuarioLogin = u.GetProperty("login").GetString();
        return u.GetProperty("id").GetString()!;
    }

    private static async Task<(string Id, string? Transmissao, string? Jogo, string? JogoId)> CanalAsync(string token, string canal, CancellationToken ct)
    {
        var d = await GqlAsync(token, new { query = "query{user(login:" + JsonSerializer.Serialize(canal) + "){id stream{id game{id name}}}}" }, ct);
        var u = d.GetProperty("user");
        var s = u.GetProperty("stream");
        if (s.ValueKind != JsonValueKind.Object) return (u.GetProperty("id").GetString()!, null, null, null);
        var g = s.TryGetProperty("game", out var gg) && gg.ValueKind == JsonValueKind.Object ? gg : default;
        return (u.GetProperty("id").GetString()!, s.GetProperty("id").GetString(),
            g.ValueKind == JsonValueKind.Object ? g.GetProperty("name").GetString() : null,
            g.ValueKind == JsonValueKind.Object ? g.GetProperty("id").GetString() : null);
    }

    [GeneratedRegex("\"spade_url\"\\s*:\\s*\"([^\"]+)\"")]
    private static partial Regex SpadeRe();

    [GeneratedRegex("https://(?:static\\.twitchcdn\\.net|assets\\.twitch\\.tv)/config/settings\\.[^\"']+\\.js")]
    private static partial Regex SettingsRe();

    /// <summary>O endereço de estatísticas que o site usa (da configuração do site); spade.twitch.tv/track se não achar.</summary>
    private async Task<string> SpadeUrlAsync(CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://www.twitch.tv/");
            req.Headers.UserAgent.ParseAdd(Agente);
            using var r = await Http.SendAsync(req, ct);
            var html = await r.Content.ReadAsStringAsync(ct);
            var url = SpadeRe().Match(html) is { Success: true } m ? m.Groups[1].Value : null;
            if (url is null && SettingsRe().Match(html) is { Success: true } s)
            {
                var js = await Http.GetStringAsync(s.Value, ct);
                url = SpadeRe().Match(js) is { Success: true } m2 ? m2.Groups[1].Value : null;
            }
            if (url is not null)
            {
                url = Regex.Unescape(url);
                log($"sem vídeo: endereço de estatísticas do site em {new Uri(url).Host}");
                return url;
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or UriFormatException) { }
        log("sem vídeo: endereço de estatísticas não achado; usando spade.twitch.tv/track");
        return "https://spade.twitch.tv/track";
    }

    private static async Task<string> ListaMenorAsync(string token, string canal, CancellationToken ct)
    {
        var d = await GqlAsync(token, new
        {
            query = "query{streamPlaybackAccessToken(channelName:" + JsonSerializer.Serialize(canal)
                    + ",params:{platform:\"web\",playerBackend:\"mediaplayer\",playerType:\"site\"}){value signature}}",
        }, ct);
        var t = d.GetProperty("streamPlaybackAccessToken");
        var url = $"https://usher.ttvnw.net/api/channel/hls/{Uri.EscapeDataString(canal)}.m3u8?allow_source=true&fast_bread=true" +
                  $"&player=twitchweb&playlist_include_framerate=true&p={Random.Shared.Next(1_000_000, 9_999_999)}" +
                  $"&sig={Uri.EscapeDataString(t.GetProperty("signature").GetString()!)}&token={Uri.EscapeDataString(t.GetProperty("value").GetString()!)}";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.UserAgent.ParseAdd(Agente);
        using var r = await Http.SendAsync(req, ct);
        var mestre = await r.Content.ReadAsStringAsync(ct);
        if (!r.IsSuccessStatusCode) throw new HttpRequestException($"lista do usher {(int)r.StatusCode}");
        var menor = TwitchPlaylist.KeepLowest(mestre).Replace("\r\n", "\n").Split('\n')
            .FirstOrDefault(l => l.StartsWith("http", StringComparison.Ordinal))
            ?? throw new FormatException("lista do usher sem qualidades");
        return menor;
    }

    /// <summary>HEAD no último pedaço da menor qualidade (o que os miners fazem: a Twitch vê a sessão "tocando").</summary>
    private static async Task<string> HeadUltimoPedacoAsync(string listaMenor, CancellationToken ct)
    {
        var lista = await Http.GetStringAsync(listaMenor, ct);
        var ultimo = lista.Replace("\r\n", "\n").Split('\n').LastOrDefault(l => l.Length > 0 && !l.StartsWith('#'));
        if (ultimo is null) return "lista vazia";
        var url = new Uri(new Uri(listaMenor), ultimo);
        using var req = new HttpRequestMessage(HttpMethod.Head, url);
        req.Headers.UserAgent.ParseAdd(Agente);
        using var r = await Http.SendAsync(req, ct);
        return ((int)r.StatusCode).ToString();
    }
}

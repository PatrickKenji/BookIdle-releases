using System.IO;
using System.Text.Json;
using IdleDeck.Core;

namespace IdleDeck.App.Kick;

/// <summary>
/// Como o site da Kick pede o token de espectador e avisa que está assistindo, aprendido pelo ouvido das páginas COM
/// vídeo (<see cref="KickLiveSite"/>) e usado pela página mínima. Começa com o medido em 2026-12-05. Fica em
/// kick-receita.json na pasta de dados; o client-token e a plataforma são do site (iguais para todo mundo), nada da conta.
/// </summary>
internal sealed class KickReceita
{
    /// <summary>Cabeçalhos do pedido do token que a página mínima sabe mandar (o referer o navegador põe sozinho).</summary>
    public static readonly string[] CabecalhosConhecidos = ["accept", "authorization", "referer", "x-app-platform", "x-client-token", "x-request-id"];

    /// <summary>Campos do aviso de "assistindo" que a página mínima sabe preencher.</summary>
    public static readonly string[] CamposConhecidos = ["channel_id", "livestream_id", "name", "vod_id"];

    public string ClientToken { get; set; } = "e1393935a959b4020a4491574f6490129f678acdaa92760471263db43487f823";
    public string Plataforma { get; set; } = "web";
    public string[] Cabecalhos { get; set; } = ["accept", "authorization", "referer", "x-app-platform", "x-client-token", "x-request-id"];
    public string[] CamposAviso { get; set; } = ["channel_id", "livestream_id", "name", "vod_id"];
    public DateTime? AprendidaEm { get; set; }

    private static readonly object Trava = new();
    private static KickReceita? _atual;
    private static string Arquivo => Path.Combine(AppPaths.Root, "kick-receita.json");

    public static KickReceita Atual
    {
        get
        {
            lock (Trava)
            {
                if (_atual is not null) return _atual;
                try { _atual = File.Exists(Arquivo) ? JsonSerializer.Deserialize<KickReceita>(File.ReadAllText(Arquivo)) : null; }
                catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { _atual = null; }
                return _atual ??= new KickReceita();
            }
        }
    }

    /// <summary>Junta o que o ouvido viu agora. Devolve o que mudou e os avisos (algo que a página mínima não sabe imitar).</summary>
    public static List<string> Aprender(string? clientToken, string? plataforma, string[]? cabecalhos, string[]? campos)
    {
        var notas = new List<string>();
        lock (Trava)
        {
            var r = Atual;
            if (clientToken is { Length: > 0 } ct && ct != r.ClientToken) { r.ClientToken = ct; notas.Add("o client-token do site mudou (a página mínima passa a usar o novo)"); }
            if (plataforma is { Length: > 0 } pl && pl != r.Plataforma) { notas.Add($"a plataforma do pedido mudou: {r.Plataforma} → {pl}"); r.Plataforma = pl; }
            if (cabecalhos is { Length: > 0 } && !cabecalhos.Order().SequenceEqual(r.Cabecalhos.Order()))
            {
                r.Cabecalhos = [.. cabecalhos.Order()];
                notas.Add($"cabeçalhos do pedido do token: [{string.Join(",", r.Cabecalhos)}]");
                var novos = cabecalhos.Except(CabecalhosConhecidos).ToList();
                if (novos.Count > 0) notas.Add($"ATENÇÃO: o site passou a mandar [{string.Join(",", novos)}], que a página mínima não sabe imitar");
            }
            if (campos is { Length: > 0 } && !campos.Order().SequenceEqual(r.CamposAviso.Order()))
            {
                r.CamposAviso = [.. campos.Order()];
                notas.Add($"campos do aviso de assistindo: [{string.Join(",", r.CamposAviso)}]");
                var novos = campos.Except(CamposConhecidos).ToList();
                if (novos.Count > 0) notas.Add($"ATENÇÃO: o aviso do site passou a ter [{string.Join(",", novos)}], que a página mínima não sabe preencher");
            }
            if (notas.Count == 0) return notas;
            r.AprendidaEm = DateTime.UtcNow;
            try
            {
                Directory.CreateDirectory(AppPaths.Root);
                File.WriteAllText(Arquivo, JsonSerializer.Serialize(r, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { notas.Add("não deu para gravar a receita: " + e.Message); }
        }
        return notas;
    }

    /// <summary>O que a página mínima precisa (vai dentro do script dela).</summary>
    public string ParaScript() => JsonSerializer.Serialize(new { clientToken = ClientToken, plataforma = Plataforma });
}

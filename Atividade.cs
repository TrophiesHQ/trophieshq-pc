using System.Text.Json;

namespace ConquistasPC;

public enum TipoEvento { Verificado, Batota, Rejeitado, Historico, Revisao, Rede, Info, Livre, NaoConta }

/// <summary>uma linha da atividade (o que a app fez e o que o site respondeu)</summary>
public sealed record Evento(DateTime Quando, TipoEvento Tipo, string Texto, string? Npwr = null);

/// <summary>um emulador que o vigia segue: se está aberto agora</summary>
public sealed record EstadoEmulador(string Nome, bool Aberto);

/// <summary>
/// O que a janela da app mostra: o estado agora (site, emuladores, jogo) e a atividade recente.
/// O vigia escreve aqui; a janela lê e ouve <see cref="Mudou"/>. A atividade fica em atividade.json
/// (as últimas <see cref="Max"/>), para não se perder ao reiniciar.
/// </summary>
public static class Atividade
{
    public const int Max = 100;
    static readonly Lock Trinco = new();
    static readonly List<Evento> _eventos = [];
    static bool _carregado;

    public static DateTime? UltimaResposta { get; private set; }
    public static string? ErroSite { get; private set; }
    public static IReadOnlyList<EstadoEmulador> Emuladores { get; private set; } = [];
    public static JogoAberto? Jogo { get; private set; }
    public static string? EmuladorDoJogo { get; private set; }
    /// <summary>ajudas na sessao do emulador do jogo aberto (modo livre): os troféus ganhos agora não contam</summary>
    public static IReadOnlyCollection<string> Livre { get; private set; } = [];
    /// <summary>jogos cuja lista de troféus o site já tem (enviada nesta sessão)</summary>
    public static int JogosSeguidos { get; set; }

    /// <summary>algo mudou (chamado na thread do vigia)</summary>
    public static event Action? Mudou;

    static string Ficheiro => Path.Combine(Config.Pasta, "atividade.json");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    public static IReadOnlyList<Evento> Eventos()
    {
        lock (Trinco) { Carregar(); return [.. _eventos]; }
    }

    public static void Registar(TipoEvento tipo, string texto, string? npwr = null)
    {
        lock (Trinco)
        {
            Carregar();
            _eventos.Insert(0, new Evento(DateTime.Now, tipo, texto, npwr));
            if (_eventos.Count > Max) _eventos.RemoveRange(Max, _eventos.Count - Max);
            try { File.WriteAllText(Ficheiro, JsonSerializer.Serialize(_eventos, Json)); } catch { }
        }
        Mudou?.Invoke();
    }

    public static void SiteRespondeu()
    {
        var antes = ErroSite;
        UltimaResposta = DateTime.Now;
        ErroSite = null;
        if (antes != null) Registar(TipoEvento.Rede, L.T("Ligação ao site recuperada", "Connection to the site is back"));
        else Mudou?.Invoke();
    }

    public static void SemSite(string erro)
    {
        var antes = ErroSite;
        ErroSite = erro;
        if (antes == null) Registar(TipoEvento.Rede, L.T($"Sem ligação ao site: {erro}", $"Can't reach the site: {erro}"));
        else Mudou?.Invoke();
    }

    /// <summary>codigo do modo livre (savestate, cheats, relogio:N, patch:descricao) em texto</summary>
    public static string TextoLivre(string c) =>
        c == "savestate" ? L.T("savestate carregado", "savestate loaded")
        : c == "cheats" ? L.T("gestor de cheats aberto", "cheat manager opened")
        : c.StartsWith("memoria:") ? L.T($"{c[8..]} aberto (mexe na memória do jogo)", $"{c[8..]} open (edits game memory)")
        : c == "cheats-vita" ? L.T("cheats do Vita3K para este jogo", "Vita3K cheats for this game")
        : c.StartsWith("patches-vita:") ? L.T($"patches do Vita3K: {c[13..]}", $"Vita3K patches: {c[13..]}")
        : c.StartsWith("relogio:") ? $"Clocks scale {c[8..]}%"
        : c.StartsWith("patch:") ? $"patch «{c[6..]}»"
        : c;

    public static void Agora(IReadOnlyList<EstadoEmulador> emuladores, JogoAberto? jogo, string? emulador, IReadOnlyCollection<string>? livre = null)
    {
        var mudouJogo = jogo?.Serial != Jogo?.Serial;
        Emuladores = emuladores;
        Jogo = jogo;
        EmuladorDoJogo = jogo == null ? null : emulador;
        var agoraLivre = jogo == null ? [] : (IReadOnlyCollection<string>)[.. livre ?? []];
        var novas = agoraLivre.Except(Livre).ToList();
        Livre = agoraLivre;
        if (novas.Count > 0)
            Registar(TipoEvento.Livre, L.T($"Modo livre no {emulador}: {string.Join(", ", novas.Select(TextoLivre))} — os troféus ganhos nesta sessão não contam",
                $"Free mode in {emulador}: {string.Join(", ", novas.Select(TextoLivre))} — trophies earned this session don't count"), jogo?.Npwr.FirstOrDefault());
        if (mudouJogo && jogo != null)
            Registar(TipoEvento.Info, L.T($"Jogo aberto no {emulador}: {jogo.Titulo} ({jogo.Serial})", $"Game open in {emulador}: {jogo.Titulo} ({jogo.Serial})"), jogo.Npwr.FirstOrDefault());
        else Mudou?.Invoke();
    }

    static void Carregar()
    {
        if (_carregado) return;
        _carregado = true;
        try
        {
            if (File.Exists(Ficheiro) && JsonSerializer.Deserialize<List<Evento>>(File.ReadAllText(Ficheiro), Json) is { } l)
                _eventos.AddRange(l.Take(Max));
        }
        catch { }
    }
}

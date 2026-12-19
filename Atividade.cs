using System.Text.Json;

namespace ConquistasPC;

public enum TipoEvento { Verificado, Batota, Rejeitado, Historico, Revisao, Rede, Info }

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

    public static void Agora(IReadOnlyList<EstadoEmulador> emuladores, JogoAberto? jogo, string? emulador)
    {
        var mudouJogo = jogo?.Serial != Jogo?.Serial;
        Emuladores = emuladores;
        Jogo = jogo;
        EmuladorDoJogo = jogo == null ? null : emulador;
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

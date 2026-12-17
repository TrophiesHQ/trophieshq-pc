using System.Diagnostics;
using System.Text.RegularExpressions;

namespace ConquistasPC;

/// <summary>
/// Le o Vita3K sem mexer em nada. Dados na pref-path (ux0\user\<id>\trophy\).
///  - progresso: ux0\user\<id>\trophy\data\<NPWR>_00\TROPUSR.DAT — formato PRÓPRIO do Vita3K
///    (magic 0x12D5819A), lido no servidor por trofeusDoVitaTropusr.
///  - catalogo/imagens: ux0\user\<id>\trophy\conf\<NPWR>_00\ (TROPCONF.SFM / TROP_NN.SFM + ICON0.PNG, TROPnnn.PNG).
///  - jogo aberto: processo "Vita3K" vivo + ficheiro de progresso tocado desde o arranque (1 jogo de cada vez).
/// </summary>
public sealed partial class Vita3k(string raiz) : IEmulador
{
    public string Nome => "Vita3K";
    public string Raiz { get; } = raiz;

    readonly Dictionary<string, string> _titulos = [];

    [GeneratedRegex(@"^NPWR\d{5}_\d{2}$")] private static partial Regex ReNpwr();
    [GeneratedRegex(@"<title-name>([\s\S]*?)</title-name>", RegexOptions.IgnoreCase)] private static partial Regex ReTitulo();

    public static bool Valida(string? pasta) =>
        !string.IsNullOrEmpty(pasta) && Directory.Exists(Path.Combine(pasta, "ux0", "user"));

    /// <summary>pref-path do Vita3K, lida do config.yml (ao lado do exe ou em %APPDATA%\Vita3K\Vita3K)</summary>
    public static string? Detetar()
    {
        foreach (var cand in Candidatos())
            if (Valida(cand)) return cand;
        return null;
    }

    static IEnumerable<string> Candidatos()
    {
        var appdata = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        foreach (var yml in new[] { Path.Combine(appdata, "Vita3K", "Vita3K", "config.yml"), @"C:\Emulators\Vita3K\config.yml" })
        {
            string? pref = null;
            try
            {
                if (File.Exists(yml))
                    foreach (var l in File.ReadLines(yml))
                        if (l.TrimStart().StartsWith("pref-path:", StringComparison.OrdinalIgnoreCase))
                        { pref = l[(l.IndexOf(':') + 1)..].Trim().Trim('"', '\'').Replace('/', '\\'); break; }
            }
            catch { }
            if (!string.IsNullOrEmpty(pref)) yield return pref;
        }
        yield return @"C:\Emulators\Vita3K\vita";
        yield return Path.Combine(appdata, "Vita3K", "Vita3K");
    }

    public bool AAcorrer()
    {
        var ps = Process.GetProcessesByName("Vita3K");
        try { return ps.Length > 0; }
        finally { foreach (var p in ps) p.Dispose(); }
    }

    static DateTime? ArranqueProcesso()
    {
        var ps = Process.GetProcessesByName("Vita3K");
        try
        {
            foreach (var p in ps)
                try { return p.StartTime.ToUniversalTime(); } catch { }
            return null;
        }
        finally { foreach (var p in ps) p.Dispose(); }
    }

    public JogoAberto? Atualizar()
    {
        var desde = (ArranqueProcesso() ?? DateTime.UtcNow.AddMinutes(-2)).AddSeconds(-5);
        var npwrs = new List<string>();
        foreach (var (npwr, data) in PastasData())
            if (File.Exists(data) && File.GetLastWriteTimeUtc(data) >= desde && !npwrs.Contains(npwr)) npwrs.Add(npwr);
        if (npwrs.Count == 0) return null;
        var titulo = Titulo(npwrs[0]) ?? npwrs[0];
        return new JogoAberto(npwrs[0], titulo, npwrs);
    }

    /// <summary>(NPWR, caminho do TROPUSR.DAT) de todos os utilizadores</summary>
    IEnumerable<(string Npwr, string Data)> PastasData()
    {
        var users = Path.Combine(Raiz, "ux0", "user");
        if (!Directory.Exists(users)) yield break;
        foreach (var u in Directory.EnumerateDirectories(users))
        {
            var data = Path.Combine(u, "trophy", "data");
            if (!Directory.Exists(data)) continue;
            foreach (var d in Directory.EnumerateDirectories(data))
            {
                var npwr = Path.GetFileName(d);
                if (ReNpwr().IsMatch(npwr)) yield return (npwr, Path.Combine(d, "TROPUSR.DAT"));
            }
        }
    }

    public IEnumerable<FonteTrofeus> Fontes()
    {
        foreach (var (npwr, data) in PastasData())
        {
            var conf = PastaConf(npwr);
            if (conf == null) continue;
            var cat = Catalogo(conf);
            if (cat == null) continue;
            yield return new FonteTrofeus(npwr, "Vita", data, "TROPCONF.SFM", cat, Imagens.DePasta(conf));
        }
    }

    /// <summary>pasta conf\<NPWR> do mesmo utilizador (procura em todos)</summary>
    string? PastaConf(string npwr)
    {
        var users = Path.Combine(Raiz, "ux0", "user");
        if (!Directory.Exists(users)) return null;
        foreach (var u in Directory.EnumerateDirectories(users))
        {
            var c = Path.Combine(u, "trophy", "conf", npwr);
            if (Directory.Exists(c)) return c;
        }
        return null;
    }

    /// <summary>melhor SFM para o catalogo: PT-PT, PT-BR, EN, TROP.SFM, depois TROPCONF.SFM</summary>
    static string? Catalogo(string conf)
    {
        foreach (var nome in new[] { "TROP_07.SFM", "TROP_17.SFM", "TROP_01.SFM", "TROP.SFM", "TROPCONF.SFM" })
        {
            var p = Path.Combine(conf, nome);
            if (File.Exists(p)) return p;
        }
        return null;
    }

    string? Titulo(string npwr)
    {
        if (_titulos.TryGetValue(npwr, out var t)) return t;
        var conf = PastaConf(npwr);
        var cat = conf == null ? null : Catalogo(conf);
        if (cat == null) return null;
        try
        {
            var m = ReTitulo().Match(File.ReadAllText(cat));
            if (m.Success) { var titulo = m.Groups[1].Value.Trim(); _titulos[npwr] = titulo; return titulo; }
        }
        catch { }
        return null;
    }
}

using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace ConquistasPC;

/// <summary>
/// Le o Vita3K sem mexer em nada. Dados na pref-path (ux0\user\<id>\trophy\).
///  - progresso: ux0\user\<id>\trophy\data\<NPWR>_00\TROPUSR.DAT — formato PRÓPRIO do Vita3K
///    (magic 0x12D5819A), lido no servidor por trofeusDoVitaTropusr.
///  - catalogo/imagens: ux0\user\<id>\trophy\conf\<NPWR>_00\ (TROPCONF.SFM / TROP_NN.SFM + ICON0.PNG, TROPnnn.PNG).
///  - jogo aberto: processo "Vita3K" vivo + ficheiro de progresso tocado desde o arranque (1 jogo de cada vez).
///  - jogo limpo: o Vita3K nao escreve os desbloqueios no log (nao ha prova como no RPCS3/shadPS4), mas escreve
///    "Found N patches for titleid X" ao arrancar um jogo. Com isso le-se a pasta patch\ (nomes = comentario "#" antes
///    das linhas; os de graficos/desempenho podem ficar ligados) e a pasta cheats\ (ficheiro do jogo = modo livre:
///    o Vita3K liga/desliga cheats sem escrever nada no log).
/// </summary>
public sealed partial class Vita3k(string raiz) : IEmulador
{
    public string Nome => "Vita3K";
    public string Raiz { get; } = raiz;

    readonly Dictionary<string, string> _titulos = [];

    // log do Vita3K (vita3k.log, na pasta do exe) lido a medida que cresce
    long _pos;
    string _resto = "";
    DateTime _logCriado;
    readonly SortedSet<string> _livre = [];
    public IReadOnlyCollection<string> Livre => _livre;
    [GeneratedRegex(@"^\[[\d:.]+\] \|I\| \[[^\]]*\]: Found (\d+) patches for titleid (\S+)\s*$")] private static partial Regex RePatches();
    /// <summary>title id do jogo que arrancou (do log): so os troféus DESTE jogo contam como "em jogo"</summary>
    string? _tid;
    [GeneratedRegex(@"^[A-Z]{4}\d{5}$")] private static partial Regex ReTitleId();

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

    /// <summary>pastas onde pode estar o vita3k.log / patch / cheats: a do exe (pai da pref-path ou do config.yml)</summary>
    IEnumerable<string> PastasBase()
    {
        // a pasta do Vita3K.exe que esta a correr (o log, patch\ e cheats\ ficam ao lado do exe)
        var ps = Process.GetProcessesByName("Vita3K");
        string? exe = null;
        try { foreach (var p in ps) try { exe ??= Path.GetDirectoryName(p.MainModule?.FileName); } catch { } }
        finally { foreach (var p in ps) p.Dispose(); }
        if (exe != null) yield return exe;
        var pai = Path.GetDirectoryName(Raiz.TrimEnd('\\', '/'));
        if (pai != null) yield return pai;
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Vita3K", "Vita3K");
        yield return Raiz;
    }

    string? Ficheiro(string nome) => PastasBase().Select(b => Path.Combine(b, nome)).FirstOrDefault(p => File.Exists(p) || Directory.Exists(p));

    void LerLog()
    {
        try
        {
            var log = Ficheiro("vita3k.log");
            if (log == null) { _livre.Clear(); _tid = null; return; }
            var fi = new FileInfo(log);
            if (fi.CreationTimeUtc != _logCriado || fi.Length < _pos) { _logCriado = fi.CreationTimeUtc; _pos = 0; _resto = ""; _livre.Clear(); _tid = null; }
            if (fi.Length <= _pos) return;
            using var fs = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            fs.Seek(_pos, SeekOrigin.Begin);
            var buf = new byte[Math.Min(fi.Length - _pos, 64L * 1024 * 1024)];
            int n = 0, r;
            while (n < buf.Length && (r = fs.Read(buf, n, buf.Length - n)) > 0) n += r;
            _pos += n;
            var texto = _resto + Encoding.UTF8.GetString(buf, 0, n);
            var fim = texto.LastIndexOf('\n');
            _resto = fim < 0 ? texto : texto[(fim + 1)..];
            if (fim < 0) return;
            foreach (var l in texto[..fim].Split('\n'))
            {
                var m = RePatches().Match(l);
                if (!m.Success) continue;
                // um jogo novo a arrancar: as ajudas contam-se de novo
                _livre.Clear();
                var tid = m.Groups[2].Value.Trim().ToUpperInvariant();
                _tid = ReTitleId().IsMatch(tid) ? tid : null;
                if (_tid == null) continue;
                foreach (var c in AjudasDoJogo(tid, int.TryParse(m.Groups[1].Value, out var k) ? k : 0)) _livre.Add(c);
            }
        }
        catch (IOException) { }
    }

    /// <summary>patches (que nao sejam de graficos) e cheats que o Vita3K tem para este jogo</summary>
    internal IEnumerable<string> AjudasDoJogo(string tid, int total)
    {
        var codigos = new List<string>();
        var permitidas = 0; // linhas de patches de graficos/desempenho
        var pasta = Ficheiro("patch");
        if (pasta != null && Directory.Exists(pasta))
            foreach (var f in Directory.EnumerateFiles(pasta))
            {
                var nome = Path.GetFileName(f).ToUpperInvariant();
                var lista = nome.Contains("PATCHLIST.TXT");
                if (!lista && !(nome.Contains(tid) && nome.EndsWith(".TXT"))) continue;
                string? titulo = null;
                var doJogo = !lista;
                foreach (var linha in LerLinhas(f))
                {
                    var l = linha.Trim();
                    if (l.StartsWith('['))
                    {
                        // no ficheiro do jogo o comentario costuma vir antes do [eboot.bin]: so na lista partilhada muda de jogo
                        if (lista) { doJogo = l.ToUpperInvariant().Contains(tid); titulo = null; }
                        continue;
                    }
                    if (l.StartsWith('#')) { titulo = l.TrimStart('#').Trim(); continue; }
                    if (l.Length == 0 || l.StartsWith('@') || !doJogo) continue;
                    if (titulo != null && Rpcs3.RePatchGrafico().IsMatch(titulo)) permitidas++;
                    else if (titulo is { Length: > 0 }) codigos.Add("patch:" + (titulo.Length > 80 ? titulo[..80] : titulo));
                }
            }
        // os que o Vita3K carregou e nao se sabe o nome (sem comentario, ou patches .xml)
        var semNome = total - permitidas - codigos.Count;
        if (codigos.Count == 0 && semNome > 0) codigos.Add($"patches-vita:{Math.Min(semNome, 999)}");
        if (TemCheats(tid)) codigos.Add("cheats-vita");
        return codigos.Distinct();
    }

    /// <summary>o Vita3K usa cheats\<TID>.psv|.txt, ou uma base (cheat.db…) com "_S <TID>"</summary>
    bool TemCheats(string tid)
    {
        var pasta = Ficheiro("cheats");
        if (pasta == null || !Directory.Exists(pasta)) return false;
        foreach (var f in Directory.EnumerateFiles(pasta))
        {
            var nome = Path.GetFileName(f).ToUpperInvariant();
            if (nome == tid + ".PSV" || nome == tid + ".TXT") return true;
            try
            {
                if (new FileInfo(f).Length < 32 * 1024 * 1024 && LerLinhas(f).Any(l => l.Trim().ToUpperInvariant() == "_S " + tid)) return true;
            }
            catch { }
        }
        return false;
    }

    static IEnumerable<string> LerLinhas(string f)
    {
        try { return File.ReadAllLines(f); } catch { return []; }
    }

    public JogoAberto? Atualizar()
    {
        LerLog();
        // NPWR em jogo = os do PROPRIO jogo que arrancou (ux0\app\<TID>\sce_sys\trophy\NPWR…). Antes contava
        // qualquer TROPUSR.DAT mexido desde o arranque, e dava para editar os troféus de outro jogo a jogar este.
        if (_tid == null) return null;
        var npwrs = new List<string>();
        var trp = Path.Combine(Raiz, "ux0", "app", _tid, "sce_sys", "trophy");
        if (Directory.Exists(trp))
            foreach (var d in Directory.EnumerateDirectories(trp))
                if (Path.GetFileName(d) is var n && ReNpwr().IsMatch(n) && !npwrs.Contains(n)) npwrs.Add(n);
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
            yield return new FonteTrofeus(npwr, "Vita", data, "TROPCONF.SFM", cat, Imagens.DePasta(conf), Livre: [.. _livre]);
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

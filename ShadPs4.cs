using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ConquistasPC;

/// <summary>
/// Le o shadPS4 sem mexer em nada. Dados em %APPDATA%\shadPS4 (home\ e trophy\).
///  - jogo aberto: o core "shadPS4" so corre enquanto um jogo esta a jogar (o menu e o shadPS4QtLauncher);
///    o titulo tira-se do log\shad_log.txt ("Run: Game id: CUSAxxxxx Title: ...").
///  - progresso: home\<userId>\trophy\<NPWR>.xml (trophyconf com unlockstate/timestamp; o nome do ficheiro = NPWR).
///  - catalogo/imagens: trophy\<NPWR>\Xml\TROP*.XML (trophyconf) + trophy\<NPWR>\Icons\ (ICON0.PNG, TROPnnn.PNG).
/// </summary>
public sealed partial class ShadPs4(string raiz, string? chaveHex = null) : IEmulador
{
    public string Nome => "shadPS4";
    public string Raiz { get; } = raiz;
    readonly string? _chaveHex = chaveHex;
    string Log => Path.Combine(Raiz, "log", "shad_log.txt");

    string? _serial, _titulo;
    DateTime _logCriado;

    [GeneratedRegex(@"Run: Game id: (CUSA\d+) Title: (.+)")] private static partial Regex ReJogo();
    [GeneratedRegex(@"^NPWR\d{5}_\d{2}$")] private static partial Regex ReNpwr();
    [GeneratedRegex(@"--game\s+(.+?eboot\.bin)", RegexOptions.IgnoreCase)] private static partial Regex ReGame();

    public static bool Valida(string? pasta) =>
        !string.IsNullOrEmpty(pasta) &&
        (Directory.Exists(Path.Combine(pasta, "home")) || Directory.Exists(Path.Combine(pasta, "trophy")));

    /// <summary>pasta de dados do shadPS4 (%APPDATA%\shadPS4), se existir</summary>
    public static string? Detetar()
    {
        var p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "shadPS4");
        return Valida(p) ? p : null;
    }

    /// <summary>o core "shadPS4" so esta vivo enquanto um jogo corre (o shadPS4QtLauncher e o menu, nao conta)</summary>
    public bool AAcorrer()
    {
        var ps = Process.GetProcessesByName("shadPS4");
        try { return ps.Length > 0; }
        finally { foreach (var p in ps) p.Dispose(); }
    }

    static DateTime? ArranqueProcesso()
    {
        var ps = Process.GetProcessesByName("shadPS4");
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
        try
        {
            var fi = new FileInfo(Log);
            if (!fi.Exists) { _serial = null; _titulo = null; return null; }
            // log novo (shadPS4 reaberto) = voltar a procurar o jogo
            if (fi.CreationTimeUtc != _logCriado) { _logCriado = fi.CreationTimeUtc; _serial = null; _titulo = null; }
            if (_serial == null) LerCabecalho();
        }
        catch (IOException) { }
        return _serial == null ? null : new JogoAberto(_serial, _titulo ?? _serial, NpwrEmJogo());
    }

    /// <summary>a linha "Run: Game id" fica no inicio do log; basta ler o cabecalho (o log pode ficar enorme)</summary>
    void LerCabecalho()
    {
        byte[] b;
        try
        {
            using var fs = new FileStream(Log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var n = (int)Math.Min(fs.Length, 512 * 1024);
            b = new byte[n];
            fs.ReadExactly(b, 0, n);
        }
        catch (IOException) { return; }
        var m = ReJogo().Matches(Encoding.UTF8.GetString(b));
        if (m.Count == 0) return;
        var ultimo = m[^1];
        _serial = ultimo.Groups[1].Value;
        _titulo = ultimo.Groups[2].Value.Trim();
    }

    /// <summary>NPWR em jogo = ficheiros de progresso tocados desde que o core arrancou (so ha um jogo de cada vez)</summary>
    IReadOnlyList<string> NpwrEmJogo()
    {
        var desde = (ArranqueProcesso() ?? DateTime.UtcNow.AddMinutes(-2)).AddSeconds(-5);
        var l = new List<string>();
        var home = Path.Combine(Raiz, "home");
        if (!Directory.Exists(home)) return l;
        foreach (var u in Directory.EnumerateDirectories(home))
        {
            var t = Path.Combine(u, "trophy");
            if (!Directory.Exists(t)) continue;
            foreach (var f in Directory.EnumerateFiles(t, "*.xml"))
            {
                var n = Path.GetFileNameWithoutExtension(f);
                if (ReNpwr().IsMatch(n) && File.GetLastWriteTimeUtc(f) >= desde && !l.Contains(n)) l.Add(n);
            }
        }
        return l;
    }

    /// <summary>
    /// Fontes de troféus:
    ///  1) jogos já extraídos pelo shadPS4 (home\<user>\trophy\<NPWR>.xml) — têm progresso;
    ///  2) jogos instalados ainda não extraídos — decifra o trophy00.trp e envia só o catálogo (a lista),
    ///     para a lista aparecer só por ter o jogo instalado, sem depender de o shadPS4 registar.
    /// </summary>
    public IEnumerable<FonteTrofeus> Fontes()
    {
        var cobertos = new HashSet<string>();

        var home = Path.Combine(Raiz, "home");
        if (Directory.Exists(home))
            foreach (var u in Directory.EnumerateDirectories(home))
            {
                var t = Path.Combine(u, "trophy");
                if (!Directory.Exists(t)) continue;
                foreach (var f in Directory.EnumerateFiles(t, "*.xml"))
                {
                    var npwr = Path.GetFileNameWithoutExtension(f);
                    if (!ReNpwr().IsMatch(npwr)) continue;
                    var catalogo = MelhorXml(Path.Combine(Raiz, "trophy", npwr, "Xml"));
                    if (catalogo == null) continue; // sem o TROP.XML nao da para enviar titulo/nomes
                    cobertos.Add(npwr);
                    yield return new FonteTrofeus(npwr, "PS4", f, "TROP.XML", catalogo,
                        Imagens.DePasta(Path.Combine(Raiz, "trophy", npwr, "Icons")));
                }
            }

        var chave = ChaveTrofeus();
        if (chave == null) yield break; // sem trophy key nao da para decifrar o .trp
        foreach (var jogo in JogosCache())
        {
            var commId = Trp.NpCommId(jogo);
            if (commId == null || !ReNpwr().IsMatch(commId) || !cobertos.Add(commId)) continue;
            var cache = Path.Combine(Config.Pasta, "trp", commId);
            var xmlDir = Path.Combine(cache, "Xml");
            var catalogo = MelhorXml(xmlDir);
            if (catalogo == null)
            {
                var trp = Path.Combine(jogo, "sce_sys", "trophy", "trophy00.trp");
                if (!Trp.Extrair(trp, commId, chave, cache))
                {
                    if (_falhasLogadas.Add(commId)) Registo.Escrever($"{commId}: não consegui decifrar o trophy00.trp — trophy key do shadPS4 errada?");
                    continue;
                }
                catalogo = MelhorXml(xmlDir);
                if (catalogo == null) continue;
            }
            yield return new FonteTrofeus(commId, "PS4", "", "TROP.XML", catalogo,
                Imagens.DePasta(Path.Combine(cache, "Icons")));
        }
    }

    static bool IsHex(string s)
    {
        foreach (var c in s) if (!Uri.IsHexDigit(c)) return false;
        return true;
    }

    /// <summary>melhor TROP XML para o catalogo: PT-PT, PT-BR, EN, depois o mestre TROP.XML</summary>
    static string? MelhorXml(string xmlDir)
    {
        if (!Directory.Exists(xmlDir)) return null;
        foreach (var nome in new[] { "TROP_07.XML", "TROP_17.XML", "TROP_01.XML", "TROP.XML" })
        {
            var p = Path.Combine(xmlDir, nome);
            if (File.Exists(p)) return p;
        }
        return Directory.EnumerateFiles(xmlDir, "TROP*.XML").FirstOrDefault();
    }

    /// <summary>trophy key: a configurada na app (independente do shadPS4), senão a do keys.json; 16 bytes ou null</summary>
    byte[]? ChaveTrofeus()
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(_chaveHex) && _chaveHex.Trim() is { Length: 32 } h && IsHex(h))
                return Convert.FromHexString(h);
            var kf = Path.Combine(Raiz, "keys.json");
            if (!File.Exists(kf)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(kf));
            if (doc.RootElement.TryGetProperty("TrophyKeySet", out var ts) &&
                ts.TryGetProperty("ReleaseTrophyKey", out var rk) && rk.ValueKind == JsonValueKind.String)
            {
                var hex = rk.GetString();
                if (!string.IsNullOrEmpty(hex) && hex.Length == 32) return Convert.FromHexString(hex);
            }
        }
        catch { }
        return null;
    }

    List<string>? _jogos;
    DateTime _jogosQuando;
    static readonly HashSet<string> _falhasLogadas = [];

    /// <summary>pastas de jogos instalados (com trophy00.trp), em cache 15s para não andar a varrer logs</summary>
    IReadOnlyList<string> JogosCache()
    {
        if (_jogos == null || DateTime.UtcNow - _jogosQuando > TimeSpan.FromSeconds(15))
        {
            _jogos = PastasDeJogos(Raiz).ToList();
            _jogosQuando = DateTime.UtcNow;
        }
        return _jogos;
    }

    public enum ResultadoChave { Valida, Invalida, SemJogoParaTestar }

    /// <summary>testa a trophy key: tenta decifrar o trophy00.trp de um jogo instalado</summary>
    public static ResultadoChave TestarChave(string? raiz, string? hex)
    {
        hex = hex?.Trim();
        if (string.IsNullOrEmpty(hex) || hex.Length != 32 || !IsHex(hex)) return ResultadoChave.Invalida;
        var key = Convert.FromHexString(hex);
        if (string.IsNullOrEmpty(raiz)) return ResultadoChave.SemJogoParaTestar;
        foreach (var jogo in PastasDeJogos(raiz))
        {
            var trp = Path.Combine(jogo, "sce_sys", "trophy", "trophy00.trp");
            var comm = Trp.NpCommId(jogo);
            if (comm == null || !File.Exists(trp)) continue;
            return Trp.Decifravel(trp, comm, key) ? ResultadoChave.Valida : ResultadoChave.Invalida;
        }
        return ResultadoChave.SemJogoParaTestar;
    }

    static IEnumerable<string> PastasDeJogos(string raiz)
    {
        var vistos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool TemTrp(string g) => File.Exists(Path.Combine(g, "sce_sys", "trophy", "trophy00.trp"));

        foreach (var baseDir in InstallDirs(raiz))
            if (Directory.Exists(baseDir))
                foreach (var g in Directory.EnumerateDirectories(baseDir))
                    if (TemTrp(g) && vistos.Add(Path.GetFullPath(g))) yield return g;

        foreach (var g in PastasNosLogs(raiz)) // apanha o QtLauncher (jogos fora dos install_dirs)
            if (TemTrp(g) && vistos.Add(Path.GetFullPath(g))) yield return g;
    }

    static IEnumerable<string> InstallDirs(string raiz)
    {
        var cfg = Path.Combine(raiz, "config.json");
        if (!File.Exists(cfg)) yield break;
        JsonDocument? doc = null;
        try { doc = JsonDocument.Parse(File.ReadAllText(cfg)); } catch { }
        if (doc == null) yield break;
        using (doc)
            if (doc.RootElement.TryGetProperty("install_dirs", out var arr) && arr.ValueKind == JsonValueKind.Array)
                foreach (var e in arr.EnumerateArray())
                    if (e.TryGetProperty("path", out var p) && p.ValueKind == JsonValueKind.String && p.GetString() is { Length: > 0 } s)
                        yield return s;
    }

    /// <summary>pastas de jogos vistas nos logs (--game ...\eboot.bin)</summary>
    static IEnumerable<string> PastasNosLogs(string raiz)
    {
        foreach (var log in new[] { Path.Combine(raiz, "log", "shadps4.log"), Path.Combine(raiz, "log", "shad_log.txt") })
        {
            string txt;
            try
            {
                if (!File.Exists(log)) continue;
                using var fs = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var n = (int)Math.Min(fs.Length, 512 * 1024);
                var b = new byte[n];
                fs.ReadExactly(b, 0, n);
                txt = Encoding.UTF8.GetString(b);
            }
            catch (IOException) { continue; }
            foreach (Match m in ReGame().Matches(txt))
            {
                var dir = Path.GetDirectoryName(m.Groups[1].Value.Trim().Replace('/', '\\'));
                if (!string.IsNullOrEmpty(dir)) yield return dir;
            }
        }
    }
}

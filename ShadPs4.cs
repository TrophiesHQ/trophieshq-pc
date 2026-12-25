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
///  - jogo limpo: o log e lido a medida que cresce. "sceNpTrophyUnlockTrophy: Unlocking trophy id N" = foi o jogo a
///    desbloquear (um troféu escrito a mao no ficheiro nao aparece); "Applied patch: nome, Offset" = patch/cheat aplicado
///    (os de graficos/desempenho podem ficar ligados, os outros = modo livre). Log desligado/filtrado = nao da para provar.
/// </summary>
public sealed partial class ShadPs4(string raiz, string? chaveHex = null) : IEmulador
{
    public string Nome => "shadPS4";
    public string Raiz { get; } = raiz;
    readonly string? _chaveHex = chaveHex;
    string Log => Path.Combine(Raiz, "log", "shad_log.txt");

    string? _serial, _titulo, _pastaJogo;
    DateTime _logCriado;
    long _pos;
    string _resto = "";
    readonly HashSet<int> _desbloqueios = [];
    readonly SortedSet<string> _livre = [];
    public IReadOnlyCollection<string> Livre => _livre;

    [GeneratedRegex(@"Run: Starting shadps4 emulator")] private static partial Regex ReArranque();
    [GeneratedRegex(@"^\[Lib\.NpTrophy\] <Info> (?:\([^)]*\) )?\S+:\d+ sceNpTrophyUnlockTrophy: Unlocking trophy id (\d+)\s*$")] private static partial Regex ReDesbloqueio();
    [GeneratedRegex(@"Applied patch: (.*?), Offset:")] private static partial Regex RePatch();

    // linhas presas ao canal do shadPS4 ("[Classe] <Nivel> (thread) ficheiro.cpp:N ..."): um titulo de jogo
    // com "Unlocking trophy id 5" la dentro nao chega para fingir um desbloqueio
    [GeneratedRegex(@"^\[Loader\] <Info> (?:\([^)]*\) )?\S+:\d+ Run: Game id: (CUSA\d+) Title: (.+)$")] private static partial Regex ReJogo();
    [GeneratedRegex(@"^\[Kernel\.Fs\] <Info> (?:\([^)]*\) )?\S+:\d+ Mount: Mounted '/app0' -> '(.+)'\s*$")] private static partial Regex ReMontagem();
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

    public JogoAberto? Atualizar()
    {
        try
        {
            var fi = new FileInfo(Log);
            if (!fi.Exists) { _serial = null; _titulo = null; NovaSessao(); return null; }
            // log novo (shadPS4 reaberto) = voltar a ler do inicio
            if (fi.CreationTimeUtc != _logCriado || fi.Length < _pos)
            { _logCriado = fi.CreationTimeUtc; _serial = null; _titulo = null; _pos = 0; _resto = ""; NovaSessao(); }
            if (fi.Length > _pos)
            {
                using var fs = new FileStream(Log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                fs.Seek(_pos, SeekOrigin.Begin);
                var buf = new byte[Math.Min(fi.Length - _pos, 64L * 1024 * 1024)];
                int n = 0, r;
                while (n < buf.Length && (r = fs.Read(buf, n, buf.Length - n)) > 0) n += r;
                _pos += n;
                var texto = _resto + Encoding.UTF8.GetString(buf, 0, n);
                var fim = texto.LastIndexOf('\n');
                _resto = fim < 0 ? texto : texto[(fim + 1)..];
                if (fim >= 0) foreach (var l in texto[..fim].Split('\n')) Linha(l.TrimEnd('\r'));
            }
        }
        catch (IOException) { }
        return _serial == null ? null : new JogoAberto(_serial, _titulo ?? _serial, NpwrEmJogo());
    }

    void NovaSessao() { _desbloqueios.Clear(); _livre.Clear(); _pastaJogo = null; }

    void Linha(string l)
    {
        if (ReArranque().IsMatch(l)) { _serial = null; _titulo = null; NovaSessao(); return; }
        Match m;
        if ((m = ReJogo().Match(l)).Success) { _serial = m.Groups[1].Value; _titulo = m.Groups[2].Value.Trim(); return; }
        if ((m = ReMontagem().Match(l)).Success) { _pastaJogo = m.Groups[1].Value.Trim().Replace('/', '\\'); return; }
        if ((m = ReDesbloqueio().Match(l)).Success)
        {
            if (int.TryParse(m.Groups[1].Value, out var id) && id is >= 0 and < 1024) _desbloqueios.Add(id);
            return;
        }
        if ((m = RePatch().Match(l)).Success)
        {
            var nome = m.Groups[1].Value.Trim();
            if (!Rpcs3.RePatchGrafico().IsMatch(nome)) _livre.Add("patch:" + (nome.Length > 80 ? nome[..80] : nome));
        }
    }

    /// <summary>
    /// o log mostra os desbloqueios? Nao, se estiver desligado, filtrado (as linhas sao de nivel Info) ou cheio
    /// (passado o size_limit o shadPS4 deixa de escrever). Nesse caso nao se acusa ninguem: o troféu vai para revisao.
    /// </summary>
    bool LogCego()
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Raiz, "config.json")));
            if (!doc.RootElement.TryGetProperty("Log", out var lg)) return false;
            if (lg.TryGetProperty("enable", out var en) && en.ValueKind == JsonValueKind.False) return true;
            if (lg.TryGetProperty("size_limit", out var sl) && sl.TryGetInt64(out var lim) && lim > 0 &&
                new FileInfo(Log) is { Exists: true } fi && fi.Length >= lim - 1024 * 1024) return true;
            var filtro = lg.TryGetProperty("filter", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString() ?? "" : "";
            foreach (var t in filtro.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var p = t.Split(':');
                if (p.Length != 2) continue;
                var classe = p[0];
                var tapa = classe is "*" or "Lib" or "Lib.*" or "Lib.NpTrophy";
                if (tapa && p[1] is "Warning" or "Error" or "Critical") return true;
            }
        }
        catch { }
        return false;
    }

    /// <summary>
    /// NPWR em jogo = o do PROPRIO jogo que esta a correr (sce_sys\npbind.dat da pasta montada em /app0, ou da pasta
    /// instalada com o mesmo CUSA). Antes contava qualquer ficheiro de progresso mexido desde o arranque, e assim dava
    /// para editar os troféus de outro jogo enquanto se jogava este. Sem saber a pasta, nao ha NPWR (nada se verifica).
    /// </summary>
    IReadOnlyList<string> NpwrEmJogo()
    {
        string? pasta = _pastaJogo;
        if (pasta == null || !Directory.Exists(pasta))
            pasta = _serial == null ? null : JogosCache().FirstOrDefault(d =>
                Path.GetFileName(d.TrimEnd('\\', '/')).StartsWith(_serial, StringComparison.OrdinalIgnoreCase));
        var npwr = pasta == null ? null : Trp.NpCommId(pasta);
        return npwr != null && ReNpwr().IsMatch(npwr) ? [npwr] : [];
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
                    var cego = LogCego();
                    yield return new FonteTrofeus(npwr, "PS4", f, "TROP.XML", catalogo,
                        Imagens.DePasta(Path.Combine(Raiz, "trophy", npwr, "Icons")),
                        cego ? null : [.. _desbloqueios], [.. _livre], cego);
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

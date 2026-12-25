using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace ConquistasPC;

/// <summary>
/// Le o RPCS3 sem mexer em nada:
///  - log\RPCS3.log (reescrito sempre que o RPCS3 arranca): "SYS: Title:", "SYS: Serial:",
///    "commId = { data='NPWR01199', ... num=0" e "SYS: Stopping emulator";
///    e os desbloqueios feitos PELO JOGO: "sceNpTrophyUnlockTrophy(... trophyId=N" / "Trophy N unlocked" /
///    "platinum trophy (ID = N)". Um troféu escrito à mão no TROPUSR.DAT (ou pelo gestor de troféus) não passa aqui;
///    e o "modo livre" (como o softcore do RetroAchievements): savestate carregado ("SYS: Path: ….SAVESTAT"),
///    gestor de cheats ("Cheat: "), patch que nao e so grafico/desempenho ("PAT: Applied patch (… description='…'")
///    ou "Clocks scale" abaixo de 100. Continuar uma sessao suspensa (o RPCS3 esconde o savestate com "used_") nao conta;
///  - dev_hdd0\home\*\trophy\NPWRxxxxx_00\ (TROPUSR.DAT, TROPCONF.SFM, ICON0.PNG, TROPnnn.PNG).
/// </summary>
public sealed partial class Rpcs3(string raiz) : IEmulador
{
    public string Nome => "RPCS3";
    public string Raiz { get; } = raiz;
    string Log => Path.Combine(Raiz, "log", "RPCS3.log");

    long _pos;
    DateTime _criado;
    string _resto = "";
    string? _serial, _titulo;
    readonly List<string> _npwr = [];
    // desbloqueios vistos no log nesta sessao (sobrevivem ao "Stopping emulator": o troféu pode ser gravado mesmo no fim)
    readonly HashSet<int> _desbloqueios = [];
    readonly HashSet<string> _npwrSessao = [];
    // ajudas vistas nesta sessao (codigos para o site: savestate, cheats, relogio:N, patch:descricao)
    readonly SortedSet<string> _livre = new(StringComparer.Ordinal);
    bool _savestateNovo;

    public IReadOnlyCollection<string> Livre => _livre;

    public static bool Valida(string? pasta) =>
        !string.IsNullOrEmpty(pasta) && File.Exists(Path.Combine(pasta, "rpcs3.exe")) && Directory.Exists(Path.Combine(pasta, "dev_hdd0"));

    /// <summary>pasta do RPCS3 que esta a correr agora (se estiver)</summary>
    public static string? Detetar()
    {
        foreach (var p in Process.GetProcessesByName("rpcs3"))
        {
            try { var d = Path.GetDirectoryName(p.MainModule?.FileName); if (Valida(d)) return d; } catch { }
        }
        return null;
    }

    public bool AAcorrer()
    {
        foreach (var p in Process.GetProcessesByName("rpcs3"))
        {
            try
            {
                // tem de ser o RPCS3 desta pasta
                var f = p.MainModule?.FileName;
                if (f != null && string.Equals(Path.GetDirectoryName(f), Raiz.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch { return true; } // sem permissao para ver o caminho: conta como aberto
        }
        return false;
    }

    // as linhas que contam como prova estao presas ao inicio ("<nivel> <hora> {thread} sceNpTrophy: "): um titulo de
    // jogo (SYS: Title: …) com "Trophy 5 unlocked" ou um commId falso la dentro nao finge nada
    [GeneratedRegex(@"^\S+ [\d:.]+ SYS: Title: (.+)$")] private static partial Regex ReTitulo();
    [GeneratedRegex(@"^\S+ [\d:.]+ SYS: Serial: ([A-Z]{4}\d{5})")] private static partial Regex ReSerial();
    [GeneratedRegex(@"^\S+ [\d:.]+ (?:\{[^}]*\} )?sceNpTrophy: sceNpTrophyCreateContext\(\): commId = \{ data='(NPWR\d{5})'.*?num=(\d+)")] private static partial Regex ReCommId();
    [GeneratedRegex(@"SYS: Stopping emulator")] private static partial Regex ReParou();
    [GeneratedRegex(@"SYS: Booting ")] private static partial Regex ReArranque();
    [GeneratedRegex(@"^\S+ [\d:.]+ (?:\{[^}]*\} )?sceNpTrophy: sceNpTrophyUnlockTrophy\(context=0x[0-9a-fA-F]+, handle=0x[0-9a-fA-F]+, trophyId=(\d+)")] private static partial Regex ReDesbloqueio();
    [GeneratedRegex(@"^\S+ [\d:.]+ (?:\{[^}]*\} )?sceNpTrophy: Trophy (\d+) unlocked")] private static partial Regex ReDesbloqueado();
    [GeneratedRegex(@"^\S+ [\d:.]+ (?:\{[^}]*\} )?sceNpTrophy: .*platinum trophy \(ID = (\d+)\)")] private static partial Regex RePlatina();
    [GeneratedRegex(@"SYS: (?:Path: |Emulator::BootGame: path=').*\.SAVESTAT", RegexOptions.IgnoreCase)] private static partial Regex ReSavestate();
    [GeneratedRegex(@"SYS: Savestate has been moved \(hidden\)")] private static partial Regex ReSuspensao();
    [GeneratedRegex(@"[\\/]used_[^\\/]*\.SAVESTAT", RegexOptions.IgnoreCase)] private static partial Regex ReSavestateUsado();
    [GeneratedRegex(@"PAT: (?:Applied|Failed to apply) patch \(hash='[^']*', description='(.*?)', author='.*\(<- (\d+)")] private static partial Regex RePatch();
    [GeneratedRegex(@"^\S+ [\d:.]+ (?:\{[^}]*\} )?Cheat: ")] private static partial Regex ReCheat();
    [GeneratedRegex(@"^\s+Clocks scale: (\d+)\s*$")] private static partial Regex ReRelogio();
    /// <summary>patches so de graficos/desempenho/correcoes, que nao ajudam a jogar (podem ficar ligados)</summary>
    [GeneratedRegex(@"fps|frame ?rate|frame ?limit|resolution|widescreen|16:9|21:9|ultra ?wide|aspect|blur|bloom|depth of field|\bdof\b|v-?sync|anti-?alias|\b[fms]aa\b|\bmsaa\b|shadow|\bfov\b|field of view|\bhud\b|intro|logo|splash|crash|freeze|stutter|softlock|\blod\b|draw distance|texture|lighting|gamma|brightness|chromatic|film grain|vignette|sharpen|letterbox|black bars|performance|\bfps\b|\bhz\b", RegexOptions.IgnoreCase)] internal static partial Regex RePatchGrafico();

    /// <summary>le o que o RPCS3 escreveu no log desde a ultima vez e devolve o jogo aberto (ou null)</summary>
    public JogoAberto? Atualizar()
    {
        try
        {
            var info = new FileInfo(Log);
            if (!info.Exists) { Limpar(); NovaSessao(); return null; }
            // RPCS3 reaberto = log novo
            if (info.Length < _pos || info.CreationTimeUtc != _criado) { Limpar(); NovaSessao(); _pos = 0; _resto = ""; _criado = info.CreationTimeUtc; }
            if (info.Length > _pos)
            {
                using var fs = new FileStream(Log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                fs.Seek(_pos, SeekOrigin.Begin);
                var buf = new byte[Math.Min(info.Length - _pos, 64L * 1024 * 1024)];
                int n = 0, r;
                while (n < buf.Length && (r = fs.Read(buf, n, buf.Length - n)) > 0) n += r;
                _pos += n;
                var texto = _resto + Encoding.UTF8.GetString(buf, 0, n);
                var fim = texto.LastIndexOf('\n');
                _resto = fim < 0 ? texto : texto[(fim + 1)..];
                if (fim >= 0) foreach (var linha in texto[..fim].Split('\n')) Linha(linha.TrimEnd('\r'));
            }
        }
        catch (IOException) { }
        return _serial == null ? null : new JogoAberto(_serial, _titulo ?? _serial, [.. _npwr]);
    }

    void Limpar() { _serial = null; _titulo = null; _npwr.Clear(); }
    void NovaSessao() { _desbloqueios.Clear(); _npwrSessao.Clear(); _livre.Clear(); _savestateNovo = false; }

    void Linha(string l)
    {
        Match m;
        if (l.Contains("sceNpTrophy"))
        {
            if ((m = ReDesbloqueio().Match(l)).Success || (m = ReDesbloqueado().Match(l)).Success || (m = RePlatina().Match(l)).Success)
            {
                if (int.TryParse(m.Groups[1].Value, out var id) && id is >= 0 and < 1024) _desbloqueios.Add(id);
                return;
            }
        }
        if ((m = ReSavestate().Match(l)).Success)
        {
            _livre.Add("savestate");
            // um savestate ja usado (used_…) e sempre um savestate carregado; um novo pode ser so continuar uma suspensao
            _savestateNovo = !ReSavestateUsado().IsMatch(l);
            return;
        }
        if (ReSuspensao().IsMatch(l)) { if (_savestateNovo) _livre.Remove("savestate"); _savestateNovo = false; return; }
        if ((m = RePatch().Match(l)).Success)
        {
            var desc = m.Groups[1].Value.Trim();
            if (m.Groups[2].Value != "0" && !RePatchGrafico().IsMatch(desc)) _livre.Add("patch:" + (desc.Length > 80 ? desc[..80] : desc));
            return;
        }
        if (ReCheat().IsMatch(l)) { _livre.Add("cheats"); return; }
        if ((m = ReRelogio().Match(l)).Success)
        {
            if (int.TryParse(m.Groups[1].Value, out var escala) && escala < 100) _livre.Add($"relogio:{escala}");
            return;
        }
        if (ReParou().IsMatch(l)) { Limpar(); return; }
        if (ReArranque().IsMatch(l)) { Limpar(); NovaSessao(); return; }
        if ((m = ReTitulo().Match(l)).Success) { _titulo = m.Groups[1].Value.Trim(); return; }
        if ((m = ReSerial().Match(l)).Success) { _serial = m.Groups[1].Value; return; }
        if ((m = ReCommId().Match(l)).Success)
        {
            var npwr = $"{m.Groups[1].Value}_{int.Parse(m.Groups[2].Value):00}";
            if (!_npwr.Contains(npwr)) _npwr.Add(npwr);
            _npwrSessao.Add(npwr);
        }
    }

    [GeneratedRegex(@"^NPWR\d{5}_00$")] public static partial Regex ReNpwr();

    /// <summary>pastas de trofeus de todos os utilizadores do RPCS3</summary>
    public IEnumerable<(string Npwr, string Pasta)> PastasDeTrofeus()
    {
        var home = Path.Combine(Raiz, "dev_hdd0", "home");
        if (!Directory.Exists(home)) yield break;
        foreach (var u in Directory.EnumerateDirectories(home))
        {
            var t = Path.Combine(u, "trophy");
            if (!Directory.Exists(t)) continue;
            foreach (var d in Directory.EnumerateDirectories(t))
            {
                var n = Path.GetFileName(d);
                if (ReNpwr().IsMatch(n) && File.Exists(Path.Combine(d, "TROPUSR.DAT"))) yield return (n, d);
            }
        }
    }

    /// <summary>fontes de troféus: TROPUSR.DAT (progresso) + TROPCONF.SFM (catálogo) + imagens, por NPWR</summary>
    public IEnumerable<FonteTrofeus> Fontes()
    {
        foreach (var (npwr, pasta) in PastasDeTrofeus())
            yield return new FonteTrofeus(
                npwr,
                "PS3",
                Path.Combine(pasta, "TROPUSR.DAT"),
                "TROPCONF.SFM",
                Path.Combine(pasta, "TROPCONF.SFM"),
                Imagens.DePasta(pasta),
                _npwrSessao.Contains(npwr) ? [.. _desbloqueios] : [],
                [.. _livre]);
    }
}

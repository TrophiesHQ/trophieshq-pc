using System.Text.RegularExpressions;

namespace ConquistasPC;

/// <summary>Jogo aberto num emulador: serial/titleid, título, e os NPWR em jogo.</summary>
public sealed record JogoAberto(string Serial, string Titulo, IReadOnlyList<string> Npwr);

/// <summary>
/// Uma fonte de troféus de um jogo: o ficheiro de progresso a vigiar, o catálogo
/// (com o nome que o servidor espera no pacote) e as imagens (nome do site -> caminho).
/// Log: troféus que o próprio emulador escreveu no log que o jogo desbloqueou nesta sessão
/// (só o RPCS3; null = este emulador não o diz). O servidor põe em revisão os que não estiverem lá.
/// </summary>
public sealed record FonteTrofeus(
    string Npwr,
    string Plataforma,
    string Progresso,
    string NomeCatalogo,
    string Catalogo,
    IReadOnlyDictionary<string, string> Imagens,
    IReadOnlyCollection<int>? Log = null,
    IReadOnlyCollection<string>? Livre = null,
    bool SemLog = false);

/// <summary>
/// Um emulador que o vigia sabe ler (RPCS3, shadPS4, … e, mais tarde, Vita3K).
/// O núcleo é portável; só a deteção de processos/caminhos é por emulador.
/// </summary>
public interface IEmulador
{
    /// <summary>nome para mostrar ao utilizador (RPCS3, shadPS4, …)</summary>
    string Nome { get; }

    /// <summary>está um jogo a correr neste emulador agora?</summary>
    bool AAcorrer();

    /// <summary>jogo aberto agora (tirado do log), ou null</summary>
    JogoAberto? Atualizar();

    /// <summary>ajudas vistas na sessao atual (savestate, cheats, patches…): os troféus ganhos com elas não contam</summary>
    IReadOnlyCollection<string> Livre => [];

    /// <summary>as fontes de troféus deste emulador (uma por NPWR com dados)</summary>
    IEnumerable<FonteTrofeus> Fontes();
}

/// <summary>
/// Imagens de troféus com os nomes que o site conhece: ICON0.PNG -> icon0.png e TROPnnn.PNG -> tropNNNN.png.
/// O RPCS3 e o shadPS4 usam os mesmos nomes de ficheiro, por isso a leitura é partilhada.
/// </summary>
public static class Imagens
{
    static readonly Regex ReTrop = new(@"^TROP(\d{3})\.PNG$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static Dictionary<string, string> DePasta(string pasta)
    {
        var d = new Dictionary<string, string>();
        if (!Directory.Exists(pasta)) return d;
        foreach (var f in Directory.EnumerateFiles(pasta, "*.PNG"))
        {
            var n = Path.GetFileName(f);
            if (n.Equals("ICON0.PNG", StringComparison.OrdinalIgnoreCase)) d["icon0.png"] = f;
            else if (ReTrop.Match(n) is { Success: true } m) d[$"trop{int.Parse(m.Groups[1].Value):0000}.png"] = f;
        }
        return d;
    }
}

/// <summary>Ler um ficheiro que o emulador pode estar a escrever nesse momento.</summary>
public static class Fich
{
    public static byte[]? Ler(string f)
    {
        for (var i = 0; i < 5; i++)
        {
            try
            {
                using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var b = new byte[fs.Length];
                fs.ReadExactly(b);
                return b;
            }
            catch (IOException) { Thread.Sleep(200); }
        }
        return null;
    }
}

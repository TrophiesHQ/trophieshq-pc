using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace ConquistasPC;

/// <summary>
/// Atualizacoes. De 6 em 6 horas (e quando se carrega em "Procurar atualizacoes" na janela) pergunta ao site
/// (GET /api/pc/atualizacao) se ha versao nova:
///   "versao\ttamanho\tsha256\tassinatura_hex"
/// Com as atualizacoes automaticas ligadas (Config.AtualizarAuto, por omissao) instala-a logo; senao fica
/// "disponivel" e a janela mostra um botao para instalar.
/// Para instalar descarrega /transferir/TrophiesHQ.exe e so o aceita se o tamanho, o SHA-256, a assinatura
/// ECDSA P-256 (de "trophieshq-pc\0versao\0" + o .exe, com a chave de ChavePublica.cs) e a versao do proprio
/// ficheiro conferirem. Depois corre-o com --atualizar: a versao nova instala-se e pede a esta para sair.
/// So corre na copia instalada (nao no modo portatil).
/// </summary>
static class Atualizador
{
    public enum Fase { Desligado, Nunca, AProcurar, Atualizado, Disponivel, AInstalar, Erro }

    static readonly TimeSpan Primeira = TimeSpan.FromMinutes(2), Intervalo = TimeSpan.FromHours(6);
    public static Version Esta => typeof(Atualizador).Assembly.GetName().Version ?? new Version(0, 0);
    static string Pasta => Path.Combine(Instalador.Pasta, "atualizacao");

    public static Fase Estado { get; private set; } = Fase.Desligado;
    public static DateTime? UltimaVerificacao { get; private set; }
    public static string? Disponivel { get; private set; }
    public static string? Erro { get; private set; }
    public static event Action? Mudou;

    static Config? _cfg;
    static Action<string>? _aoInstalar;
    static CancellationToken _ct;
    static readonly SemaphoreSlim Um = new(1, 1);

    static void Mudar(Fase f, string? erro = null)
    {
        Estado = f;
        Erro = erro;
        try { Mudou?.Invoke(); } catch { }
    }

    /// <summary>ciclo em segundo plano; chama aoInstalar(versao) antes de lancar a versao nova</summary>
    public static async Task Correr(Config cfg, Action<string> aoInstalar, CancellationToken ct)
    {
        if (!Instalador.AInstalada()) return;
        _cfg = cfg;
        _aoInstalar = aoInstalar;
        _ct = ct;
        Mudar(Fase.Nunca);
        Limpar();
        try { await Task.Delay(Primeira, ct); } catch { return; }
        while (!ct.IsCancellationRequested)
        {
            await Verificar(instalar: cfg.AtualizarAuto);
            try { await Task.Delay(Intervalo, ct); } catch { return; }
        }
    }

    /// <summary>"Procurar atualizacoes" na janela: procura ja e, com as automaticas ligadas, instala</summary>
    public static Task ProcurarAgora() => _cfg == null ? Task.CompletedTask : Verificar(instalar: _cfg.AtualizarAuto);

    /// <summary>"Instalar a versao X" na janela</summary>
    public static Task InstalarAgora() => _cfg == null ? Task.CompletedTask : Verificar(instalar: true);

    static async Task Verificar(bool instalar)
    {
        if (_cfg == null || !await Um.WaitAsync(0)) return; // ja ha uma verificacao a decorrer
        try
        {
            Mudar(Fase.AProcurar);
            using var http = Cliente(_cfg.Api);
            var anunciada = await Anunciada(http, _ct);
            UltimaVerificacao = DateTime.Now;
            if (anunciada == null) { Disponivel = null; Mudar(Fase.Atualizado); return; }
            Disponivel = anunciada.Value.versao;
            if (!instalar) { Mudar(Fase.Disponivel); return; }
            Mudar(Fase.AInstalar);
            var exe = await Descarregar(http, anunciada.Value, _ct);
            Registo.Escrever($"atualizacao: v{anunciada.Value.versao} verificada, a instalar");
            _aoInstalar?.Invoke(anunciada.Value.versao);
            Process.Start(new ProcessStartInfo(exe, "--atualizar") { UseShellExecute = false });
            // a versao nova pede-nos para sair (Instalador.SinalSair)
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            Registo.Escrever($"atualizacao: {e.Message}");
            UltimaVerificacao ??= DateTime.Now;
            Mudar(Fase.Erro, e.Message);
        }
        finally { Um.Release(); }
    }

    static HttpClient Cliente(string api)
    {
        var http = new HttpClient { BaseAddress = new Uri(api.TrimEnd('/') + "/"), Timeout = TimeSpan.FromMinutes(5) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"TrophiesHQ-PC/{Esta.ToString(3)}");
        return http;
    }

    /// <summary>a versao anunciada pelo site, se for mais recente do que esta</summary>
    static async Task<(string versao, long tamanho, byte[] sha, byte[] assinatura)?> Anunciada(HttpClient http, CancellationToken ct)
    {
        var linha = (await http.GetStringAsync("api/pc/atualizacao", ct)).Trim();
        if (linha == "") return null;
        var c = linha.Split('\t');
        if (c.Length != 4 || !Version.TryParse(c[0], out var versao) || !long.TryParse(c[1], out var tamanho)) throw new InvalidDataException("resposta do site invalida");
        if (versao <= Esta) return null;
        return (c[0], tamanho, Convert.FromHexString(c[2]), Convert.FromHexString(c[3]));
    }

    /// <summary>descarrega e verifica o .exe anunciado; devolve o caminho</summary>
    static async Task<string> Descarregar(HttpClient http, (string versao, long tamanho, byte[] sha, byte[] assinatura) a, CancellationToken ct)
    {
        var (v, tamanho, sha, assinatura) = a;
        var versao = Version.Parse(v);
        var corpo = await http.GetByteArrayAsync("transferir/TrophiesHQ.exe", ct);
        if (corpo.Length != tamanho) throw new InvalidDataException("tamanho do .exe nao confere");
        if (!SHA256.HashData(corpo).AsSpan().SequenceEqual(sha)) throw new InvalidDataException("SHA-256 do .exe nao confere");
        var cab = Encoding.ASCII.GetBytes($"trophieshq-pc\0{v}\0");
        using (var ec = ECDsa.Create())
        {
            ec.ImportSubjectPublicKeyInfo(Convert.FromBase64String(ChavePublica.Spki), out _);
            byte[] msg = [.. cab, .. corpo];
            if (!ec.VerifyData(msg, assinatura, HashAlgorithmName.SHA256)) throw new InvalidDataException("assinatura do .exe invalida");
        }

        Directory.CreateDirectory(Pasta);
        var destino = Path.Combine(Pasta, $"TrophiesHQ-{v}.exe");
        var temp = destino + ".parcial";
        await File.WriteAllBytesAsync(temp, corpo, ct);
        File.Move(temp, destino, overwrite: true);
        // a versao do proprio ficheiro tem de ser a anunciada
        if (!Version.TryParse(FileVersionInfo.GetVersionInfo(destino).FileVersion, out var doFicheiro) || doFicheiro.ToString(3) != versao.ToString(3))
        {
            File.Delete(destino);
            throw new InvalidDataException("a versao do .exe nao e a anunciada");
        }
        return destino;
    }

    /// <summary>apaga as versoes descarregadas de atualizacoes anteriores (ja instaladas)</summary>
    static void Limpar()
    {
        try { if (Directory.Exists(Pasta)) Directory.Delete(Pasta, true); } catch { /* ainda em uso: fica para a proxima */ }
    }
}

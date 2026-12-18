using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace ConquistasPC;

/// <summary>
/// Atualizacoes automaticas. De 6 em 6 horas pergunta ao site (GET /api/pc/atualizacao) se ha versao nova:
///   "versao\ttamanho\tsha256\tassinatura_hex"
/// Se houver, descarrega /transferir/TrophiesHQ.exe e so o aceita se o tamanho, o SHA-256, a assinatura
/// ECDSA P-256 (de "trophieshq-pc\0versao\0" + o .exe, com a chave de ChavePublica.cs) e a versao do proprio
/// ficheiro conferirem. Depois corre-o com --atualizar: a versao nova instala-se e pede a esta para sair.
/// So corre na copia instalada (nao no modo portatil).
/// </summary>
static class Atualizador
{
    static readonly TimeSpan Primeira = TimeSpan.FromMinutes(2), Intervalo = TimeSpan.FromHours(6);
    static Version Esta => typeof(Atualizador).Assembly.GetName().Version ?? new Version(0, 0);
    static string Pasta => Path.Combine(Instalador.Pasta, "atualizacao");

    /// <summary>ciclo em segundo plano; chama aoInstalar(versao) antes de lancar a versao nova</summary>
    public static async Task Correr(string api, Action<string> aoInstalar, CancellationToken ct)
    {
        if (!Instalador.AInstalada()) return;
        Limpar();
        try { await Task.Delay(Primeira, ct); } catch { return; }
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (await Procurar(api, ct) is { } nova)
                {
                    Registo.Escrever($"atualizacao: v{nova.versao} verificada, a instalar");
                    aoInstalar(nova.versao);
                    Process.Start(new ProcessStartInfo(nova.exe, "--atualizar") { UseShellExecute = false });
                    return; // a versao nova pede-nos para sair (Instalador.SinalSair)
                }
            }
            catch (OperationCanceledException) { return; }
            catch (Exception e) { Registo.Escrever($"atualizacao: {e.Message}"); }
            try { await Task.Delay(Intervalo, ct); } catch { return; }
        }
    }

    /// <summary>devolve o .exe verificado de uma versao mais recente, ou null se nao houver</summary>
    static async Task<(string versao, string exe)?> Procurar(string api, CancellationToken ct)
    {
        using var http = new HttpClient { BaseAddress = new Uri(api.TrimEnd('/') + "/"), Timeout = TimeSpan.FromMinutes(5) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"TrophiesHQ-PC/{Esta.ToString(3)}");
        var linha = (await http.GetStringAsync("api/pc/atualizacao", ct)).Trim();
        if (linha == "") return null;
        var c = linha.Split('\t');
        if (c.Length != 4 || !Version.TryParse(c[0], out var versao) || !long.TryParse(c[1], out var tamanho)) throw new InvalidDataException("resposta do site invalida");
        if (versao <= Esta) return null;
        var sha = Convert.FromHexString(c[2]);
        var assinatura = Convert.FromHexString(c[3]);

        var corpo = await http.GetByteArrayAsync("transferir/TrophiesHQ.exe", ct);
        if (corpo.Length != tamanho) throw new InvalidDataException("tamanho do .exe nao confere");
        if (!SHA256.HashData(corpo).AsSpan().SequenceEqual(sha)) throw new InvalidDataException("SHA-256 do .exe nao confere");
        var cab = Encoding.ASCII.GetBytes($"trophieshq-pc\0{c[0]}\0");
        using (var ec = ECDsa.Create())
        {
            ec.ImportSubjectPublicKeyInfo(Convert.FromBase64String(ChavePublica.Spki), out _);
            byte[] msg = [.. cab, .. corpo];
            if (!ec.VerifyData(msg, assinatura, HashAlgorithmName.SHA256)) throw new InvalidDataException("assinatura do .exe invalida");
        }

        Directory.CreateDirectory(Pasta);
        var destino = Path.Combine(Pasta, $"TrophiesHQ-{c[0]}.exe");
        var temp = destino + ".parcial";
        await File.WriteAllBytesAsync(temp, corpo, ct);
        File.Move(temp, destino, overwrite: true);
        // a versao do proprio ficheiro tem de ser a anunciada
        if (!Version.TryParse(FileVersionInfo.GetVersionInfo(destino).FileVersion, out var doFicheiro) || doFicheiro.ToString(3) != versao.ToString(3))
        {
            File.Delete(destino);
            throw new InvalidDataException("a versao do .exe nao e a anunciada");
        }
        return (c[0], destino);
    }

    /// <summary>apaga as versoes descarregadas de atualizacoes anteriores (ja instaladas)</summary>
    static void Limpar()
    {
        try { if (Directory.Exists(Pasta)) Directory.Delete(Pasta, true); } catch { /* ainda em uso: fica para a proxima */ }
    }
}

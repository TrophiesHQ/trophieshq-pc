using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ConquistasPC;

/// <summary>Definicoes guardadas em %APPDATA%\TrophiesHQ\config.json (a chave vai cifrada com o DPAPI do Windows).</summary>
public sealed class Config
{
    /// <summary>o site oficial; a app liga-se sempre a ele (TROPHIESHQ_SITE muda-o, so para desenvolvimento)</summary>
    public const string SitePadrao = "https://trophieshq.org";

    /// <summary>endereco do site em uso; nao e guardado nem editavel (configs antigas com localhost sao ignoradas)</summary>
    [JsonIgnore]
    public string Api { get; set; } = SitePadrao;
    /// <summary>chave da consola cifrada (so este utilizador do Windows a consegue ler)</summary>
    public string? ChaveCifrada { get; set; }
    public string? Utilizador { get; set; }
    // Emuladores: pasta + se está ligado (vigiado). null na pasta = usar a deteção automática.
    public string? Rpcs3 { get; set; }
    public bool Rpcs3Lig { get; set; } = true;
    /// <summary>pasta de dados do shadPS4 (%APPDATA%\shadPS4)</summary>
    public string? ShadPs4 { get; set; }
    public bool ShadPs4Lig { get; set; } = true;
    /// <summary>trophy key do PS4 (hex de 32), para decifrar o trophy00.trp e mostrar a lista sem o shadPS4 registar</summary>
    public string? ShadPs4Key { get; set; }
    /// <summary>pref-path do Vita3K (a que tem ux0\user)</summary>
    public string? Vita3k { get; set; }
    public bool Vita3kLig { get; set; } = true;
    /// <summary>instalar sozinho as versoes novas da app (senao so avisa e espera pelo botao na janela)</summary>
    public bool AtualizarAuto { get; set; } = true;

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public static string Pasta { get; private set; } = "";
    static string Ficheiro => Path.Combine(Pasta, "config.json");

    /// <summary>pasta das definicoes ate a 0.4.6 (nome antigo da app)</summary>
    public static string PastaAntiga => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ConquistasPC");

    public static Config Carregar(string? ficheiro)
    {
        Pasta = ficheiro != null
            ? Path.GetDirectoryName(Path.GetFullPath(ficheiro))!
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TrophiesHQ");
        // vindo da 0.4.6 ou anterior: traz as definicoes (ligacao a conta, emuladores, registo) da pasta antiga;
        // a chave cifrada com o DPAPI continua a abrir, porque e o mesmo utilizador do Windows
        if (ficheiro == null && !Directory.Exists(Pasta) && File.Exists(Path.Combine(PastaAntiga, "config.json")))
            CopiarPasta(PastaAntiga, Pasta);
        Directory.CreateDirectory(Pasta);
        Config c;
        try { c = JsonSerializer.Deserialize<Config>(File.ReadAllText(Ficheiro)) ?? new Config(); }
        catch { c = new Config(); }
        var dev = Environment.GetEnvironmentVariable("TROPHIESHQ_SITE");
        c.Api = (string.IsNullOrWhiteSpace(dev) ? SitePadrao : dev.Trim()).TrimEnd('/');
        return c;
    }

    static void CopiarPasta(string de, string para)
    {
        Directory.CreateDirectory(para);
        foreach (var f in Directory.GetFiles(de)) File.Copy(f, Path.Combine(para, Path.GetFileName(f)), overwrite: false);
        foreach (var d in Directory.GetDirectories(de)) CopiarPasta(d, Path.Combine(para, Path.GetFileName(d)));
    }

    public void Guardar()
    {
        var tmp = Ficheiro + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
        File.Move(tmp, Ficheiro, true);
    }

    public string? Chave
    {
        get
        {
            if (string.IsNullOrEmpty(ChaveCifrada)) return null;
            try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(ChaveCifrada), null, DataProtectionScope.CurrentUser)); }
            catch { return null; }
        }
        set => ChaveCifrada = value == null ? null
            : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser));
    }
}

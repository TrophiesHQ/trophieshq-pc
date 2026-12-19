using System.Diagnostics;
using Microsoft.Win32;
using static ConquistasPC.L;

namespace ConquistasPC;

/// <summary>
/// O TrophiesHQ.exe instala-se sozinho (sem programa de instalacao a parte, sem pedir administrador):
///   - copia-se para %LOCALAPPDATA%\Programs\TrophiesHQ
///   - atalho no menu Iniciar, arranque com o Windows, entrada em "Aplicacoes instaladas" (para desinstalar)
///   - abrir uma versao mais recente atualiza a instalada
/// "--portatil" corre sem instalar; "--desinstalar" remove tudo; "--atualizar" (vindo do Atualizador) nao pergunta.
/// Ate a 0.4.6 a app chamava-se ConquistasPC (Programs\ConquistasPC\ConquistasPC.exe): uma instalacao dessas
/// conta como versao instalada, fecha-se e apaga-se, e as definicoes passam para a pasta nova (ver Config.Carregar).
/// </summary>
static class Instalador
{
    public const string Nome = "TrophiesHQ";
    const string NomeAntigo = "ConquistasPC";
    /// <summary>sinal com que uma instalacao nova pede a versao a correr para sair</summary>
    public const string SinalSair = @"Local\TrophiesHQ-sair";
    const string SinalSairAntigo = @"Local\ConquistasPC-sair";
    const string Desinstalar_ = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\";
    const string ChaveArranque = @"Software\Microsoft\Windows\CurrentVersion\Run";

    static string Programas => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");
    public static string Pasta => Path.Combine(Programas, Nome);
    public static string Exe => Path.Combine(Pasta, Nome + ".exe");
    static string PastaAntiga => Path.Combine(Programas, NomeAntigo);
    static string ExeAntigo => Path.Combine(PastaAntiga, NomeAntigo + ".exe");
    static string Atalho => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "TrophiesHQ PC.lnk");
    /// <summary>atalho das versoes antes do nome TrophiesHQ: apaga-se ao instalar/desinstalar</summary>
    static string AtalhoAntigo => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Troph" + "yHQ PC.lnk");
    static Version Esta => typeof(Instalador).Assembly.GetName().Version ?? new Version(0, 0);

    static bool Igual(string? a, string b) => a != null && string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
    public static bool AInstalada() => Igual(Environment.ProcessPath, Exe);

    static Version? VersaoDe(string exe) =>
        File.Exists(exe) && FileVersionInfo.GetVersionInfo(exe) is { FileVersion: { } v } && Version.TryParse(v, out var x) ? x : null;

    /// <summary>
    /// Chamado no arranque. Devolve true se a app deve continuar a correr aqui (ja esta instalada ou e portatil);
    /// false se instalou/atualizou e arrancou a copia instalada (esta deve sair).
    /// </summary>
    public static bool Preparar(string[] args)
    {
        if (args.Contains("--desinstalar")) { Desinstalar(); return false; }
        if (args.Contains("--portatil") || AInstalada()) return true;

        // a instalada pode ainda ser a antiga (ConquistasPC)
        Version? instalada = VersaoDe(Exe) ?? VersaoDe(ExeAntigo);

        string pergunta = instalada == null
            ? T("Instalar o TrophiesHQ PC neste computador?\n\nFica no menu Iniciar, arranca com o Windows e envia os troféus dos teus emuladores (RPCS3, shadPS4, Vita3K) para a tua conta.",
                "Install TrophiesHQ PC on this computer?\n\nIt goes in the Start menu, starts with Windows and sends your emulator trophies (RPCS3, shadPS4, Vita3K) to your account.")
            : instalada < Esta
                ? T($"Atualizar o TrophiesHQ PC da versão {instalada.ToString(3)} para a {Esta.ToString(3)}?", $"Update TrophiesHQ PC from version {instalada.ToString(3)} to {Esta.ToString(3)}?")
                : "";
        if (pergunta == "")
        {
            // ja ha uma versao igual ou mais recente instalada: abre essa
            Process.Start(new ProcessStartInfo(File.Exists(Exe) ? Exe : ExeAntigo) { UseShellExecute = true });
            return false;
        }
        // --atualizar: lancado pela versao instalada depois de verificar a assinatura (ver Atualizador.cs)
        var r = args.Contains("--atualizar") && instalada != null
            ? DialogResult.Yes
            : MessageBox.Show(pergunta, "TrophiesHQ PC", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1);
        if (r == DialogResult.Cancel) return false;
        if (r == DialogResult.No) return true; // corre sem instalar

        try
        {
            FecharInstalada();
            Directory.CreateDirectory(Pasta);
            CopiarComEspera(Environment.ProcessPath!, Exe);
            CriarAtalho();
            using (var k = Registry.CurrentUser.CreateSubKey(ChaveArranque))
            {
                k.SetValue(Nome, $"\"{Exe}\"");
                k.DeleteValue(NomeAntigo, false);
            }
            using (var k = Registry.CurrentUser.CreateSubKey(Desinstalar_ + Nome))
            {
                k.SetValue("DisplayName", "TrophiesHQ PC");
                k.SetValue("DisplayVersion", Esta.ToString(3));
                k.SetValue("Publisher", "TrophiesHQ");
                k.SetValue("DisplayIcon", Exe);
                k.SetValue("InstallLocation", Pasta);
                k.SetValue("UninstallString", $"\"{Exe}\" --desinstalar");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("EstimatedSize", (int)(new FileInfo(Exe).Length / 1024), RegistryValueKind.DWord);
            }
            try { Registry.CurrentUser.DeleteSubKeyTree(Desinstalar_ + NomeAntigo, false); } catch { }
            Process.Start(new ProcessStartInfo(Exe) { UseShellExecute = true });
            return false;
        }
        catch (Exception e)
        {
            MessageBox.Show(T($"Não consegui instalar: {e.Message}\n\nO TrophiesHQ PC vai correr sem instalar.", $"Couldn't install: {e.Message}\n\nTrophiesHQ PC will run without installing."),
                "TrophiesHQ PC", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return true;
        }
    }

    /// <summary>
    /// Chamado pela copia instalada uns segundos depois de arrancar: apaga o que ficou da app com o nome antigo
    /// (a pasta do programa e, se as definicoes ja estao na pasta nova, a pasta antiga das definicoes).
    /// </summary>
    public static void LimparAntiga()
    {
        if (!AInstalada()) return;
        try { if (Directory.Exists(PastaAntiga)) { Directory.Delete(PastaAntiga, true); Registo.Escrever("apagada a instalacao antiga (ConquistasPC)"); } }
        catch (Exception e) { Registo.Escrever($"instalacao antiga ainda em uso: {e.Message}"); }
        try
        {
            if (Directory.Exists(Config.PastaAntiga) && File.Exists(Path.Combine(Config.Pasta, "config.json")) && !Igual(Config.PastaAntiga, Config.Pasta))
            { Directory.Delete(Config.PastaAntiga, true); Registo.Escrever("definicoes antigas apagadas (ja estao em %APPDATA%\\TrophiesHQ)"); }
        }
        catch { }
    }

    /// <summary>
    /// copia o exe por cima do instalado; a versao que acabou de sair (ou o antivirus a analisa-la) pode ainda
    /// segurar o ficheiro uns instantes, por isso tenta durante ate 10 s antes de desistir
    /// </summary>
    static void CopiarComEspera(string de, string para)
    {
        for (var i = 0; ; i++)
        {
            try { File.Copy(de, para, overwrite: true); return; }
            catch (Exception e) when (i < 20 && e is IOException or UnauthorizedAccessException) { Thread.Sleep(500); }
        }
    }

    /// <summary>fecha a copia instalada que esteja a correr, nova ou antiga (para a poder substituir)</summary>
    static void FecharInstalada()
    {
        // pede-lhe para sair (tira o icone do tabuleiro); matar a forca deixa um icone
        // "fantasma" com o mesmo exe+UID, e o Windows apaga-o junto com o icone da versao nova
        foreach (var nome in new[] { SinalSair, SinalSairAntigo })
            try { if (EventWaitHandle.TryOpenExisting(nome, out var sinal)) using (sinal) sinal.Set(); } catch { }
        foreach (var p in Process.GetProcessesByName(Nome).Concat(Process.GetProcessesByName(NomeAntigo)))
        {
            try
            {
                if (p.Id == Environment.ProcessId) continue;
                var f = p.MainModule?.FileName;
                if (!Igual(f, Exe) && !Igual(f, ExeAntigo)) continue;
                if (!p.WaitForExit(5000)) { p.Kill(); p.WaitForExit(5000); }
            }
            catch { /* sem acesso: a copia falha e a pessoa ve o aviso */ }
            finally { p.Dispose(); }
        }
    }

    static void CriarAtalho()
    {
        // atalho .lnk pelo WScript.Shell (vem com o Windows); substitui o que apontava para o exe antigo
        var tipo = Type.GetTypeFromProgID("WScript.Shell");
        if (tipo == null) return;
        dynamic shell = Activator.CreateInstance(tipo)!;
        try { if (File.Exists(AtalhoAntigo)) File.Delete(AtalhoAntigo); } catch { }
        dynamic a = shell.CreateShortcut(Atalho);
        a.TargetPath = Exe;
        a.WorkingDirectory = Pasta;
        a.Description = "TrophiesHQ PC";
        a.IconLocation = Exe + ",0";
        a.Save();
    }

    static void Desinstalar()
    {
        if (MessageBox.Show(T("Desinstalar o TrophiesHQ PC?", "Uninstall TrophiesHQ PC?"), "TrophiesHQ PC", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        var apagarDados = MessageBox.Show(
            T("Apagar também as definições deste PC (a ligação à tua conta)?\n\nAs tuas conquistas no site não são apagadas.",
              "Also delete this PC's settings (the link to your account)?\n\nYour achievements on the site are not deleted."),
            "TrophiesHQ PC", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

        FecharInstalada();
        try { using var k = Registry.CurrentUser.OpenSubKey(ChaveArranque, true); k?.DeleteValue(Nome, false); k?.DeleteValue(NomeAntigo, false); } catch { }
        foreach (var n in new[] { Nome, NomeAntigo }) try { Registry.CurrentUser.DeleteSubKeyTree(Desinstalar_ + n, false); } catch { }
        try { if (File.Exists(Atalho)) File.Delete(Atalho); } catch { }
        try { if (File.Exists(AtalhoAntigo)) File.Delete(AtalhoAntigo); } catch { }
        if (apagarDados)
            foreach (var n in new[] { Nome, NomeAntigo })
                try { Directory.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), n), true); } catch { }

        MessageBox.Show(T("O TrophiesHQ PC foi desinstalado.", "TrophiesHQ PC has been uninstalled."), "TrophiesHQ PC");
        // o proprio .exe so pode ser apagado depois de este processo sair (logo a seguir)
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c timeout /t 2 /nobreak >nul & rmdir /s /q \"{Pasta}\" & rmdir /s /q \"{PastaAntiga}\"")
        { CreateNoWindow = true, UseShellExecute = false });
    }
}

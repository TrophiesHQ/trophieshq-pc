using System.Diagnostics;
using Microsoft.Win32;
using static ConquistasPC.L;

namespace ConquistasPC;

/// <summary>
/// O ConquistasPC.exe instala-se sozinho (sem programa de instalacao a parte, sem pedir administrador):
///   - copia-se para %LOCALAPPDATA%\Programs\ConquistasPC
///   - atalho no menu Iniciar, arranque com o Windows, entrada em "Aplicacoes instaladas" (para desinstalar)
///   - abrir uma versao mais recente atualiza a instalada
/// "--portatil" corre sem instalar; "--desinstalar" remove tudo.
/// </summary>
static class Instalador
{
    const string Nome = "ConquistasPC";
    /// <summary>sinal com que uma instalacao nova pede a versao a correr para sair</summary>
    public const string SinalSair = @"Local\ConquistasPC-sair";
    const string ChaveDesinstalar = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\ConquistasPC";
    const string ChaveArranque = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static string Pasta => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", Nome);
    public static string Exe => Path.Combine(Pasta, Nome + ".exe");
    static string Atalho => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "TrophiesHQ PC.lnk");
    /// <summary>atalho das versoes antigas (antes do nome TrophiesHQ): apaga-se ao instalar/desinstalar</summary>
    static string AtalhoAntigo => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Troph" + "yHQ PC.lnk");
    static Version Esta => typeof(Instalador).Assembly.GetName().Version ?? new Version(0, 0);

    public static bool AInstalada() =>
        string.Equals(Path.GetFullPath(Environment.ProcessPath ?? ""), Path.GetFullPath(Exe), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Chamado no arranque. Devolve true se a app deve continuar a correr aqui (ja esta instalada ou e portatil);
    /// false se instalou/atualizou e arrancou a copia instalada (esta deve sair).
    /// </summary>
    public static bool Preparar(string[] args)
    {
        if (args.Contains("--desinstalar")) { Desinstalar(); return false; }
        if (args.Contains("--portatil") || AInstalada()) return true;

        Version? instalada = null;
        if (File.Exists(Exe)) instalada = FileVersionInfo.GetVersionInfo(Exe) is { FileVersion: { } v } && Version.TryParse(v, out var x) ? x : null;

        string pergunta = instalada == null
            ? T("Instalar o TrophiesHQ PC neste computador?\n\nFica no menu Iniciar, arranca com o Windows e envia os troféus dos teus emuladores (RPCS3, shadPS4, Vita3K) para a tua conta.",
                "Install TrophiesHQ PC on this computer?\n\nIt goes in the Start menu, starts with Windows and sends your emulator trophies (RPCS3, shadPS4, Vita3K) to your account.")
            : instalada < Esta
                ? T($"Atualizar o TrophiesHQ PC da versão {instalada.ToString(3)} para a {Esta.ToString(3)}?", $"Update TrophiesHQ PC from version {instalada.ToString(3)} to {Esta.ToString(3)}?")
                : "";
        if (pergunta == "")
        {
            // ja ha uma versao igual ou mais recente instalada: abre essa
            Process.Start(new ProcessStartInfo(Exe) { UseShellExecute = true });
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
            File.Copy(Environment.ProcessPath!, Exe, overwrite: true);
            CriarAtalho();
            using (var k = Registry.CurrentUser.CreateSubKey(ChaveArranque)) k.SetValue(Nome, $"\"{Exe}\"");
            using (var k = Registry.CurrentUser.CreateSubKey(ChaveDesinstalar))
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

    /// <summary>fecha a copia instalada que esteja a correr (para a poder substituir)</summary>
    static void FecharInstalada()
    {
        foreach (var p in Process.GetProcessesByName(Nome))
        {
            try
            {
                if (p.Id == Environment.ProcessId) continue;
                if (!string.Equals(p.MainModule?.FileName, Exe, StringComparison.OrdinalIgnoreCase)) continue;
                // pede-lhe para sair (tira o icone do tabuleiro); matar a forca deixa um icone
                // "fantasma" com o mesmo exe+UID, e o Windows apaga-o junto com o icone da versao nova
                if (EventWaitHandle.TryOpenExisting(SinalSair, out var sinal)) using (sinal) sinal.Set();
                if (!p.WaitForExit(5000)) { p.Kill(); p.WaitForExit(5000); }
            }
            catch { /* sem acesso: a copia falha e a pessoa ve o aviso */ }
            finally { p.Dispose(); }
        }
    }

    static void CriarAtalho()
    {
        // atalho .lnk pelo WScript.Shell (vem com o Windows)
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
        try { using var k = Registry.CurrentUser.OpenSubKey(ChaveArranque, true); k?.DeleteValue(Nome, false); } catch { }
        try { Registry.CurrentUser.DeleteSubKeyTree(ChaveDesinstalar, false); } catch { }
        try { if (File.Exists(Atalho)) File.Delete(Atalho); } catch { }
        try { if (File.Exists(AtalhoAntigo)) File.Delete(AtalhoAntigo); } catch { }
        if (apagarDados)
            try { Directory.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Nome), true); } catch { }

        MessageBox.Show(T("O TrophiesHQ PC foi desinstalado.", "TrophiesHQ PC has been uninstalled."), "TrophiesHQ PC");
        // o proprio .exe so pode ser apagado depois de este processo sair (logo a seguir)
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c timeout /t 2 /nobreak >nul & rmdir /s /q \"{Pasta}\"")
        { CreateNoWindow = true, UseShellExecute = false });
    }
}

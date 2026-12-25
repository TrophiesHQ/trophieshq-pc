using System.Diagnostics;
using Microsoft.Win32;
using static ConquistasPC.L;

namespace ConquistasPC;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        // instala-se/atualiza-se sozinho na primeira vez (ver Instalador.cs)
        if (!Instalador.Preparar(args)) return;

        // uma so copia a correr
        using var unico = new Mutex(true, @"Local\TrophiesHQ-vigia", out var primeiro);
        if (!primeiro) { MessageBox.Show(T("O TrophiesHQ PC já está a correr (ícone ao lado do relógio).", "TrophiesHQ PC is already running (icon next to the clock)."), "TrophiesHQ PC"); return; }

        var i = Array.IndexOf(args, "--config");
        var cfg = Config.Carregar(i >= 0 && i + 1 < args.Length ? args[i + 1] : null);
        Application.Run(new Bandeja(cfg));
    }
}

/// <summary>Icone ao lado do relogio, com menu, e o ciclo do vigia por tras.</summary>
sealed class Bandeja : ApplicationContext
{
    readonly Config _cfg;
    readonly NotifyIcon _icone;
    readonly ToolStripMenuItem _estado, _arranque;
    readonly SynchronizationContext _ui;
    CancellationTokenSource? _parar;
    JanelaAtividade? _janela;
    readonly CancellationTokenSource _fim = new();

    const string ChaveArranque = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public Bandeja(Config cfg)
    {
        _cfg = cfg;
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _estado = new ToolStripMenuItem(T("A arrancar…", "Starting…")) { Enabled = false };
        _arranque = new ToolStripMenuItem(T("Arrancar com o Windows", "Start with Windows"), null, (_, _) => AlternarArranque()) { Checked = ArrancaComWindows() };
        var menu = new ContextMenuStrip();
        var abrirJanela = new ToolStripMenuItem(T("Abrir TrophiesHQ", "Open TrophiesHQ"), null, (_, _) => AbrirJanela());
        abrirJanela.Font = new Font(abrirJanela.Font, FontStyle.Bold);
        menu.Items.AddRange([
            abrirJanela,
            _estado,
            new ToolStripSeparator(),
            new ToolStripMenuItem(T("Abrir o meu perfil", "Open my profile"), null, (_, _) => AbrirPerfil()),
            new ToolStripMenuItem(T("Emuladores…", "Emulators…"), null, (_, _) => { if (AbrirEmuladores()) Reiniciar(); }),
            new ToolStripMenuItem(T("Ligar a outra conta…", "Connect to another account…"), null, (_, _) => { if (Ligar()) Reiniciar(); }),
            _arranque,
            new ToolStripMenuItem(T("Ver registo", "View log"), null, (_, _) => Abrir(Path.Combine(Config.Pasta, "vigia.log"))),
            new ToolStripSeparator(),
            new ToolStripMenuItem(T("Sair", "Quit"), null, (_, _) => Sair()),
        ]);
        _icone = new NotifyIcon { Icon = Marca.Icone(SystemInformation.SmallIconSize), Text = "TrophiesHQ PC", ContextMenuStrip = menu, Visible = true };
        _icone.DoubleClick += (_, _) => AbrirJanela();

        OuvirPedidoDeSaida();
        if (_cfg.Chave == null && !Ligar()) { Sair(); return; }

        AutoDetetar(); // RPCS3, shadPS4 e Vita3K detetam-se sozinhos
        // precisa de pelo menos um emulador ligado; se nenhum, abre a janela dos emuladores
        if (!TemEmulador()) { AbrirEmuladores(); if (!TemEmulador()) { Sair(); return; } }
        Arrancar();
        // atualizacoes manuais: avisa uma vez por versao nova; clicar no aviso abre a janela
        string? avisada = null;
        Atualizador.Mudou += () =>
        {
            if (Atualizador.Estado != Atualizador.Fase.Disponivel || Atualizador.Disponivel is not { } v || v == avisada) return;
            avisada = v;
            _ui.Post(_ => _icone.ShowBalloonTip(10000, "TrophiesHQ PC",
                T($"Há uma versão nova ({v}). Abre o TrophiesHQ para a instalar.", $"A new version ({v}) is available. Open TrophiesHQ to install it."), ToolTipIcon.Info), null);
        };
        _icone.BalloonTipClicked += (_, _) => { if (Atualizador.Estado == Atualizador.Fase.Disponivel) AbrirJanela(); };
        _ = Atualizador.Correr(_cfg,
            v => _ui.Post(_ => _icone.ShowBalloonTip(6000, "TrophiesHQ PC", T($"A atualizar para a versão {v}…", $"Updating to version {v}…"), ToolTipIcon.Info), null),
            _fim.Token);
        // volta a registar o icone daqui a uns segundos: se a versao anterior foi fechada a forca,
        // o Windows pode apagar o nosso icone ao limpar o dela (mesmo exe e UID)
        var t = new System.Windows.Forms.Timer { Interval = 5000 };
        t.Tick += (_, _) => { t.Dispose(); MostrarIcone(); };
        // depois de a versao anterior ter saido: apaga o que resta da app com o nome antigo (ConquistasPC)
        _ = Task.Run(async () => { await Task.Delay(TimeSpan.FromSeconds(10)); Instalador.LimparAntiga(); });
        t.Start();
    }

    void MostrarIcone()
    {
        if (!_icone.Visible) return;
        _icone.Visible = false;
        _icone.Visible = true;
    }

    /// <summary>uma instalacao nova pede para sairmos (ver Instalador.FecharInstalada)</summary>
    void OuvirPedidoDeSaida()
    {
        var sinal = new EventWaitHandle(false, EventResetMode.AutoReset, Instalador.SinalSair);
        ThreadPool.RegisterWaitForSingleObject(sinal, (_, _) => _ui.Post(_ => Sair(), null), null, Timeout.Infinite, true);
    }

    void Arrancar()
    {
        _parar = new CancellationTokenSource();
        var ct = _parar.Token;
        var emuladores = Emuladores();
        var vigia = new Vigia(emuladores, new Api(_cfg.Api, _cfg.Chave),
            s => _ui.Post(_ => Estado(s), null),
            (t, jogo) => _ui.Post(_ => _icone.ShowBalloonTip(6000, T("🏆 Conquista desbloqueada", "🏆 Achievement unlocked"), $"{t.Nome}  (+{t.Pontos} pts)\n{jogo}", ToolTipIcon.None), null),
            (t, jogo) => _ui.Post(_ => _icone.ShowBalloonTip(12000, T("⚠ Troféu não aceite", "⚠ Trophy not accepted"),
                T($"{t.Nome} ({jogo}) foi desbloqueado fora do jogo e não conta. Repõe os troféus do jogo no emulador e ganha-o a jogar.",
                  $"{t.Nome} ({jogo}) was unlocked outside the game and doesn't count. Reset the game's trophies in the emulator and earn it by playing."), ToolTipIcon.Warning), null),
            (t, jogo) => _ui.Post(_ => _icone.ShowBalloonTip(12000, T("⚠ Troféu não conta (modo livre)", "⚠ Trophy doesn't count (free mode)"),
                T($"{t.Nome} ({jogo}) foi ganho com savestate, cheats ou patches. Para contar, repõe os troféus do jogo e ganha-o sem ajudas.",
                  $"{t.Nome} ({jogo}) was earned with a savestate, cheats or patches. To count, reset the game's trophies and earn it without help."), ToolTipIcon.Warning), null),
            (t, jogo) => _ui.Post(_ => _icone.ShowBalloonTip(12000, T("⚠ Troféu não conta", "⚠ Trophy doesn't count"),
                T($"{t.Nome} ({jogo}): {t.Motivo}. Repõe o troféu e volta a ganhá-lo com a app aberta.",
                  $"{t.Nome} ({jogo}): {t.MotivoEn ?? t.Motivo}. Reset the trophy and earn it again with the app open."), ToolTipIcon.Warning), null));
        Registo.Escrever($"arranque: site {_cfg.Api}, conta {_cfg.Utilizador}, emuladores: {string.Join(", ", emuladores.Select(e => e.Nome))}");
        Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try { await vigia.Correr(ct); }
                catch (OperationCanceledException) { return; }
                catch (Recusado e) when (e.Estado == System.Net.HttpStatusCode.Unauthorized)
                {
                    Registo.Escrever("o site já não aceita a chave deste PC");
                    _ui.Post(_ => { Estado(T("Desligado da conta", "Disconnected from account")); if (Ligar()) Reiniciar(); }, null);
                    return;
                }
                catch (Recusado e)
                {
                    Registo.Escrever($"recusado: {e.Message}");
                    _ui.Post(_ => { Estado(T("Recusado pelo site", "Refused by the site")); _icone.ShowBalloonTip(10000, "TrophiesHQ PC", T($"O site recusou este PC: {e.Message}", $"The site refused this PC: {e.Message}"), ToolTipIcon.Warning); }, null);
                    try { await Task.Delay(TimeSpan.FromMinutes(5), ct); } catch { return; }
                }
            }
        }, ct);
    }

    void Reiniciar() { _parar?.Cancel(); Arrancar(); }

    /// <summary>a janela com o estado e a atividade (uma só; se já estiver aberta, vem para a frente)</summary>
    void AbrirJanela()
    {
        if (_janela is { IsDisposed: false })
        {
            if (_janela.WindowState == FormWindowState.Minimized) _janela.WindowState = FormWindowState.Normal;
            _janela.Activate();
            return;
        }
        _janela = new JanelaAtividade(_cfg, () => { if (AbrirEmuladores()) Reiniciar(); });
        _janela.FormClosed += (_, _) => _janela = null;
        _janela.Show();
        _janela.Activate();
    }

    void Estado(string s)
    {
        _estado.Text = s;
        var t = $"TrophiesHQ PC · {s}";
        _icone.Text = t.Length > 63 ? t[..63] : t;
    }

    bool Ligar()
    {
        using var j = new JanelaLigar(_cfg);
        var ok = j.ShowDialog() == DialogResult.OK;
        MostrarIcone();
        return ok;
    }

    /// <summary>preenche as pastas dos emuladores ainda não configurados, por deteção automática</summary>
    void AutoDetetar()
    {
        var mudou = false;
        if (_cfg.Rpcs3 == null && Rpcs3.Detetar() is { } r) { _cfg.Rpcs3 = r; mudou = true; }
        if (_cfg.ShadPs4 == null && ShadPs4.Detetar() is { } s) { _cfg.ShadPs4 = s; mudou = true; }
        if (_cfg.Vita3k == null && Vita3k.Detetar() is { } v) { _cfg.Vita3k = v; mudou = true; }
        if (mudou) _cfg.Guardar();
    }

    bool AbrirEmuladores()
    {
        using var j = new JanelaEmuladores(_cfg);
        return j.ShowDialog() == DialogResult.OK;
    }

    bool TemEmulador() =>
        (_cfg.Rpcs3Lig && Rpcs3.Valida(_cfg.Rpcs3)) ||
        (_cfg.ShadPs4Lig && ShadPs4.Valida(_cfg.ShadPs4)) ||
        (_cfg.Vita3kLig && Vita3k.Valida(_cfg.Vita3k));

    IReadOnlyList<IEmulador> Emuladores()
    {
        var l = new List<IEmulador>();
        if (_cfg.Rpcs3Lig && Rpcs3.Valida(_cfg.Rpcs3)) l.Add(new Rpcs3(_cfg.Rpcs3!));
        if (_cfg.ShadPs4Lig && ShadPs4.Valida(_cfg.ShadPs4)) l.Add(new ShadPs4(_cfg.ShadPs4!, _cfg.ShadPs4Key));
        if (_cfg.Vita3kLig && Vita3k.Valida(_cfg.Vita3k)) l.Add(new Vita3k(_cfg.Vita3k!));
        return l;
    }

    void AbrirPerfil() => Abrir(_cfg.Utilizador != null ? $"{_cfg.Api.TrimEnd('/')}/u/{Uri.EscapeDataString(_cfg.Utilizador)}" : _cfg.Api);

    static void Abrir(string alvo)
    {
        try { Process.Start(new ProcessStartInfo(alvo) { UseShellExecute = true }); } catch { }
    }

    static bool ArrancaComWindows()
    {
        using var k = Registry.CurrentUser.OpenSubKey(ChaveArranque);
        return k?.GetValue(Instalador.Nome) is string;
    }

    void AlternarArranque()
    {
        using var k = Registry.CurrentUser.CreateSubKey(ChaveArranque);
        if (ArrancaComWindows()) k.DeleteValue(Instalador.Nome, false);
        else k.SetValue(Instalador.Nome, $"\"{Environment.ProcessPath}\"");
        _arranque.Checked = ArrancaComWindows();
    }

    void Sair()
    {
        _janela?.Close();
        _parar?.Cancel();
        _fim.Cancel();
        _icone.Visible = false;
        _icone.Dispose();
        ExitThread();
    }
}

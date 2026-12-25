using System.Diagnostics;
using static ConquistasPC.L;

namespace ConquistasPC;

/// <summary>
/// A janela da app: o que está a acontecer agora (site, emuladores, jogo aberto, verificação) e a atividade
/// recente (troféus verificados, não aceites, rejeitados, histórico, ligação). Não repete o perfil do site:
/// cada linha leva à página de verificação do jogo.
/// </summary>
sealed class JanelaAtividade : Form
{
    readonly Config _cfg;
    readonly Label _site = Valor(), _conta = Valor(), _emuladores = Valor(), _jogo = Valor(), _verificacao = Valor(), _seguidos = Valor();
    readonly ListView _lista;
    readonly Button _verificar, _procurar;
    readonly Label _versao = Valor();
    readonly CheckBox _auto;
    readonly System.Windows.Forms.Timer _relogio = new() { Interval = 1000 };
    DateTime? _primeiro;
    int _total = -1;

    static readonly Color Verde = Color.FromArgb(22, 128, 61), Vermelho = Color.FromArgb(190, 18, 60),
        Laranja = Color.FromArgb(180, 83, 9), Cinza = Color.FromArgb(100, 100, 110);

    public JanelaAtividade(Config cfg, Action emuladores)
    {
        _cfg = cfg;
        Text = "TrophiesHQ PC";
        Icon = Marca.Janela();
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(620, 460);
        ClientSize = new Size(760, 560);
        Font = new Font("Segoe UI", 9f);

        // ---- estado agora ----
        var estado = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(12, 10, 12, 6) };
        estado.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        estado.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var titulo = new Label { Text = T("Estado agora", "Right now"), AutoSize = true, Font = new Font(Font.FontFamily, 11f, FontStyle.Bold), Margin = new Padding(0, 0, 0, 6) };
        estado.Controls.Add(titulo, 0, 0);
        estado.SetColumnSpan(titulo, 2);
        void Linha(string rotulo, Label valor)
        {
            estado.Controls.Add(new Label { Text = rotulo, AutoSize = true, ForeColor = Cinza, Margin = new Padding(0, 3, 16, 3) });
            estado.Controls.Add(valor);
        }
        Linha(T("Site", "Site"), _site);
        Linha(T("Conta", "Account"), _conta);
        Linha(T("Emuladores", "Emulators"), _emuladores);
        Linha(T("Jogo aberto", "Game open"), _jogo);
        Linha(T("Verificação", "Verification"), _verificacao);
        Linha(T("Jogos seguidos", "Games followed"), _seguidos);

        // ---- atualizações ----
        var atual = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, Padding = new Padding(12, 6, 12, 4) };
        atual.Controls.Add(new Label { Text = T("Atualizações", "Updates"), AutoSize = true, Font = new Font(Font.FontFamily, 11f, FontStyle.Bold), Margin = new Padding(0, 0, 0, 4) });
        atual.Controls.Add(_versao);
        var linhaAtual = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 0) };
        _procurar = new Button { AutoSize = true, Padding = new Padding(6, 2, 6, 2) };
        _procurar.Click += (_, _) => _ = Atualizador.Estado == Atualizador.Fase.Disponivel ? Atualizador.InstalarAgora() : Atualizador.ProcurarAgora();
        _auto = new CheckBox { Text = T("Instalar atualizações automaticamente", "Install updates automatically"), AutoSize = true, Checked = cfg.AtualizarAuto, Margin = new Padding(14, 6, 0, 0) };
        _auto.CheckedChanged += (_, _) =>
        {
            _cfg.AtualizarAuto = _auto.Checked;
            try { _cfg.Guardar(); } catch { }
        };
        linhaAtual.Controls.Add(_procurar);
        linhaAtual.Controls.Add(_auto);
        atual.Controls.Add(linhaAtual);

        // ---- atividade ----
        var rotuloLista = new Label
        {
            Text = T("Atividade recente  ·  duplo clique numa linha abre a verificação do jogo no site", "Recent activity  ·  double-click a row to open the game's verification on the site"),
            Dock = DockStyle.Top, Height = 28, Padding = new Padding(12, 8, 12, 0), ForeColor = Cinza,
        };
        _lista = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HeaderStyle = ColumnHeaderStyle.Nonclickable, ShowItemToolTips = true };
        _lista.Columns.Add(T("Quando", "When"), 120);
        _lista.Columns.Add("", 150);
        _lista.Columns.Add(T("O quê", "What"), 460);
        _lista.DoubleClick += (_, _) => AbrirVerificacao();
        _lista.SelectedIndexChanged += (_, _) => _verificar!.Enabled = Selecionado()?.Npwr != null;
        _lista.Resize += (_, _) => _lista.Columns[2].Width = Math.Max(200, _lista.ClientSize.Width - _lista.Columns[0].Width - _lista.Columns[1].Width - 4);
        var meio = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 0, 12, 0) };
        meio.Controls.Add(_lista);

        // ---- botões ----
        var botoes = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(10, 8, 10, 10), WrapContents = true };
        Button Botao(string texto, Action acao)
        {
            var b = new Button { Text = texto, AutoSize = true, Padding = new Padding(6, 2, 6, 2) };
            b.Click += (_, _) => acao();
            botoes.Controls.Add(b);
            return b;
        }
        Botao(T("Abrir o meu perfil", "Open my profile"), () => Abrir(_cfg.Utilizador != null ? $"{EnderecoSite}/u/{Uri.EscapeDataString(_cfg.Utilizador)}" : EnderecoSite));
        _verificar = Botao(T("Ver verificação do jogo", "See the game's verification"), AbrirVerificacao);
        _verificar.Enabled = false;
        Botao(T("Emuladores…", "Emulators…"), emuladores);
        Botao(T("Abrir pasta do registo", "Open the log folder"), () => Abrir(Config.Pasta));
        var fechar = Botao(T("Fechar", "Close"), Close);
        CancelButton = fechar;

        Controls.Add(meio);
        Controls.Add(rotuloLista);
        Controls.Add(atual);
        Controls.Add(estado);
        Controls.Add(botoes);

        Atividade.Mudou += AoMudar;
        Atualizador.Mudou += AoMudar;
        _relogio.Tick += (_, _) => AtualizarEstado();
        _relogio.Start();
        AtualizarEstado();
        AtualizarLista();
    }

    string EnderecoSite => _cfg.Api.TrimEnd('/');

    static Label Valor() => new() { AutoSize = true, Margin = new Padding(0, 3, 0, 3), MaximumSize = new Size(560, 0) };

    void AoMudar()
    {
        if (!IsHandleCreated || IsDisposed) return;
        try { BeginInvoke(() => { AtualizarEstado(); AtualizarLista(); }); } catch (InvalidOperationException) { }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        Atividade.Mudou -= AoMudar;
        Atualizador.Mudou -= AoMudar;
        _relogio.Dispose();
        base.OnFormClosed(e);
    }

    static string Ha(DateTime t)
    {
        var s = (DateTime.Now - t).TotalSeconds;
        return s < 60 ? T($"há {Math.Max(0, (int)s)} s", $"{Math.Max(0, (int)s)} s ago")
            : s < 3600 ? T($"há {(int)(s / 60)} min", $"{(int)(s / 60)} min ago")
            : t.ToString("g");
    }

    void AtualizarEstado()
    {
        if (Atividade.ErroSite is { } erro) { _site.Text = T($"✕ sem ligação — {erro}", $"✕ not connected — {erro}"); _site.ForeColor = Vermelho; }
        else if (Atividade.UltimaResposta is { } r) { _site.Text = T($"✓ ligado (última resposta {Ha(r)})", $"✓ connected (last answer {Ha(r)})"); _site.ForeColor = Verde; }
        else { _site.Text = T("a ligar…", "connecting…"); _site.ForeColor = Cinza; }

        _conta.Text = _cfg.Utilizador ?? T("(não ligada)", "(not connected)");

        var estados = Atividade.Emuladores;
        string Um(string nome, bool ligado)
        {
            if (!ligado) return T($"{nome}: desligado", $"{nome}: off");
            var e = estados.FirstOrDefault(x => x.Nome == nome);
            return e == null ? T($"{nome}: ✓ encontrado", $"{nome}: ✓ found") : e.Aberto ? T($"{nome}: ● aberto", $"{nome}: ● open") : T($"{nome}: ✓ encontrado, fechado", $"{nome}: ✓ found, closed");
        }
        _emuladores.Text = string.Join("    ", [
            Um("RPCS3", _cfg.Rpcs3Lig && Rpcs3.Valida(_cfg.Rpcs3)),
            Um("shadPS4", _cfg.ShadPs4Lig && ShadPs4.Valida(_cfg.ShadPs4)),
            Um("Vita3K", _cfg.Vita3kLig && Vita3k.Valida(_cfg.Vita3k)),
        ]);

        var j = Atividade.Jogo;
        _jogo.Text = j == null ? T("nenhum", "none")
            : $"{j.Titulo}  ({j.Serial}{(j.Npwr.Count > 0 ? " · " + string.Join(", ", j.Npwr) : "")})  ·  {Atividade.EmuladorDoJogo}";
        _jogo.ForeColor = j == null ? Cinza : ForeColor;

        (_verificacao.Text, _verificacao.ForeColor) = Atividade.Livre.Count > 0
            ? (T($"⚠ modo livre: {string.Join(", ", Atividade.Livre.Select(Atividade.TextoLivre))} — os troféus ganhos nesta sessão não contam. Fecha o jogo e volta a abri-lo sem ajudas.",
                 $"⚠ free mode: {string.Join(", ", Atividade.Livre.Select(Atividade.TextoLivre))} — trophies earned this session don't count. Close the game and open it again without help."), Laranja)
            : Atividade.EmuladorDoJogo switch
        {
            "RPCS3" => (T("✓ com o jogo aberto e pelo log do RPCS3 (troféus escritos fora do jogo não são aceites)",
                          "✓ with the game open and through the RPCS3 log (trophies written outside the game are not accepted)"), Verde),
            null => (T("à espera de um jogo", "waiting for a game"), Cinza),
            _ => (T("✓ com o jogo aberto", "✓ with the game open"), Verde),
        };

        _seguidos.Text = Atividade.JogosSeguidos.ToString();
        AtualizarVersao();
    }

    void AtualizarVersao()
    {
        var esta = Atualizador.Esta.ToString(3);
        var quando = Atualizador.UltimaVerificacao is { } u ? T($" (verificado {Ha(u)})", $" (checked {Ha(u)})") : "";
        var nova = Atualizador.Disponivel;
        (_versao.Text, _versao.ForeColor) = Atualizador.Estado switch
        {
            Atualizador.Fase.Desligado => (T($"Versão {esta} · sem atualizações (a app não está instalada, corre em modo portátil)",
                                             $"Version {esta} · no updates (the app isn't installed, it runs in portable mode)"), Cinza),
            Atualizador.Fase.Nunca => (T($"Versão {esta} · ainda não procurou atualizações", $"Version {esta} · hasn't checked for updates yet"), Cinza),
            Atualizador.Fase.AProcurar => (T($"Versão {esta} · a procurar atualizações…", $"Version {esta} · checking for updates…"), Cinza),
            Atualizador.Fase.Atualizado => (T($"Versão {esta} · ✓ é a mais recente{quando}", $"Version {esta} · ✓ up to date{quando}"), Verde),
            Atualizador.Fase.Disponivel => (T($"Versão {esta} · há uma versão nova: {nova}{quando}", $"Version {esta} · a new version is available: {nova}{quando}"), Laranja),
            Atualizador.Fase.AInstalar => (T($"Versão {esta} · a descarregar e instalar a {nova}… a app vai reabrir sozinha",
                                             $"Version {esta} · downloading and installing {nova}… the app will reopen by itself"), Laranja),
            _ => (T($"Versão {esta} · ✕ não consegui procurar atualizações: {Atualizador.Erro}{quando}",
                    $"Version {esta} · ✕ couldn't check for updates: {Atualizador.Erro}{quando}"), Vermelho),
        };
        var ativo = Atualizador.Estado is not (Atualizador.Fase.Desligado or Atualizador.Fase.AProcurar or Atualizador.Fase.AInstalar);
        var texto = Atualizador.Estado == Atualizador.Fase.Disponivel ? T($"Instalar a versão {nova}", $"Install version {nova}") : T("Procurar atualizações", "Check for updates");
        if (_procurar.Text != texto) _procurar.Text = texto;
        _procurar.Enabled = ativo;
        _auto.Enabled = Atualizador.Estado != Atualizador.Fase.Desligado;
    }

    void AtualizarLista()
    {
        var eventos = Atividade.Eventos();
        var primeiro = eventos.Count > 0 ? eventos[0].Quando : (DateTime?)null;
        if (eventos.Count == _total && primeiro == _primeiro) return;
        _total = eventos.Count;
        _primeiro = primeiro;
        _lista.BeginUpdate();
        _lista.Items.Clear();
        foreach (var e in eventos)
        {
            var (rotulo, cor) = e.Tipo switch
            {
                TipoEvento.Verificado => (T("🏆 Verificado", "🏆 Verified"), Verde),
                TipoEvento.Batota => (T("⚠ Não aceite", "⚠ Not accepted"), Vermelho),
                TipoEvento.Rejeitado => (T("✕ Rejeitado", "✕ Rejected"), Vermelho),
                TipoEvento.Revisao => (T("⏳ Em revisão", "⏳ Under review"), Laranja),
                TipoEvento.Livre => (T("⚠ Modo livre", "⚠ Free mode"), Laranja),
                TipoEvento.NaoConta => (T("⚠ Não conta", "⚠ Doesn't count"), Laranja),
                TipoEvento.Historico => (T("⏱ Histórico", "⏱ Historical"), Cinza),
                TipoEvento.Rede => (T("📡 Ligação", "📡 Connection"), Cinza),
                _ => (T("ℹ Info", "ℹ Info"), Cinza),
            };
            var quando = e.Quando.Date == DateTime.Today ? e.Quando.ToString("HH:mm:ss") : e.Quando.ToString("g");
            _lista.Items.Add(new ListViewItem([quando, rotulo, e.Texto]) { ForeColor = cor, Tag = e, ToolTipText = e.Texto });
        }
        if (eventos.Count == 0)
            _lista.Items.Add(new ListViewItem(["", "", T("Ainda não há atividade. Abre um jogo num emulador.", "No activity yet. Open a game in an emulator.")]) { ForeColor = Cinza });
        _lista.EndUpdate();
        _verificar.Enabled = Selecionado()?.Npwr != null;
    }

    Evento? Selecionado() => _lista.SelectedItems.Count > 0 ? _lista.SelectedItems[0].Tag as Evento : null;

    void AbrirVerificacao()
    {
        if (Selecionado() is not { Npwr: { } npwr } || _cfg.Utilizador == null) return;
        Abrir($"{EnderecoSite}/verify/{Uri.EscapeDataString(_cfg.Utilizador)}/{npwr}");
    }

    static void Abrir(string alvo)
    {
        try { Process.Start(new ProcessStartInfo(alvo) { UseShellExecute = true }); } catch { }
    }
}

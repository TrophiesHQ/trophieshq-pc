using static ConquistasPC.L;

namespace ConquistasPC;

/// <summary>
/// Uma janela só para ligar/desligar e apontar a pasta de cada emulador (RPCS3, shadPS4, Vita3K).
/// O vigia depois deteta sozinho o jogo e os troféus de cada um que esteja ligado.
/// </summary>
sealed class JanelaEmuladores : Form
{
    readonly Config _cfg;
    readonly List<Func<bool>> _aplicar = [];

    public JanelaEmuladores(Config cfg)
    {
        _cfg = cfg;
        Text = T("Emuladores — TrophiesHQ PC", "Emulators — TrophiesHQ PC");
        Icon = Marca.Janela();
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = MinimizeBox = false;
        ClientSize = new Size(540, 420);
        Font = new Font("Segoe UI", 9f);

        var topo = new Label
        {
            Text = T("Liga os emuladores que usas. O vigia deteta o jogo e os troféus automaticamente.",
                     "Turn on the emulators you use. The watcher detects the game and trophies automatically."),
            Location = new Point(16, 12), Size = new Size(508, 34),
        };
        Controls.Add(topo);

        var y = 54;
        Linha("RPCS3 (PS3)", () => _cfg.Rpcs3, v => _cfg.Rpcs3 = v, () => _cfg.Rpcs3Lig, v => _cfg.Rpcs3Lig = v,
            Rpcs3.Valida, Rpcs3.Detetar,
            T("Escolhe a pasta do RPCS3 (com rpcs3.exe e dev_hdd0)", "Choose the RPCS3 folder (with rpcs3.exe and dev_hdd0)"),
            T("Essa pasta não tem o rpcs3.exe e a dev_hdd0.", "That folder has no rpcs3.exe and dev_hdd0."), ref y);
        Linha("shadPS4 (PS4)", () => _cfg.ShadPs4, v => _cfg.ShadPs4 = v, () => _cfg.ShadPs4Lig, v => _cfg.ShadPs4Lig = v,
            ShadPs4.Valida, ShadPs4.Detetar,
            T("Escolhe a pasta de dados do shadPS4 (com as pastas home e trophy)", "Choose the shadPS4 data folder (with the home and trophy folders)"),
            T("Essa pasta não tem as pastas home e trophy do shadPS4.", "That folder has no shadPS4 home and trophy folders."), ref y);
        Linha("Vita3K (PS Vita)", () => _cfg.Vita3k, v => _cfg.Vita3k = v, () => _cfg.Vita3kLig, v => _cfg.Vita3kLig = v,
            Vita3k.Valida, Vita3k.Detetar,
            T("Escolhe a pasta de dados do Vita3K (a pref-path, com ux0\\user)", "Choose the Vita3K data folder (pref-path, with ux0\\user)"),
            T("Essa pasta não tem ux0\\user do Vita3K.", "That folder has no Vita3K ux0\\user."), ref y);

        // trophy key do shadPS4 (para mostrar a lista de troféus a partir do trophy00.trp, sem o shadPS4 registar)
        var lblKey = new Label
        {
            Text = T("Trophy key do shadPS4 (para a lista de troféus de PS4):", "shadPS4 trophy key (for the PS4 trophy list):"),
            Location = new Point(16, y + 4), Size = new Size(508, 20),
        };
        var temKey = !string.IsNullOrWhiteSpace(_cfg.ShadPs4Key);
        var estadoKey = new Label { Location = new Point(360, y + 30), Size = new Size(164, 20), ForeColor = Color.Gray, Text = "" };
        var key = new TextBox { Location = new Point(34, y + 28), Size = new Size(316, 23), UseSystemPasswordChar = true, PlaceholderText = temKey ? "••••••••••••••••" : T("cola a chave (32 hex)", "paste the key (32 hex)") };
        Controls.Add(lblKey);
        Controls.Add(key);
        Controls.Add(estadoKey);

        // testa a chave a sério (tenta decifrar o trophy00.trp de um jogo instalado) e diz válida/inválida
        var pastaShad = _cfg.ShadPs4 ?? ShadPs4.Detetar();
        void TestarChave()
        {
            var escrita = key.Text.Trim();
            var hex = escrita.Length == 32 ? escrita : (temKey ? _cfg.ShadPs4Key : null);
            if (string.IsNullOrEmpty(hex))
            {
                estadoKey.ForeColor = Color.Gray;
                estadoKey.Text = escrita.Length > 0 ? T("faltam dígitos", "needs 32 hex") : T("sem chave", "no key");
                return;
            }
            Cursor = Cursors.WaitCursor;
            try
            {
                estadoKey.Text = ShadPs4.TestarChave(pastaShad, hex) switch
                {
                    ShadPs4.ResultadoChave.Valida => T("válida ✓", "valid ✓"),
                    ShadPs4.ResultadoChave.Invalida => T("inválida ✗", "invalid ✗"),
                    _ => T("sem jogo p/ testar", "no game to test"),
                };
                estadoKey.ForeColor = estadoKey.Text.Contains('✓') ? Color.Green : estadoKey.Text.Contains('✗') ? Color.Firebrick : Color.Gray;
            }
            finally { Cursor = Cursors.Default; }
        }
        key.Leave += (_, _) => TestarChave();
        TestarChave(); // estado inicial (testa a chave já guardada, se houver)

        _aplicar.Add(() =>
        {
            var v = key.Text.Trim();
            if (v.Length == 32 && System.Text.RegularExpressions.Regex.IsMatch(v, "^[0-9A-Fa-f]{32}$")) _cfg.ShadPs4Key = v;
            return true;
        });

        var ok = new Button { Text = T("Guardar", "Save"), DialogResult = DialogResult.OK, Location = new Point(348, 380), Size = new Size(88, 28) };
        var cancelar = new Button { Text = T("Cancelar", "Cancel"), DialogResult = DialogResult.Cancel, Location = new Point(444, 380), Size = new Size(88, 28) };
        ok.Click += (_, _) => { foreach (var a in _aplicar) a(); _cfg.Guardar(); };
        Controls.Add(ok);
        Controls.Add(cancelar);
        AcceptButton = ok;
        CancelButton = cancelar;
    }

    void Linha(string nome, Func<string?> obterPasta, Action<string?> definirPasta, Func<bool> obterLig, Action<bool> definirLig,
        Func<string?, bool> valida, Func<string?> detetar, string descricao, string erro, ref int y)
    {
        var caminho = obterPasta();
        if (string.IsNullOrEmpty(caminho) && detetar() is { } d) caminho = d; // deteção automática para preencher

        var lig = new CheckBox { Text = T($"Ligar {nome}", $"Enable {nome}"), Location = new Point(16, y), Size = new Size(260, 22), Checked = obterLig() && valida(caminho) };
        var pasta = new TextBox { Location = new Point(34, y + 24), Size = new Size(392, 23), ReadOnly = true, Text = caminho ?? T("(não encontrado)", "(not found)") };
        var procurar = new Button { Text = T("Procurar…", "Browse…"), Location = new Point(434, y + 23), Size = new Size(90, 25) };
        procurar.Click += (_, _) =>
        {
            using var f = new FolderBrowserDialog { Description = descricao, UseDescriptionForTitle = true, InitialDirectory = valida(caminho) ? caminho! : "" };
            if (f.ShowDialog(this) != DialogResult.OK) return;
            if (valida(f.SelectedPath)) { caminho = f.SelectedPath; pasta.Text = caminho; lig.Checked = true; }
            else MessageBox.Show(this, erro, "TrophiesHQ PC", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        };
        Controls.Add(lig);
        Controls.Add(pasta);
        Controls.Add(procurar);

        _aplicar.Add(() =>
        {
            definirPasta(valida(caminho) ? caminho : null);
            definirLig(lig.Checked && valida(caminho));
            return true;
        });
        y += 76;
    }
}

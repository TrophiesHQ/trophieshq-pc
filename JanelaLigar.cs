using static ConquistasPC.L;

namespace ConquistasPC;

/// <summary>
/// Liga este PC a uma conta do site sem escrever chaves: o PC pede um codigo de 6 letras,
/// a pessoa escreve-o no site (Conta -> Ligar consola) e o PC recebe a chave sozinho.
/// </summary>
sealed class JanelaLigar : Form
{
    readonly Config _cfg;
    readonly Label _codigo = new() { AutoSize = true, Font = new Font("Consolas", 28, FontStyle.Bold), ForeColor = Color.FromArgb(0, 120, 170), Text = "" };
    readonly Label _info = new() { AutoSize = true, MaximumSize = new Size(380, 0) };
    readonly Button _obter = new() { Text = T("Obter código", "Get code"), AutoSize = true };
    readonly System.Windows.Forms.Timer _relogio = new() { Interval = 2000 };
    string? _segredo;
    bool _aPedir;

    public JanelaLigar(Config cfg)
    {
        _cfg = cfg;
        Text = T("TrophiesHQ PC · ligar à tua conta", "TrophiesHQ PC · connect to your account");
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(16);
        Font = new Font("Segoe UI", 10);
        Icon = Marca.Janela();

        var lay = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        lay.Controls.Add(new Label
        {
            AutoSize = true, MaximumSize = new Size(380, 0),
            Text = T("O TrophiesHQ PC envia os troféus dos teus emuladores (RPCS3, shadPS4, Vita3K) para a tua conta. Para o ligar, carrega em \"Obter código\" e escreve o código no site, na página Conta, em \"Ligar consola\".",
                     "TrophiesHQ PC sends your emulator trophies (RPCS3, shadPS4, Vita3K) to your account. To connect it, press \"Get code\" and type the code on the site, on the Account page, under \"Connect a console\"."),
        });
        _obter.Margin = new Padding(3, 14, 3, 3);
        lay.Controls.Add(_obter);
        lay.Controls.Add(_codigo);
        lay.Controls.Add(_info);
        Controls.Add(lay);

        _obter.Click += async (_, _) => await NovoCodigo();
        _relogio.Tick += async (_, _) => await Verificar();
    }

    async Task NovoCodigo()
    {
        _obter.Enabled = false;
        _info.Text = T("A pedir um código…", "Getting a code…");
        try
        {
            using var api = new Api(_cfg.Api, null);
            var (codigo, segredo, minutos) = await api.NovoCodigo($"PC · {Environment.MachineName}");
            _segredo = segredo;
            _codigo.Text = codigo;
            _info.Text = T($"No site, vai a Conta → Ligar consola e escreve este código. Vale {minutos} minutos. Esta janela fecha sozinha quando estiver ligado.",
                           $"On the site, go to Account → Connect a console and type this code. It lasts {minutos} minutes. This window closes by itself once connected.");
            _relogio.Start();
        }
        catch (Exception e)
        {
            _info.Text = T($"Não consegui falar com o site: {e.Message}", $"Couldn't reach the site: {e.Message}");
        }
        finally { _obter.Enabled = true; }
    }

    async Task Verificar()
    {
        if (_segredo == null || _aPedir) return;
        _aPedir = true;
        try
        {
            using var api = new Api(_cfg.Api, null);
            var r = await api.EstadoCodigo(_segredo);
            if (r == null) return;
            _relogio.Stop();
            if (r.Value.Chave == "") { _codigo.Text = ""; _info.Text = T("O código expirou. Carrega outra vez em \"Obter código\".", "The code expired. Press \"Get code\" again."); _segredo = null; return; }
            _cfg.Chave = r.Value.Chave;
            _cfg.Utilizador = r.Value.Utilizador;
            _cfg.Guardar();
            MessageBox.Show(T($"Este PC está ligado à conta {r.Value.Utilizador}.", $"This PC is connected to the account {r.Value.Utilizador}."), "TrophiesHQ PC");
            DialogResult = DialogResult.OK;
            Close();
        }
        catch { /* rede: tenta outra vez daqui a 2 s */ }
        finally { _aPedir = false; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _relogio.Dispose();
        base.Dispose(disposing);
    }
}

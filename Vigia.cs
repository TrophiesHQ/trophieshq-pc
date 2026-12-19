namespace ConquistasPC;

/// <summary>
/// De 2 em 2 segundos: ve que emuladores estao abertos e com que jogo (log), e se algum ficheiro de
/// progresso mudou. Quem decide o que conta e o servidor (tal como na PS5):
///  - 1.a vez que ve um jogo: tira a "fotografia" e o que ja estava ganho fica historico;
///  - troféu novo com o jogo desse NPWR aberto no emulador: verificado; senao: rejeitado.
/// </summary>
public sealed class Vigia(IReadOnlyList<IEmulador> emuladores, Api api, Action<string> estado, Action<Verificado, string> trofeu, Action<Verificado, string>? batota = null)
{
    readonly Dictionary<string, (long Tam, DateTime Mudou)> _vistos = [];
    readonly HashSet<string> _catalogos = [];
    readonly Dictionary<string, string> _titulos = [];
    DateTime _ultimoEstado = DateTime.MinValue;
    string _chaveEstado = "";
    JogoAberto? _ultimoJogo;
    DateTime _jogoAte;

    /// <summary>depois de o jogo fechar, um troféu gravado mesmo no fim ainda conta durante este tempo</summary>
    static readonly TimeSpan Folga = TimeSpan.FromSeconds(15);

    public async Task Correr(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Volta();
            }
            catch (Recusado) { throw; }
            catch (HttpRequestException e) { estado(L.T("Sem ligação ao site", "Can't reach the site")); Registo.Escrever($"rede: {e.Message}"); await Task.Delay(8000, ct); }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested) { estado(L.T("Sem ligação ao site (tempo esgotado)", "Can't reach the site (timed out)")); }
            catch (Exception e) { Registo.Escrever($"erro: {e}"); }
            await Task.Delay(2000, ct);
        }
    }

    async Task Volta()
    {
        var agora = DateTime.UtcNow;

        // que emuladores estao abertos e qual tem jogo
        var correAlgum = false;
        JogoAberto? jogo = null;
        string? nomeAtivo = null;
        foreach (var e in emuladores)
        {
            if (!e.AAcorrer()) continue;
            correAlgum = true;
            nomeAtivo ??= e.Nome;
            var lido = e.Atualizar();
            if (lido != null && jogo == null) { jogo = lido; nomeAtivo = e.Nome; }
        }
        if (jogo != null) { _ultimoJogo = jogo; _jogoAte = agora + Folga; }
        var jogoProgresso = jogo ?? (agora < _jogoAte ? _ultimoJogo : null);

        // sinal de vida: de 5 em 5 s, ou logo que alguma coisa mude
        var chave = $"{correAlgum}|{nomeAtivo}|{jogo?.Serial}|{string.Join(',', jogo?.Npwr ?? [])}";
        if (chave != _chaveEstado || agora - _ultimoEstado > TimeSpan.FromSeconds(5))
        {
            await api.Estado(correAlgum, jogo, nomeAtivo);
            _ultimoEstado = agora;
            _chaveEstado = chave;
            estado(
                !correAlgum ? L.T("À espera de um emulador", "Waiting for an emulator")
                : jogo == null ? L.T($"{nomeAtivo} aberto, sem jogo", $"{nomeAtivo} open, no game")
                : L.T($"A jogar {jogo.Titulo}", $"Playing {jogo.Titulo}"));
        }

        foreach (var e in emuladores)
            foreach (var fonte in e.Fontes())
                await Processar(fonte, jogoProgresso, agora);
    }

    async Task Processar(FonteTrofeus fonte, JogoAberto? jogoProgresso, DateTime agora)
    {
        // catálogo: uma vez por NPWR, mesmo sem progresso (a lista aparece só por ter o jogo instalado)
        if (!_catalogos.Contains(fonte.Npwr) && !await EnviarCatalogo(fonte)) return;

        // progresso: só se houver ficheiro (jogos vindos do .trp ainda não têm progresso)
        if (string.IsNullOrEmpty(fonte.Progresso)) return;
        var f = new FileInfo(fonte.Progresso);
        if (!f.Exists) return;
        if (_vistos.TryGetValue(fonte.Npwr, out var v) && v.Tam == f.Length && v.Mudou == f.LastWriteTimeUtc) return;
        // o emulador pode estar a meio de escrever: espera que fique quieto
        // (com log: mais tempo, para o RPCS3 ter despejado a linha do desbloqueio no ficheiro de log)
        if (agora - f.LastWriteTimeUtc < TimeSpan.FromMilliseconds(fonte.Log != null ? 3000 : 700)) return;

        var dados = Fich.Ler(f.FullName);
        if (dados == null) return;
        var r = await api.Progresso(fonte.Npwr, dados, jogoProgresso, fonte.Log);
        _vistos[fonte.Npwr] = (f.Length, f.LastWriteTimeUtc);
        if (r.Fotografia) Registo.Escrever($"{fonte.Npwr}: primeira vez ({r.Ganhos} já ganhos ficam como histórico)");
        foreach (var d in r.Detetados ?? [])
            if (d.Suspeito != null) Registo.Escrever($"{fonte.Npwr}: troféu {d.Trofeu} em revisão ({d.Suspeito})");
        foreach (var t in r.Batota ?? [])
        {
            Registo.Escrever($"{fonte.Npwr}: troféu {t.Trofeu} NÃO aceite: desbloqueado fora do jogo ({t.Nome})");
            batota?.Invoke(t, _titulos.GetValueOrDefault(fonte.Npwr, fonte.Npwr));
        }
        foreach (var t in r.Verificados ?? [])
        {
            Registo.Escrever($"{fonte.Npwr}: troféu {t.Trofeu} verificado ({t.Nome}, +{t.Pontos})");
            trofeu(t, _titulos.GetValueOrDefault(fonte.Npwr, fonte.Npwr));
        }
    }

    async Task<bool> EnviarCatalogo(FonteTrofeus fonte)
    {
        var conf = Fich.Ler(fonte.Catalogo);
        if (conf == null) return false;
        var r = await api.Catalogo(fonte.Npwr, fonte.Plataforma, fonte.NomeCatalogo, conf, fonte.Imagens.Keys);
        if (r.Titulo != null) _titulos[fonte.Npwr] = r.Titulo;
        foreach (var nome in r.Faltam ?? [])
        {
            if (!fonte.Imagens.TryGetValue(nome, out var cam)) continue;
            var png = Fich.Ler(cam);
            if (png == null) continue;
            try { await api.Imagem(fonte.Npwr, nome, png); }
            catch (HttpRequestException e) { Registo.Escrever($"{fonte.Npwr}: imagem {nome} recusada: {e.Message}"); }
        }
        _catalogos.Add(fonte.Npwr);
        Registo.Escrever($"{fonte.Npwr}: catálogo enviado ({r.Titulo}, {r.Conquistas} troféus, {r.Faltam?.Count ?? 0} imagens)");
        return true;
    }
}

/// <summary>registo simples em vigia.log (para perceber problemas sem abrir nada)</summary>
public static class Registo
{
    static readonly Lock Trinco = new();
    public static void Escrever(string s)
    {
        try
        {
            lock (Trinco)
            {
                var f = Path.Combine(Config.Pasta, "vigia.log");
                if (File.Exists(f) && new FileInfo(f).Length > 1_000_000) File.Move(f, f + ".antigo", true);
                File.AppendAllText(f, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {s}{Environment.NewLine}");
            }
        }
        catch { }
    }
}

namespace ConquistasPC;

/// <summary>
/// De 2 em 2 segundos: ve que emuladores estao abertos e com que jogo (log), e se algum ficheiro de
/// progresso mudou. Quem decide o que conta e o servidor (tal como na PS5):
///  - 1.a vez que ve um jogo: tira a "fotografia" e o que ja estava ganho fica historico;
///  - troféu novo com o jogo desse NPWR aberto no emulador: verificado; senao: rejeitado.
/// </summary>
public sealed class Vigia(IReadOnlyList<IEmulador> emuladores, Api api, Action<string> estado, Action<Verificado, string> trofeu, Action<Verificado, string>? batota = null, Action<Verificado, string>? livre = null, Action<NaoConta, string>? naoConta = null)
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
            catch (HttpRequestException e) { estado(L.T("Sem ligação ao site", "Can't reach the site")); Registo.Escrever($"rede: {e.Message}"); Atividade.SemSite(e.Message); await Task.Delay(8000, ct); }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested) { estado(L.T("Sem ligação ao site (tempo esgotado)", "Can't reach the site (timed out)")); Atividade.SemSite(L.T("tempo esgotado", "timed out")); }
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
        IReadOnlyCollection<string> livreAtivo = [];
        var estados = new List<EstadoEmulador>();
        foreach (var e in emuladores)
        {
            var aberto = e.AAcorrer();
            estados.Add(new EstadoEmulador(e.Nome, aberto));
            if (!aberto) continue;
            correAlgum = true;
            nomeAtivo ??= e.Nome;
            var lido = e.Atualizar();
            if (lido != null && jogo == null) { jogo = lido; nomeAtivo = e.Nome; livreAtivo = e.Livre; }
        }
        // ferramentas que mexem na memoria do jogo (Cheat Engine…): com uma aberta e um jogo a correr, a sessao e modo livre
        if (jogo != null && Memoria.Abertas() is { Count: > 0 } ferramentas)
        {
            foreach (var f in ferramentas) _memoria.Add("memoria:" + f);
            livreAtivo = [.. livreAtivo, .. _memoria];
        }
        else if (jogo == null && agora >= _jogoAte) _memoria.Clear();
        if (jogo != null) { _ultimoJogo = jogo; _jogoAte = agora + Folga; }
        var jogoProgresso = jogo ?? (agora < _jogoAte ? _ultimoJogo : null);

        // sinal de vida: de 5 em 5 s, ou logo que alguma coisa mude
        var chave = $"{correAlgum}|{nomeAtivo}|{jogo?.Serial}|{string.Join(',', jogo?.Npwr ?? [])}";
        if (chave != _chaveEstado || agora - _ultimoEstado > TimeSpan.FromSeconds(5))
        {
            await api.Estado(correAlgum, jogo, nomeAtivo);
            Atividade.SiteRespondeu();
            _ultimoEstado = agora;
            _chaveEstado = chave;
            estado(
                !correAlgum ? L.T("À espera de um emulador", "Waiting for an emulator")
                : jogo == null ? L.T($"{nomeAtivo} aberto, sem jogo", $"{nomeAtivo} open, no game")
                : L.T($"A jogar {jogo.Titulo}", $"Playing {jogo.Titulo}"));
        }

        Atividade.Agora(estados, jogo, nomeAtivo, livreAtivo);

        foreach (var e in emuladores)
            foreach (var fonte in e.Fontes())
                await Processar(_memoria.Count == 0 ? fonte : fonte with { Livre = [.. (fonte.Livre ?? []).Union(_memoria)] }, jogoProgresso, agora);
    }

    /// <summary>ferramentas de memoria vistas durante este jogo (ficam ate o jogo fechar: fechar o Cheat Engine nao limpa)</summary>
    readonly SortedSet<string> _memoria = new(StringComparer.Ordinal);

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
        var r = await api.Progresso(fonte.Npwr, dados, jogoProgresso, fonte.Log, fonte.Livre, fonte.SemLog);
        _vistos[fonte.Npwr] = (f.Length, f.LastWriteTimeUtc);
        var titulo = _titulos.GetValueOrDefault(fonte.Npwr, fonte.Npwr);
        if (r.Fotografia)
        {
            Registo.Escrever($"{fonte.Npwr}: primeira vez ({r.Ganhos} já ganhos ficam como histórico)");
            Atividade.Registar(TipoEvento.Historico, L.T($"{titulo}: primeira vez — {r.Ganhos} troféus já ganhos ficam como histórico",
                $"{titulo}: first time — {r.Ganhos} trophies already earned are kept as historical"), fonte.Npwr);
        }
        var batotas = (r.Batota ?? []).Select(b => b.Trofeu).ToHashSet();
        var verificados = (r.Verificados ?? []).Select(v => v.Trofeu).ToHashSet();
        batotas.UnionWith((r.Livre ?? []).Select(b => b.Trofeu));
        batotas.UnionWith((r.NaoConta ?? []).Select(b => b.Trofeu));
        foreach (var d in r.Detetados ?? [])
        {
            if (d.Suspeito != null && d.Estado == "verificado") Registo.Escrever($"{fonte.Npwr}: troféu {d.Trofeu} conta, marcado para o administrador ({d.Suspeito})");
            if (d.Estado != "rejeitado" || batotas.Contains(d.Trofeu) || verificados.Contains(d.Trofeu)) continue;
            Atividade.Registar(d.Suspeito != null ? TipoEvento.Revisao : TipoEvento.Rejeitado, d.Suspeito != null
                ? L.T($"{titulo}: troféu #{d.Trofeu} à espera do administrador ({d.Suspeito})", $"{titulo}: trophy #{d.Trofeu} waiting for the administrator ({d.Suspeito})")
                : L.T($"{titulo}: troféu #{d.Trofeu} rejeitado — apareceu com outro jogo aberto", $"{titulo}: trophy #{d.Trofeu} rejected — it appeared while another game was open"), fonte.Npwr);
        }
        foreach (var t in r.Batota ?? [])
        {
            Registo.Escrever($"{fonte.Npwr}: troféu {t.Trofeu} NÃO aceite: desbloqueado fora do jogo ({t.Nome})");
            Atividade.Registar(TipoEvento.Batota, L.T($"{t.Nome} ({titulo}) não aceite — desbloqueado fora do jogo", $"{t.Nome} ({titulo}) not accepted — unlocked outside the game"), fonte.Npwr);
            batota?.Invoke(t, titulo);
        }
        foreach (var t in r.NaoConta ?? [])
        {
            var motivo = L.T(t.Motivo, t.MotivoEn ?? t.Motivo);
            Registo.Escrever($"{fonte.Npwr}: troféu {t.Trofeu} não conta: {t.Motivo} ({t.Nome})");
            Atividade.Registar(TipoEvento.NaoConta, L.T($"{t.Nome} ({titulo}) não conta — {motivo}", $"{t.Nome} ({titulo}) doesn't count — {motivo}"), fonte.Npwr);
            naoConta?.Invoke(t, titulo);
        }
        foreach (var t in r.Livre ?? [])
        {
            Registo.Escrever($"{fonte.Npwr}: troféu {t.Trofeu} não conta: ganho em modo livre ({t.Nome})");
            Atividade.Registar(TipoEvento.Livre, L.T($"{t.Nome} ({titulo}) não conta — ganho em modo livre (savestate, cheats ou patches)",
                $"{t.Nome} ({titulo}) doesn't count — earned in free mode (savestate, cheats or patches)"), fonte.Npwr);
            livre?.Invoke(t, titulo);
        }
        foreach (var t in r.Verificados ?? [])
        {
            Registo.Escrever($"{fonte.Npwr}: troféu {t.Trofeu} verificado ({t.Nome}, +{t.Pontos})");
            Atividade.Registar(TipoEvento.Verificado, L.T($"{t.Nome} ({titulo}) verificado, +{t.Pontos} pts", $"{t.Nome} ({titulo}) verified, +{t.Pontos} pts"), fonte.Npwr);
            trofeu(t, titulo);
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
        Atividade.JogosSeguidos = _catalogos.Count;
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

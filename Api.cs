using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ConquistasPC;

/// <summary>O site recusou a consola (chave errada, consola bloqueada ou conta banida).</summary>
public sealed class Recusado(HttpStatusCode estado, string mensagem) : Exception(mensagem)
{
    public HttpStatusCode Estado { get; } = estado;
}

public sealed record Verificado(string Npwr, int Trofeu, string Nome, int Pontos);
public sealed record Detetado(int Trofeu, string Estado, string? Suspeito);
/// <summary>troféu rejeitado por uma verificação automática do servidor (sem sinal de vida, app antiga, datas…): não conta</summary>
public sealed record NaoConta(string Npwr, int Trofeu, string Nome, int Pontos, string Motivo, string? MotivoEn = null);
public sealed record RespostaProgresso(bool Fotografia, int Ganhos, List<Verificado>? Verificados, List<Detetado>? Detetados = null, List<Verificado>? Batota = null, List<Verificado>? Livre = null, List<NaoConta>? NaoConta = null);
public sealed record RespostaCatalogo(string? Titulo, int Conquistas, List<string>? Faltam);

/// <summary>Fala com o site: as mesmas rotas que o vigia da PS5 usa (/api/vigia/...).</summary>
public sealed class Api : IDisposable
{
    readonly HttpClient _http;
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public Api(string baseUrl, string? chave)
    {
        _http = new HttpClient { BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/"), Timeout = TimeSpan.FromSeconds(30) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"TrophiesHQ-PC/{typeof(Api).Assembly.GetName().Version?.ToString(3)}");
        if (chave != null) _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", chave);
    }

    public void Dispose() => _http.Dispose();

    static async Task<T> Ler<T>(HttpResponseMessage r)
    {
        if (r.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            string msg;
            try { msg = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("erro").GetString() ?? ""; } catch { msg = ""; }
            throw new Recusado(r.StatusCode, msg);
        }
        if (!r.IsSuccessStatusCode) throw new HttpRequestException($"o site respondeu {(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        return (await r.Content.ReadFromJsonAsync<T>(Json))!;
    }

    public async Task Estado(bool emulador, JogoAberto? jogo, string? emuladorNome)
    {
        var corpo = new
        {
            pc = true, emulador, emuladorNome,
            jogo = jogo == null ? null : new { titleid = jogo.Serial, nome = jogo.Titulo, npwr = jogo.Npwr },
        };
        using var r = await _http.PostAsJsonAsync("api/vigia/estado", corpo, Json);
        await Ler<JsonElement>(r);
    }

    /// <summary>pacote: nome\0 | u32 BE tamanho | bytes (o mesmo formato do vigia da PS5)</summary>
    static byte[] Pacote(IEnumerable<(string Nome, byte[] Dados)> ficheiros)
    {
        using var ms = new MemoryStream();
        var n = new byte[4];
        foreach (var (nome, dados) in ficheiros)
        {
            ms.Write(Encoding.ASCII.GetBytes(nome));
            ms.WriteByte(0);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(n, (uint)dados.Length);
            ms.Write(n);
            ms.Write(dados);
        }
        return ms.ToArray();
    }

    public async Task<RespostaCatalogo> Catalogo(string npwr, string plataforma, string nomeConf, byte[] tropconf, IEnumerable<string> imagens)
    {
        var indice = Encoding.ASCII.GetBytes(string.Join('\n', imagens) + "\n");
        using var c = new ByteArrayContent(Pacote([(nomeConf, tropconf), ("indice.txt", indice)]));
        using var r = await _http.PostAsync($"api/vigia/catalogo?npwr={npwr}&plataforma={Uri.EscapeDataString(plataforma)}", c);
        return await Ler<RespostaCatalogo>(r);
    }

    public async Task Imagem(string npwr, string nome, byte[] png)
    {
        using var c = new ByteArrayContent(png);
        using var r = await _http.PostAsync($"api/vigia/imagem?npwr={npwr}&nome={Uri.EscapeDataString(nome)}", c);
        await Ler<JsonElement>(r);
    }

    public async Task<RespostaProgresso> Progresso(string npwr, byte[] tropusr, JogoAberto? jogo, IReadOnlyCollection<int>? log = null, IReadOnlyCollection<string>? livre = null, bool semLog = false)
    {
        var q = $"api/vigia/progresso?npwr={npwr}";
        if (jogo != null) q += $"&jogo={Uri.EscapeDataString(jogo.Serial)}&npwr_jogo={string.Join(',', jogo.Npwr)}";
        if (log != null) q += $"&log={string.Join(',', log.Order())}";
        else if (semLog) q += "&semlog=1";
        if (livre is { Count: > 0 }) q += $"&livre={Uri.EscapeDataString(string.Join('|', livre.Select(x => x.Replace('|', '/'))))}";
        using var c = new ByteArrayContent(tropusr);
        using var r = await _http.PostAsync(q, c);
        return await Ler<RespostaProgresso>(r);
    }

    /* ---- ligar o PC a uma conta (o mesmo codigo de 6 letras que a app da PS5 mostra) ---- */
    public async Task<(string Codigo, string Segredo, int Minutos)> NovoCodigo(string nome)
    {
        var l = (await _http.GetStringAsync($"api/app/emparelhar?novo=1&nome={Uri.EscapeDataString(nome)}")).Trim().Split('\t');
        if (l.Length < 4 || l[0] != "C") throw new HttpRequestException("resposta inesperada do site");
        return (l[1], l[2], int.TryParse(l[3], out var m) ? m : 10);
    }

    /// <summary>null = ainda a espera; ("", "") = expirou; senao (chave, utilizador)</summary>
    public async Task<(string Chave, string Utilizador)?> EstadoCodigo(string segredo)
    {
        var l = (await _http.GetStringAsync($"api/app/emparelhar?segredo={Uri.EscapeDataString(segredo)}")).Trim().Split('\t');
        return l[0] switch
        {
            "K" when l.Length >= 3 => (l[1], l[2]),
            "X" => ("", ""),
            _ => null,
        };
    }
}

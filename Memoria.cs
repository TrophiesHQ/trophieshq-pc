using System.Diagnostics;

namespace ConquistasPC;

/// <summary>
/// Programas que leem e escrevem a memoria de outros processos (Cheat Engine, ArtMoney, Squalr…). Com um deles aberto
/// enquanto um jogo corre, o emulador nao sabe o que mudou: os troféus dessa sessao passam a modo livre.
/// Mudar o nome ao programa contorna isto; apanha os casos comuns.
/// </summary>
public static class Memoria
{
    static readonly (string Parte, string Nome)[] Conhecidas =
    [
        ("cheatengine", "Cheat Engine"), ("cheat engine", "Cheat Engine"), ("artmoney", "ArtMoney"),
        ("squalr", "Squalr"), ("tsearch", "TSearch"), ("gamehacker", "Game Hacker"), ("pince", "PINCE"),
    ];

    public static IReadOnlyCollection<string> Abertas()
    {
        var r = new SortedSet<string>(StringComparer.Ordinal);
        Process[] ps;
        try { ps = Process.GetProcesses(); } catch { return r; }
        foreach (var p in ps)
        {
            try
            {
                var n = p.ProcessName.ToLowerInvariant();
                foreach (var (parte, nome) in Conhecidas)
                    if (n.Contains(parte)) { r.Add(nome); break; }
            }
            catch { }
            finally { p.Dispose(); }
        }
        return r;
    }
}

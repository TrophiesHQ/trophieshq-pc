namespace ConquistasPC;

/// <summary>Ícone da marca TrophiesHQ (TrophiesHQ.ico, embutido no .exe e usado como ícone da aplicação).</summary>
static class Marca
{
    static Stream Ficheiro() =>
        typeof(Marca).Assembly.GetManifestResourceStream("TrophiesHQ.ico")
        ?? throw new InvalidOperationException("TrophiesHQ.ico em falta no .exe");

    /// <summary>ícone completo (todas as resoluções): para as janelas</summary>
    public static Icon Janela()
    {
        using var s = Ficheiro();
        return new Icon(s);
    }

    /// <summary>ícone num tamanho certo: para o ícone ao lado do relógio</summary>
    public static Icon Icone(Size tamanho)
    {
        using var s = Ficheiro();
        return new Icon(s, tamanho);
    }
}

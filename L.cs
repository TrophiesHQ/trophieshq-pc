using System.Runtime.InteropServices;

namespace ConquistasPC;

/// <summary>
/// Lingua da app: portugues se o Windows estiver em portugues, senao ingles (a lingua principal do site).
/// Le a lingua do Windows diretamente porque a app corre com InvariantGlobalization.
/// </summary>
static class L
{
    [DllImport("kernel32.dll")] static extern ushort GetUserDefaultUILanguage();

    /// <summary>true = portugues (LANGID principal 0x16)</summary>
    public static readonly bool Pt = (GetUserDefaultUILanguage() & 0x3FF) == 0x16;

    public static string T(string pt, string en) => Pt ? pt : en;
}

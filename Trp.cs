using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ConquistasPC;

/// <summary>
/// Decifra o trophy00.trp de um jogo PS4 (o arquivo de troféus) usando a trophy key, para obter a
/// lista de troféus sem depender de o shadPS4 a extrair ao correr o jogo. Formato do próprio shadPS4
/// (src/core/file_format/trp.cpp): cabeçalho big-endian com magic 0xDCA24D00, entradas de 64 bytes;
/// flag 0 = PNG (ícone, em claro), flag 3 = XML cifrado (catálogo). A chave fica sempre no PC.
///   trpKey = AES-128-ECB(trophyKey, NPCommID[16])  e  xml = AES-128-CBC-dec(trpKey, IV, cifra),
///   onde o NPCommID (ex. "NPWR06085_00") vem do sce_sys\npbind.dat e o IV são os 1.os 16 bytes da entrada.
/// </summary>
public static partial class Trp
{
    const uint Magic = 0xDCA24D00;

    [GeneratedRegex(@"NPWR\d{5}_\d{2}")] private static partial Regex ReNpwr();

    /// <summary>NPCommID (ex. "NPWR06085_00") lido do sce_sys\npbind.dat do jogo</summary>
    public static string? NpCommId(string pastaJogo)
    {
        var npbind = Path.Combine(pastaJogo, "sce_sys", "npbind.dat");
        try
        {
            if (!File.Exists(npbind)) return null;
            var txt = Encoding.ASCII.GetString(File.ReadAllBytes(npbind));
            var m = ReNpwr().Match(txt);
            return m.Success ? m.Value : null;
        }
        catch { return null; }
    }

    /// <summary>
    /// Extrai o catálogo (Xml\TROP*.XML) e os ícones (Icons\*.PNG) do trophy00.trp para 'destino'.
    /// Devolve true se escreveu pelo menos um TROP*.XML. Não lança: em erro devolve false.
    /// </summary>
    public static bool Extrair(string trpPath, string npCommId, byte[] trophyKey, string destino)
    {
        try
        {
            if (trophyKey.Length != 16 || npCommId.Length < 12 || !npCommId.StartsWith("NP")) return false;
            var buf = File.ReadAllBytes(trpPath);
            if (buf.Length < 96 || BinaryPrimitives.ReadUInt32BigEndian(buf) != Magic) return false;

            var entryNum = BinaryPrimitives.ReadUInt32BigEndian(buf.AsSpan(0x10));
            var entrySize = BinaryPrimitives.ReadUInt32BigEndian(buf.AsSpan(0x14));
            if (entrySize < 64 || entryNum == 0 || entryNum > 4096) return false;

            // trpKey = AES-128 do NPCommID (CBC com IV zero + 1 bloco = ECB), sem padding
            var comm = new byte[16];
            Encoding.ASCII.GetBytes(npCommId, 0, Math.Min(npCommId.Length, 16), comm, 0);
            byte[] trpKey;
            using (var aes = Aes.Create())
            {
                aes.Mode = CipherMode.ECB; aes.Padding = PaddingMode.None; aes.Key = trophyKey;
                trpKey = aes.EncryptEcb(comm, PaddingMode.None);
            }

            var xmlDir = Path.Combine(destino, "Xml");
            var iconDir = Path.Combine(destino, "Icons");
            Directory.CreateDirectory(xmlDir);
            Directory.CreateDirectory(iconDir);

            var escreveuXml = false;
            for (uint i = 0; i < entryNum; i++)
            {
                var o = 96 + (int)(i * entrySize);
                if (o + 64 > buf.Length) break;
                var nome = NomeEntrada(buf, o);
                var pos = (long)BinaryPrimitives.ReadUInt64BigEndian(buf.AsSpan(o + 0x20));
                var len = (long)BinaryPrimitives.ReadUInt64BigEndian(buf.AsSpan(o + 0x28));
                var flag = BinaryPrimitives.ReadUInt32BigEndian(buf.AsSpan(o + 0x30));
                if (pos < 0 || len < 0 || pos + len > buf.Length || nome.Length == 0) continue;

                if (flag == 0) // PNG em claro
                {
                    File.WriteAllBytes(Path.Combine(iconDir, nome), buf.AsSpan((int)pos, (int)len).ToArray());
                }
                else if (flag == 3 && len > 16) // XML cifrado: [IV 16][cifra]
                {
                    var iv = buf.AsSpan((int)pos, 16).ToArray();
                    var cifra = buf.AsSpan((int)pos + 16, (int)len - 16).ToArray();
                    if (cifra.Length % 16 != 0) continue;
                    byte[] claro;
                    using (var aes = Aes.Create())
                    {
                        aes.Mode = CipherMode.CBC; aes.Padding = PaddingMode.None; aes.Key = trpKey; aes.IV = iv;
                        claro = aes.DecryptCbc(cifra, iv, PaddingMode.None);
                    }
                    claro = SemPadding(claro);
                    if (!PareceTrophyXml(claro)) continue; // chave errada → bytes de lixo, não escrever
                    var nomeXml = Regex.Replace(nome, "ESFM", "XML", RegexOptions.IgnoreCase);
                    File.WriteAllBytes(Path.Combine(xmlDir, nomeXml), claro);
                    if (nomeXml.StartsWith("TROP", StringComparison.OrdinalIgnoreCase)) escreveuXml = true;
                }
            }
            return escreveuXml;
        }
        catch { return false; }
    }

    /// <summary>true se a chave decifra este .trp (a 1.a entrada XML sai como trophyconf). Não escreve nada.</summary>
    public static bool Decifravel(string trpPath, string npCommId, byte[] trophyKey)
    {
        try
        {
            if (trophyKey.Length != 16 || npCommId.Length < 12) return false;
            var buf = File.ReadAllBytes(trpPath);
            if (buf.Length < 96 || BinaryPrimitives.ReadUInt32BigEndian(buf) != Magic) return false;
            var entryNum = BinaryPrimitives.ReadUInt32BigEndian(buf.AsSpan(0x10));
            var entrySize = BinaryPrimitives.ReadUInt32BigEndian(buf.AsSpan(0x14));
            if (entrySize < 64) return false;
            var comm = new byte[16];
            Encoding.ASCII.GetBytes(npCommId, 0, Math.Min(npCommId.Length, 16), comm, 0);
            byte[] trpKey;
            using (var aes = Aes.Create()) { aes.Mode = CipherMode.ECB; aes.Padding = PaddingMode.None; aes.Key = trophyKey; trpKey = aes.EncryptEcb(comm, PaddingMode.None); }
            for (uint i = 0; i < entryNum && i < 4096; i++)
            {
                var o = 96 + (int)(i * entrySize);
                if (o + 64 > buf.Length) break;
                var pos = (long)BinaryPrimitives.ReadUInt64BigEndian(buf.AsSpan(o + 0x20));
                var len = (long)BinaryPrimitives.ReadUInt64BigEndian(buf.AsSpan(o + 0x28));
                var flag = BinaryPrimitives.ReadUInt32BigEndian(buf.AsSpan(o + 0x30));
                if (flag != 3 || len <= 16 || pos < 0 || pos + len > buf.Length) continue;
                var iv = buf.AsSpan((int)pos, 16).ToArray();
                var cifra = buf.AsSpan((int)pos + 16, (int)len - 16).ToArray();
                if (cifra.Length % 16 != 0) continue;
                using var a2 = Aes.Create();
                a2.Mode = CipherMode.CBC; a2.Padding = PaddingMode.None; a2.Key = trpKey; a2.IV = iv;
                return PareceTrophyXml(SemPadding(a2.DecryptCbc(cifra, iv, PaddingMode.None)));
            }
            return false;
        }
        catch { return false; }
    }

    /// <summary>parece um trophyconf de verdade (tem a tag &lt;trophy)? distingue chave certa de lixo</summary>
    static bool PareceTrophyXml(byte[] b) =>
        Encoding.ASCII.GetString(b, 0, Math.Min(b.Length, 8192)).Contains("<trophy", StringComparison.OrdinalIgnoreCase);

    static string NomeEntrada(byte[] buf, int o)
    {
        var fim = o;
        var max = o + 32;
        while (fim < max && buf[fim] != 0) fim++;
        return Encoding.ASCII.GetString(buf, o, fim - o).Trim();
    }

    /// <summary>corta tudo depois do último '>' (o shadPS4 faz o mesmo para tirar o padding do XML)</summary>
    static byte[] SemPadding(byte[] b)
    {
        for (var i = b.Length - 1; i >= 0; i--)
            if (b[i] == (byte)'>') return i + 1 == b.Length ? b : b[..(i + 1)];
        return b;
    }
}

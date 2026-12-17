// Assina o TrophiesHQ.exe para as atualizacoes automaticas (ver Atualizador.cs).
//   node scripts/assinar-pc.mjs --chave          cria a chave (uma so vez) e escreve ChavePublica.cs
//   node scripts/assinar-pc.mjs <TrophiesHQ.exe> assina o .exe da Release e poe-no em transferir/ com o manifesto
// A chave privada fica em dados/assinatura-pc.pem (fora do git): NUNCA a publiques.
// Assina-se "trophieshq-pc\0<versao>\0" + o .exe, com ECDSA P-256 / SHA-256 (formato r||s).
import { createHash, createPrivateKey, createPublicKey, generateKeyPairSync, sign, verify } from "node:crypto";
import { copyFileSync, existsSync, mkdirSync, readFileSync, writeFileSync } from "node:fs";
import path from "node:path";

const raiz = path.resolve(import.meta.dirname, "..");
const CHAVE = process.env.TROPHIESHQ_CHAVE_PC ?? path.join(raiz, "dados", "assinatura-pc.pem");
const SAIDA = process.env.TROPHIESHQ_TRANSFERIR ?? path.join(raiz, "transferir");
const CS = path.join(raiz, "ChavePublica.cs");

const spki = (k) => createPublicKey(k).export({ type: "spki", format: "der" }).toString("base64");

if (process.argv[2] === "--chave") {
  if (existsSync(CHAVE)) { console.error("ja existe", CHAVE, "- nao a substituo"); process.exit(1); }
  const { privateKey } = generateKeyPairSync("ec", { namedCurve: "P-256" });
  mkdirSync(path.dirname(CHAVE), { recursive: true });
  writeFileSync(CHAVE, privateKey.export({ type: "pkcs8", format: "pem" }), { mode: 0o600 });
  writeFileSync(CS, `namespace ConquistasPC;

/// <summary>Chave publica (ECDSA P-256, SubjectPublicKeyInfo) que assina as atualizacoes. Gerado por scripts/assinar-pc.mjs --chave.</summary>
static class ChavePublica
{
    public const string Spki = "${spki(privateKey)}";
}
`);
  console.log("chave criada em", CHAVE, "e ChavePublica.cs escrito");
  process.exit(0);
}

const exe = process.argv[2];
if (!exe || !existsSync(exe)) { console.error("uso: node scripts/assinar-pc.mjs <TrophiesHQ.exe>"); process.exit(1); }
const privada = createPrivateKey(readFileSync(CHAVE));
// a chave publica compilada na app tem de ser esta
const noCs = readFileSync(CS, "utf8").match(/Spki = "([^"]+)"/)?.[1];
if (noCs !== spki(privada)) { console.error("ChavePublica.cs nao corresponde a chave privada"); process.exit(1); }

const versao = readFileSync(path.join(raiz, "ConquistasPC.csproj"), "utf8").match(/<Version>([\d.]+)<\/Version>/)[1];
const corpo = readFileSync(exe);
// o .exe tem de ser mesmo desta versao (a versao do ficheiro vem do csproj)
if (!corpo.includes(Buffer.from(`${versao}.0`, "utf16le"))) { console.error(`o .exe nao parece ser a versao ${versao}`); process.exit(1); }
const msg = Buffer.concat([Buffer.from(`trophieshq-pc\0${versao}\0`), corpo]);
const assinatura = sign("sha256", msg, { key: privada, dsaEncoding: "ieee-p1363" });
if (!verify("sha256", msg, { key: createPublicKey(privada), dsaEncoding: "ieee-p1363" }, assinatura)) throw new Error("assinatura nao confere");

mkdirSync(SAIDA, { recursive: true });
copyFileSync(exe, path.join(SAIDA, "TrophiesHQ.exe"));
const manifesto = { versao, tamanho: corpo.length, sha256: createHash("sha256").update(corpo).digest("hex"), assinatura: assinatura.toString("hex") };
writeFileSync(path.join(SAIDA, "pc-manifesto.json"), JSON.stringify(manifesto, null, 2) + "\n");
console.log(`TrophiesHQ.exe v${versao}: ${corpo.length} bytes assinados; manifesto em`, path.join(SAIDA, "pc-manifesto.json"));

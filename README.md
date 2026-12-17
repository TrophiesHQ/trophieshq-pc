# TrophiesHQ PC

App de tabuleiro do Windows do [TrophiesHQ](https://trophieshq.org): vigia os troféus dos emuladores
**RPCS3** (PS3), **shadPS4** (PS4) e **Vita3K** (PS Vita) e envia-os para a tua conta no site, onde são
verificados.

*Windows tray app for [TrophiesHQ](https://trophieshq.org): watches trophies from RPCS3, shadPS4 and
Vita3K and sends them to your account, where the server verifies them.*

## Instalar

1. Descarrega `TrophiesHQ.exe` da página [Releases](../../releases).
2. Abre-o: instala-se em `%LOCALAPPDATA%\Programs\ConquistasPC` e fica ao lado do relógio.
3. Em **Ligar conta**, cola o código que o site te dá em *Conta → Ligar consola*.

O Windows pode mostrar o aviso azul do SmartScreen, porque o `.exe` não tem assinatura de código paga:
carrega em *Mais informações → Executar mesmo assim*.

## Compilar

Precisa do [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet publish ConquistasPC.csproj -c Release -o publicar
```

O resultado é um único `publicar\ConquistasPC.exe` (nas Releases chama-se `TrophiesHQ.exe`; é o mesmo programa).

## Atualizações

A partir da 0.4.6, a app atualiza-se sozinha. De 6 em 6 horas pergunta a `https://trophieshq.org` se há
versão nova e só a instala se a assinatura conferir (ECDSA P-256; a chave pública está em
`ChavePublica.cs`). Ver `Atualizador.cs`.

Cada etiqueta `vX.Y.Z` é compilada pela GitHub Action (`.github/workflows/release.yml`), que publica a
Release. A assinatura faz-se depois, fora do GitHub, com `scripts/assinar-pc.mjs`.

## Privacidade

- A app só fala com `https://trophieshq.org`.
- A *trophy key* do shadPS4 (para ler o `trophy00.trp` dos jogos PS4) fica só no teu PC
  (`%APPDATA%\ConquistasPC\config.json`) e nunca é enviada.

## Licença

[GPL-3.0](LICENSE). Créditos de terceiros em [TERCEIROS.md](TERCEIROS.md).
Contacto: admin@trophieshq.org

# TrophiesHQ PC

[English](README.md) · **Português**

App de tabuleiro do Windows do [TrophiesHQ](https://trophieshq.org): vigia os troféus dos emuladores
**RPCS3** (PS3), **shadPS4** (PS4) e **Vita3K** (PS Vita) e envia-os para a tua conta no site, onde são
verificados.

## Instalar

1. Descarrega `TrophiesHQ.exe` da [última versão](../../releases/latest).
2. Abre-o e carrega em **Sim**: instala-se em `%LOCALAPPDATA%\Programs\TrophiesHQ` e fica ao lado do relógio.
3. Carrega em **Obter código**: a app mostra um código de 6 letras. Escreve-o no site, em *Conta → Ligar consola*.

O Windows pode mostrar o aviso azul do SmartScreen, porque o `.exe` não tem assinatura de código paga:
carrega em *Mais informações → Executar mesmo assim*.

## Atualizações

A app atualiza-se sozinha (desde a 0.4.6). De 6 em 6 horas pergunta a `https://trophieshq.org` se há
versão nova e só a instala se a assinatura conferir (ECDSA P-256; a chave pública está em
`ChavePublica.cs`). Ver `Atualizador.cs`.

Na janela da app (duplo clique no ícone) a secção **Atualizações** mostra a tua versão, tem o botão
**Procurar atualizações** e deixa desligar a instalação automática: aí a app só avisa que há versão
nova e espera que carregues em **Instalar**.

Cada etiqueta `vX.Y.Z` é compilada pela GitHub Action (`.github/workflows/release.yml`), que publica a
Release. A assinatura faz-se depois, fora do GitHub, com `scripts/assinar-pc.mjs`.

## Jogo limpo

### RPCS3

Um troféu PS3 só conta se o log do RPCS3 mostrar o próprio jogo a desbloqueá-lo. Troféus escritos no
`TROPUSR.DAT` à mão ou com uma ferramenta de troféus ficam marcados como batota. Tal como no modo hardcore do
RetroAchievements, troféus ganhos numa sessão com um savestate carregado, o gestor de cheats, um patch que
ajuda a jogar (patches de gráficos ou desempenho, como 60 FPS ou resolução, podem ficar) ou `Clocks scale`
abaixo de 100 ficam em "modo livre" e não contam. Continuar uma sessão suspensa não conta como ajuda. Ver `Rpcs3.cs`.

### shadPS4

A mesma ideia: um troféu PS4 só conta se o log do shadPS4 mostrar `Unlocking trophy id N`, e um patch ou cheat
que ajuda a jogar (`Applied patch: …`; os de gráficos e desempenho podem ficar) passa a modo livre. Se o log
estiver desligado, filtrado ou cheio, a app não consegue provar nada e o troféu vai para revisão em vez de ser
marcado como batota. Ver `ShadPs4.cs`.

### Vita3K

O Vita3K não escreve os desbloqueios no log, por isso não há prova pelo log. O modo livre aplica-se na mesma:
patches do jogo (o nome é o comentário `#` por cima; os de gráficos e desempenho podem ficar) e um ficheiro de
cheats do jogo (o Vita3K liga e desliga cheats sem escrever no log). Ver `Vita3k.cs`.

### Todos os emuladores

- Só contam os troféus do jogo que está mesmo a correr: o NPWR vem do log do emulador ou da pasta do próprio jogo,
  não de qualquer ficheiro de troféus que tenha mudado.
- As linhas do log só contam no canal certo, por isso um título de jogo com texto de desbloqueio não finge nada.
- Um editor de memória (Cheat Engine, ArtMoney, Squalr…) aberto com um jogo a correr = modo livre. Ver `Memoria.cs`.
- O site manda para revisão um troféu novo cuja data escrita pelo emulador no ficheiro falte ou esteja a mais de
  30 minutos da hora em que chegou.

## Compilar

Precisa do [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet publish TrophiesHQ.csproj -c Release -o publicar
```

O resultado é um único `publicar\TrophiesHQ.exe`.

## Privacidade

- A app só fala com `https://trophieshq.org`.
- A *trophy key* do shadPS4 (para ler o `trophy00.trp` dos jogos PS4) fica só no teu PC
  (`%APPDATA%\TrophiesHQ\config.json`) e nunca é enviada.

## Licença

[GPL-3.0](LICENSE). Créditos de terceiros em [TERCEIROS.md](TERCEIROS.md).
Contacto: admin@trophieshq.org

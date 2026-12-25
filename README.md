# TrophiesHQ PC

**English** · [Português](README.pt.md)

Windows tray app for [TrophiesHQ](https://trophieshq.org): it watches trophies from the **RPCS3** (PS3),
**shadPS4** (PS4) and **Vita3K** (PS Vita) emulators and sends them to your account on the site, where
they are verified.

## Install

1. Download `TrophiesHQ.exe` from the [latest release](../../releases/latest).
2. Open it and click **Yes**: it installs to `%LOCALAPPDATA%\Programs\TrophiesHQ` and sits next to the clock.
3. Click **Get code**: the app shows a 6-letter code. Type it on the site, in *Account → Connect console*.

Windows may show the blue SmartScreen warning, because the `.exe` has no paid code-signing certificate:
click *More info → Run anyway*.

## Updates

The app updates itself (since 0.4.6). Every 6 hours it asks `https://trophieshq.org` whether there is a
new version, and only installs it if the signature checks out (ECDSA P-256; the public key is in
`ChavePublica.cs`). See `Atualizador.cs`.

In the app window (double-click the tray icon) the **Updates** section shows your version, has a
**Check for updates** button and lets you turn automatic installs off: then the app only tells you
about a new version and waits for you to click **Install**.

Each `vX.Y.Z` tag is built by the GitHub Action (`.github/workflows/release.yml`), which publishes the
release. Signing happens afterwards, outside GitHub, with `scripts/assinar-pc.mjs`.

## Fair play

### RPCS3

A PS3 trophy only counts if the RPCS3 log shows the game itself unlocking it. Trophies written into
`TROPUSR.DAT` by hand or with a trophy tool are flagged as cheating. Like RetroAchievements hardcore mode,
trophies earned in a session with a loaded savestate, the cheat manager, a patch that helps you play
(graphics or performance patches such as 60 FPS or resolution are fine) or `Clocks scale` under 100 are
"free mode" and don't count. Resuming a suspended session is fine. See `Rpcs3.cs`.

### shadPS4

Same idea: a PS4 trophy only counts if the shadPS4 log shows `Unlocking trophy id N`, and a patch or cheat
that helps you play (`Applied patch: …`, graphics and performance ones are fine) means free mode. If the
log is off, filtered or full, the app can't prove anything, so the trophy goes to review instead of being
called cheating. See `ShadPs4.cs`.

### Vita3K

Vita3K doesn't log trophy unlocks, so there's no log proof. Free mode still applies: patches for the game
(the name is the `#` comment above them; graphics and performance ones are fine) and a cheat file for the
game (Vita3K turns cheats on and off without logging it). See `Vita3k.cs`.

### All emulators

- Only the trophies of the game that is actually running count: its NPWR comes from the emulator's log or the
  game's own folder, not from whichever trophy file changed.
- Log lines only count from the right channel, so a game title with unlock text in it fakes nothing.
- A memory editor (Cheat Engine, ArtMoney, Squalr…) open while a game runs means free mode. See `Memoria.cs`.
- The site sends a new trophy to review when the date the emulator wrote in the file is missing or more than 30
  minutes away from when it arrived.

## Build

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet publish TrophiesHQ.csproj -c Release -o publicar
```

The result is a single `publicar\TrophiesHQ.exe`.

The app is in English, or in Portuguese if Windows is in Portuguese. Code comments are in Portuguese.

## Privacy

- The app only talks to `https://trophieshq.org`.
- The shadPS4 *trophy key* (to read the `trophy00.trp` of PS4 games) stays on your PC only
  (`%APPDATA%\TrophiesHQ\config.json`) and is never sent.

## Licence

[GPL-3.0](LICENSE). Third-party credits in [TERCEIROS.md](TERCEIROS.md) (Portuguese).
Contact: admin@trophieshq.org

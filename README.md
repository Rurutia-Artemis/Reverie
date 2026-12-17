<p align="center">
  <img src="./assets/readme/hero.svg" width="100%" alt="Reverie: a spare second screen becomes a music panel and an AI usage dashboard">
</p>

<p align="center"><b>English</b> · <a href="./README.zh-CN.md">中文</a> · <a href="./README.ja.md">日本語</a></p>

A macOS menu-bar app that turns a small secondary display into a now-playing panel and an AI-usage dashboard.

<p align="center"><img src="docs/screenshots/music.png" width="100%" alt="Music page: cover art, title, progress, controls and synced lyrics"></p>
<p align="center"><img src="docs/screenshots/quota.png" width="100%" alt="Usage page: Claude, Codex and Antigravity rate-limit rings with plan badges"></p>
<p align="center"><img src="docs/screenshots/cost.png" width="100%" alt="Spend page: total ring and per-model spend with daily bars for Claude, Codex and Antigravity"></p>

**Three pages**, switched from the menu-bar icon (optional global `⌥↑ / ⌥↓` shortcuts and pointer lock can be toggled in Settings):

- **Music** — cover art, title, synced lyrics (with translation), progress and prev / play / next. Fresh installs enable NetEase Cloud Music, Apple Music, Spotify and QQ Music by default; choose which apps count in Settings. The background is the cover art blurred, so every song recolors the page. Optional real-time audio spectrum (currently supports NetEase Cloud Music and Apple Music; other players or tracks without lyrics fall back cleanly to an animated waveform).
- **Usage** — rate limits for Claude Code, Codex and Antigravity (5-hour, weekly, per model such as Fable, Codex credits), plan badge, cycle progress and a "running fast" warning. Read from the `claude`, `codex` and `agy` command-line tools on this Mac (proxy environment variables are forwarded). 21 more usage / balance APIs (DeepSeek, Kimi, Z.ai GLM, MiniMax, OpenRouter …) can be switched on with your own key.
- **Spend** — what your local Claude Code, Codex and Antigravity usage *would* cost at API prices, per model, grouped by your system timezone for the last 7 days or this month. Three styles: ring, ranking, trend. (Subscribers pay a flat fee; this is a reference number, not a bill.)

Themes: dark, light, butter, pink, or follow the system. Defaults to Chinese UI with one-click switching to English in Settings; rendered with bundled Alimama FangYuanTi VF.

## Any screen size, your own layout

Designed on a 2304×528 ultrawide bar display. On any other display (16:9, 4:3, portrait …) the pages are laid out on a snap grid, and you can rearrange them in the **Layout Studio** on your main screen: drag widgets, pull an edge to resize, click "＋" on an empty cell to add one. The preview is the panel itself, drawn at the real size.

<p align="center"><img src="docs/screenshots/studio.png" width="80%" alt="Layout Studio in Settings: live preview of the Usage page and a widget box with thumbnails"></p>
<p align="center"><img src="docs/screenshots/grid.png" width="60%" alt="The Usage page laid out on a 16:9 display in the pink theme"></p>

## How it works

<p align="center">
  <img src="./assets/readme/workflow.svg" width="100%" alt="Three local sources feed three pages: macOS Now Playing feeds Music; the claude, codex and agy CLIs plus optional usage APIs feed Usage; local session logs priced with models.dev feed Spend">
</p>

## Install

Reverie is built from source. Requirements: macOS 14+ (the live spectrum needs 14.2+, and building needs the 14.2+ SDK), Xcode Command Line Tools, `cmake`, and — for the usage / spend pages — [Claude Code](https://claude.com/claude-code), [Codex CLI](https://github.com/openai/codex) and / or Antigravity (`agy`) logged in.

```bash
git clone https://github.com/Rurutia-Artemis/Reverie.git
cd Reverie
bash scripts/setup.sh        # fetches and builds mediaremote-adapter (pinned commit)
bash scripts/make-cert.sh    # one-time: a self-signed "Reverie Local" code-signing certificate
bash app/build.sh            # app/Reverie.app
bash scripts/install.sh app/Reverie.app --enable-autostart  # first install: /Applications + start at login
```

To update later, rebuild and run `bash scripts/deploy.sh app/Reverie.app`: it swaps in the new build, checks the panel window and rolls back if the check fails.

Why the certificate: macOS ties Accessibility grants to the signing identity. A stable self-signed identity keeps those grants across rebuilds; without it `build.sh` falls back to ad-hoc signing and you re-grant after every build.

First launch picks the smallest **external** non-primary display (skipping a laptop's built-in screen) and remembers it. Change it in Settings → Display & System. Pointer lock and global `⌥↑ / ⌥↓` page shortcuts are off by default on fresh installs and can be toggled in Settings.

**Display hardware note**: the secondary screen must be recognized by macOS as a standard extended display (HDMI or USB-C video displays, ultrawide bar displays, Sidecar iPads, etc.). Budget USB-only screens that rely on proprietary vendor drivers may not work out of the box.

### Uninstall

```bash
launchctl bootout "gui/$(id -u)/com.local.reverie" 2>/dev/null || true
rm -rf /Applications/Reverie.app ~/Library/LaunchAgents/com.local.reverie.plist
# Optional: remove local caches, logs and preferences
rm -rf ~/Library/Application\ Support/Reverie ~/Library/Logs/Reverie
defaults delete com.local.reverie 2>/dev/null || true
```

> [!TIP]
> Want to change something — a widget, a color, a new data source? Point an AI coding agent at this repo. See **[Customize Reverie with an AI agent](docs/customize-with-ai.md)**.

## Android LAN Companion (Experimental)

The repository retains an experimental native Android companion client (`android/`, Kotlin + Jetpack Compose) and its macOS LAN WebSocket server (`app/Sources/Remote/`), documented in [docs/android/README.md](docs/android/README.md) and [docs/android/protocol.md](docs/android/protocol.md). It has not been verified on physical Android hardware and is disabled in the macOS settings UI by default, left in place for anyone interested in continuing it.

## Permissions it asks for

- **Accessibility** — to move stray windows off the secondary display and (if enabled) keep the pointer off it.
- **System audio recording** — only when you explicitly switch to Real Spectrum mode; listens to the playing music app only (NetEase Cloud Music or Apple Music), nothing is recorded or saved. Never triggered in Lyrics mode.
- **Login item** — if you enable autostart.

## Privacy

Everything runs locally.

- Now-playing data comes from macOS MediaRemote via [mediaremote-adapter](https://github.com/ungive/mediaremote-adapter).
- Lyrics and hi-res covers are fetched from NetEase's public API by title + artist.
- Usage is read by spawning `claude -p` (control request `get_usage`; no prompt is sent, no quota is used), `codex app-server` (`account/rateLimits/read`) and `agy usage --json`. Reverie does not use or store their tokens. For the Claude plan multiplier it reads the Keychain item Claude Code stores (via `/usr/bin/security`) and keeps only the tier field; the token in that item is never used, cached or logged. You can also pick the plan badge by hand in Settings → Accounts.
- Optional usage APIs call each provider's own endpoint with the key you enter; keys live only in the macOS Keychain, never in settings, layouts or logs.
- Spend is computed from `~/.claude/projects/**/*.jsonl`, `~/.codex/sessions/**/*.jsonl`, `~/.codex/archived_sessions/**/*.jsonl` and Antigravity's local session database (read-only), with prices from [models.dev](https://models.dev); an incremental cache lives in `~/Library/Application Support/Reverie/`.
- **Settings → Usage & Spend → Spend accounts** combines accounts by default. Filter each provider separately, assign local nicknames or add a dedicated configuration folder per account. Reverie also reads Orca’s local Antigravity session databases and, when available, matches session and turn metadata to anonymized accounts. Unassigned records stay in the total. Unpriced requests are flagged and excluded. This does not combine subscription quotas.

## Development

```bash
bash app/test.sh                                              # unit tests
REVERIE_FIXTURE=quota-design REVERIE_SNAPSHOT=/tmp/x.png app/Reverie.app/Contents/MacOS/Reverie   # deterministic render
REVERIE_SNAPSHOT=/tmp/x.png REVERIE_PAGE=cost REVERIE_SNAPSHOT_SIZE=1920x1080 app/Reverie.app/Contents/MacOS/Reverie   # live render at any size
swift scripts/check-window.swift                              # what is on the target display right now
```

`AGENTS.md` holds the project rules, `docs/模块地图.md` the module map and `docs/design.md` the design spec (all in Chinese; AI agents read them fine). Design tokens live in `app/Sources/UI/Theme.swift`.

## Credits

- [mediaremote-adapter](https://github.com/ungive/mediaremote-adapter) — now-playing on macOS 15.4+
- [CodexBar](https://github.com/steipete/CodexBar) — reference for the CLI probes and pricing table
- Fonts: 阿里妈妈方圆体 (Alimama FangYuanTi VF) © Taobao (China) Software Co., Ltd., bundled under its free commercial license; M PLUS Rounded 1c (SIL Open Font License) for Japanese kana

Not affiliated with Anthropic, OpenAI, Google, NetEase or any provider listed above; names are trademarks of their owners.

## License (Source-Available · Noncommercial)

[PolyForm Noncommercial 1.0.0](./LICENSE) © 2026 [Rurutia-Artemis](https://github.com/Rurutia-Artemis) (source-available, not an OSI open-source license)

- **No commercial use.** Free to use, change and share for noncommercial purposes.
- **Keep the author credit.** Any copy or modified version you share must include the `Required Notice` line from `LICENSE` (author and project link) and the license terms.

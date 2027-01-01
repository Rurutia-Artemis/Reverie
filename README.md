<p align="center"><img src="./app/Resources/Reverie.iconset/icon_256x256.png" width="96" alt="Reverie"></p>

<h1 align="center">Reverie</h1>

<p align="center"><strong>Music, AI limits and spend estimates on a spare screen.</strong></p>

<p align="center"><b>English</b> · <a href="./README.zh-CN.md">中文</a> · <a href="./README.ja.md">日本語</a></p>

<p align="center"><strong><a href="https://github.com/Rurutia-Artemis/Reverie/releases/tag/v0.4.0">Mac DMG</a> · <a href="https://github.com/DUOROUNAI/Reverie/releases/tag/windows-v0.2.1">Windows x64</a></strong></p>

<p align="center">macOS 14+ · Universal DMG<br>Windows 10 version 2004 or later · x64 · Unsigned installer</p>

<p align="center">Mac source in this repo · Windows by <a href="https://github.com/DUOROUNAI/Reverie">@DUOROUNAI</a></p>

You’re halfway through a function. What’s that song? And when does your Claude limit reset? Neither question should cost you a window switch.

**Reverie puts the answers on a second screen.** Use the bar under your monitor, a small speaker display or a spare portable screen. Try the simulator before connecting a screen.

<p align="center"><img src="docs/screenshots/music.gif" width="100%" alt="Mac: the sky clock, music playback, and a track change"></p>

## When the track changes

On Mac, play a song in NetEase Cloud Music, Apple Music, Spotify or QQ Music. While idle, a full-screen sky clock follows the time of day. Start or stop playback to move between the clock and Music. When a track changes, the cover flips and a wave of color rolls across the song title. Each line of lyrics scrolls into focus as it’s sung, with a translation when available. Pause or skip a track without bringing the player to the front.

Music works without an AI account. For a live spectrum, enable Real Spectrum for NetEase Cloud Music or Apple Music on macOS 14.2 or later.

## Build your own screen

<p align="center"><img src="docs/screenshots/widgets.png" width="100%" alt="Focus timer, system status, weather, reset countdowns and calendar"></p>

**Mac v0.2.0 added five widgets**: next quota resets, system status, weather, a monthly calendar and a focus timer. That brings the total to **13**, including music controls, lyrics, usage and spend.

Try putting a focus timer on the left, with the weather and your next reset beside it. Drag a widget into **Layout Studio** on your main display. Its neighbors make room, then it snaps into place. Pick S, M or L for the new widgets, or drag an edge to resize. Save different arrangements for a bar, a 16:9 or 4:3 display, or a portrait screen.

<details>
<summary>Layout Studio and a 16:9 layout</summary>

<p align="center"><img src="docs/screenshots/studio.png" width="90%" alt="Layout Studio and a 16:9 layout"></p>

<p align="center"><img src="docs/screenshots/grid.png" width="75%" alt="Layout Studio and a 16:9 layout"></p>

</details>

## What’s left, and what would it cost?

<p align="center"><img src="docs/screenshots/quota.png" width="100%" alt="Usage: Claude, Codex and Antigravity limits and resets"></p>

**Usage tracks limits.** Check Claude Code, Codex and Antigravity usage, reset times and warnings when you’re using your quota unusually fast. Bring your own keys for 21 optional integrations, including DeepSeek, Kimi and OpenRouter.

<p align="center"><img src="docs/screenshots/cost.png" width="100%" alt="Spend: API estimates by provider, model and day"></p>

**Spend estimates API costs.** Price local sessions for the last seven days or this month, broken down by model and day. Switch between a ring, ranking and trend view. **This isn’t your subscription bill.**

Two accounts? In **Settings → Usage & Spend → Spend accounts**, combine or filter accounts separately for each provider, add nicknames or point to another profile folder. Orca’s Antigravity sessions count too. Unassigned usage stays in the total. Requests without a known price are counted but excluded from the estimate. Subscription quotas never stack.

## On Windows, let the wallpaper take over

<a href="https://github.com/DUOROUNAI/Reverie"><img src="https://raw.githubusercontent.com/DUOROUNAI/Reverie/33a7014955fde10dccbf72e2ddaab07fd6c8e75b/windows/showcase/clock.png" width="100%" alt="Windows: a clock over a sunset wallpaper, by DUOROUNAI"></a>

[DUOROUNAI](https://github.com/DUOROUNAI/Reverie) develops and releases the Windows edition in a separate fork. Show lyrics while music plays, then rotate through wallpapers and a clock when idle, or stay on the wallpaper after playback stops. The Windows build does not include the new Mac transitions. Connect Wallpaper Engine, switch pages based on the foreground app or let the clock move out of a desktop pet’s way.

The Windows edition has **31 widgets**: 13 counterparts to the Mac originals and 18 Windows additions. Spend reports local token usage, with separate ledgers. The clock above is a Windows example. See the [feature comparison](https://github.com/DUOROUNAI/Reverie/blob/windows-preview/windows/docs/comparison.md), [source](https://github.com/DUOROUNAI/Reverie) and [Windows build instructions](https://github.com/DUOROUNAI/Reverie/blob/windows-preview/windows/README.md).

## Install

### Mac

**[Download Reverie 0.4.0](https://github.com/Rurutia-Artemis/Reverie/releases/download/v0.4.0/Reverie-0.4.0.dmg)** · About 15 MB, macOS 14 or later. Runs on Apple silicon and Intel. Intel hardware hasn’t been tested yet.

1. Double-click the downloaded file and drag Reverie onto Applications in the window that opens.
2. Open your Applications folder and double-click Reverie. macOS says Reverie is an app downloaded from the Internet and asks if you want to open it. Click **Open**.
3. Connect your small screen and follow the four steps: pick the screen, play a song, AI limits, turning pages. You can skip any time, and you can preview without a screen.

Reverie isn’t in the Dock. Its icon sits in the menu bar at the top right of your screen. **Can’t find it? Open Reverie again and Settings appears.**

It works right away, with no permissions to grant first. The interface is in Chinese on a Chinese system and in English on any other. Switch at the top right of the guide or Settings.

#### When something looks wrong

| What you see | What to do |
|---|---|
| Nothing on the small screen | Open System Settings → Displays and look for it. If it’s there, set **Use as** to **Extended display**. If it isn’t, check the cable and power. Some USB panels need their own software to show a picture. macOS can’t see those, so Reverie can’t use them. |
| Only a clock | That’s what shows when nothing is playing. Play a song and it changes. NetEase Cloud Music, Apple Music, Spotify and QQ Music work right away. Turn on browsers and other apps in Settings → Music. |
| No limits on Usage | Reverie reads [Claude Code](https://claude.com/claude-code), [Codex CLI](https://github.com/openai/codex) and Antigravity (`agy`) on this Mac. Numbers appear once one is installed and signed in. The web and desktop apps don’t count. Don’t need it? Click **Hide this page**. |
| Spend keeps counting | The first time, it goes through your past records. A long history can take a few minutes. Amounts appear once the count is done. If you quit midway, it picks up where it left off. |
| A window is stuck behind Reverie | Click the Reverie icon in the menu bar and choose **Turn On Window Moving in Settings…**. In Settings → Display & System, turn on **Move windows out from behind Reverie**, then click **Allow** and turn Reverie on in the Accessibility list. From then on, windows that land behind it move to your main screen by themselves. Leave it off and everything else still works. |

#### Update

The menu bar tells you when a new version is out. Download it, choose **Quit Reverie** from the menu bar icon, drag the new copy into Applications and choose **Replace**. Your settings stay.

#### Uninstall

1. Turn off **Launch at login** in Settings → Display & System. If you entered any API keys, click **Clear credentials** in Settings → Accounts & APIs.
2. Choose **Quit Reverie** from the menu bar icon, then drag Reverie from Applications to the Trash.

To remove settings and caches too, press `⇧⌘G` in Finder, open each place below and drag the item with Reverie in its name to the Trash.

- `~/Library/Application Support`
- `~/Library/Logs`
- `~/Library/Preferences` (the file is `com.local.reverie.plist`)

### Windows

**[Windows x64 · 0.2.1](https://github.com/DUOROUNAI/Reverie/releases/tag/windows-v0.2.1)** · Windows 10 version 2004 or later, including Windows 11. Install [.NET 9 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/9.0), then choose the `.exe` on the release page. The installer is **unsigned**. A SHA-256 checksum is provided alongside it. Try the offline samples in Reverie Simulator without a second screen. [Windows setup guide](https://github.com/DUOROUNAI/Reverie#第一次使用)

Permissions, privacy and build instructions below apply to **Mac**. [Changelog](CHANGELOG.md)

> [!TIP]
> Want to change something — a widget, a color, a new data source? Point an AI coding agent at this repo. See **[Customize Reverie with an AI agent](docs/customize-with-ai.md)**.

<details>
<summary><strong>Mac permissions and data sources</strong></summary>

### Permissions it asks for

- **Accessibility** — asked only when you turn on moving covered windows to your main screen, or keeping the pointer off the second one, in Settings. Both are off on a new install, and everything else works without it.
- **System audio recording** — only when you explicitly switch to Real Spectrum mode; listens to the playing music app only (NetEase Cloud Music or Apple Music), nothing is recorded or saved. Missing lyrics never trigger audio capture.
- **Login item** — if you enable autostart. The menu bar warns you if macOS disables the login item.

### Data sources and network requests

- Now-playing data comes from macOS MediaRemote via [mediaremote-adapter](https://github.com/ungive/mediaremote-adapter).
- Lyrics and hi-res covers are fetched from NetEase's public API by title + artist.
- Weather comes from [Open-Meteo](https://open-meteo.com) (CC BY 4.0). Only the city's coordinates, rounded to two decimals, are sent. Searching for a city sends the name you type to Open-Meteo and Apple's place lookup; your location is never used. With no city chosen, nothing is requested.
- Once a day Reverie asks GitHub whether there is a newer release. It only tells you, it never downloads anything. Turn it off in Settings → Display & System.
- Usage is read by spawning `claude -p` (control request `get_usage`; no prompt is sent, no quota is used), `codex app-server` (`account/rateLimits/read`) and `agy usage --json`. Reverie does not use or store their tokens. For the Claude plan multiplier it reads the Keychain item Claude Code stores (via `/usr/bin/security`) and keeps only the tier field; the token in that item is never used, cached or logged. You can also pick the plan badge by hand in Settings → Accounts & APIs.
- Optional usage APIs call each provider's own endpoint with the key you enter; keys live only in the macOS Keychain, never in settings, layouts or logs.
- Spend is computed from `~/.claude/projects/**/*.jsonl`, `~/.codex/sessions/**/*.jsonl`, `~/.codex/archived_sessions/**/*.jsonl` and Antigravity's local session database (read-only), with prices from [models.dev](https://models.dev); an incremental cache lives in `~/Library/Application Support/Reverie/`.
- **Settings → Usage & Spend → Spend accounts** combines accounts by default. Filter each provider separately, assign local nicknames or add a dedicated configuration folder per account. Reverie also reads Orca’s local Antigravity session databases and, when available, matches session and turn metadata to anonymized accounts. Unassigned records stay in the total. Unpriced requests are flagged and excluded. This does not combine subscription quotas.

</details>

<details>
<summary><strong>Build, test or uninstall on macOS</strong></summary>

### Build from source

You need the Xcode Command Line Tools (macOS 14.2 SDK or later).

```bash
git clone https://github.com/Rurutia-Artemis/Reverie.git
cd Reverie
bash scripts/setup.sh        # fetches and builds mediaremote-adapter (pinned commit)
bash scripts/make-cert.sh    # one-time: a self-signed "Reverie Local" code-signing certificate
REVERIE_ALLOW_ADHOC=0 bash app/build.sh            # app/Reverie.app
bash app/test.sh
codesign --verify --deep --strict app/Reverie.app
```

For a first install from source, run the following only after the checks pass. Omit `--enable-autostart` to start manually.

```bash
bash scripts/install.sh app/Reverie.app --enable-autostart  # first install: /Applications + start at login
```

To update later, rebuild and run `bash scripts/deploy.sh app/Reverie.app`: it swaps in the new build, checks the panel window and rolls back if the check fails.

Why the certificate: macOS ties Accessibility grants to the signing identity. A stable self-signed identity keeps those grants across rebuilds; the build command above stops if that identity is missing.

On a new install, the guide suggests the smallest **external** non-primary display and takes no screen until you click **Use this screen**. Change it in Settings → Display & System. Existing installs keep their screen. Pointer lock and global `⌥↑ / ⌥↓` page shortcuts are off by default on fresh installs and can be toggled in Settings.

**Display hardware note**: the secondary screen must be recognized by macOS as a standard extended display (HDMI or USB-C video displays, ultrawide bar displays, Sidecar iPads, etc.). Budget USB-only screens that rely on proprietary vendor drivers may not work out of the box.

AI assistants: build in a permanent folder. Check the test output for failures and verify the app signature. Ask before installing or enabling launch at login. Leave account sign-in and macOS permissions to the user.

### Development

```bash
bash app/test.sh                                              # unit tests
REVERIE_FIXTURE=quota-design REVERIE_SNAPSHOT=/tmp/x.png app/Reverie.app/Contents/MacOS/Reverie   # deterministic render
REVERIE_SNAPSHOT=/tmp/x.png REVERIE_PAGE=cost REVERIE_SNAPSHOT_SIZE=1920x1080 app/Reverie.app/Contents/MacOS/Reverie   # live render at any size
swift scripts/check-window.swift                              # what is on the target display right now
```

`AGENTS.md` holds the project rules, `docs/模块地图.md` the module map and `docs/design.md` the design spec (all in Chinese; AI agents read them fine). Design tokens live in `app/Sources/UI/Theme.swift`.

### Uninstall a source build

```bash
launchctl bootout "gui/$(id -u)/com.local.reverie" 2>/dev/null || true
rm -rf /Applications/Reverie.app ~/Library/LaunchAgents/com.local.reverie.plist
# Optional: remove local caches, logs and preferences
rm -rf ~/Library/Application\ Support/Reverie ~/Library/Logs/Reverie
defaults delete com.local.reverie 2>/dev/null || true
```

</details>

<details>
<summary><strong>Android companion (experimental)</strong></summary>

The repository retains an experimental native Android companion client (`android/`, Kotlin + Jetpack Compose) and its macOS LAN WebSocket server (`app/Sources/Remote/`), documented in [docs/android/README.md](docs/android/README.md) and [docs/android/protocol.md](docs/android/protocol.md). It has not been verified on physical Android hardware and is off by default. There is no switch in the Mac settings yet.

</details>

## Credits

- [mediaremote-adapter](https://github.com/ungive/mediaremote-adapter) — now-playing on macOS 15.4+
- [CodexBar](https://github.com/steipete/CodexBar) — reference for the CLI probes and pricing table
- Weather data: [Open-Meteo](https://open-meteo.com) (CC BY 4.0)
- Fonts: 阿里妈妈方圆体 (Alimama FangYuanTi VF) © Taobao (China) Software Co., Ltd., bundled under its free commercial license; M PLUS Rounded 1c (SIL Open Font License) for Japanese kana

Not affiliated with Anthropic, OpenAI, Google, NetEase or any provider listed above; names are trademarks of their owners.

## License (Source-Available · Noncommercial)

[PolyForm Noncommercial 1.0.0](./LICENSE) © 2026 [Rurutia-Artemis](https://github.com/Rurutia-Artemis) (source-available, not an OSI open-source license)

- **No commercial use.** Free to use, change and share for noncommercial purposes.
- **Keep the author credit.** Any copy or modified version you share must include the `Required Notice` line from `LICENSE` (author and project link) and the license terms.

# Customize Reverie with an AI agent

<p><b>English</b> · <a href="./customize-with-ai.zh-CN.md">中文</a> · <a href="./customize-with-ai.ja.md">日本語</a></p>

This repo is organized to be changed by AI coding agents (Claude Code, Codex, Cursor …). The project rules, the module map and the design spec are written down as files, so an agent can find the right file and check its own work. You don't need to know Swift — you need to say clearly what you want.

## 1. Set up (once)

1. Install Reverie as described in the [README](../README.md#install) and make sure `bash app/build.sh` succeeds.
2. Open your agent in the repo root, e.g. `cd Reverie && claude` or `codex`.
3. The agent picks up `AGENTS.md` automatically (Claude Code reads the same file through `CLAUDE.md`). With any other agent, start by asking it to read `AGENTS.md` (rules), `docs/模块地图.md` (what each part of the code does and how to test it) and `docs/design.md` (colors, type sizes, spacing). They are written in Chinese; agents read them fine, and you can talk to the agent in any language.

## 2. Asking for a change

Say three things: **what** to change, **where** (which page, which screen size) and **how you'll know it's done**. Copy and adapt:

- "Make the lyrics on the music page one size bigger and the current line bold. Show me renders on the ultrawide bar and on 16:9."
- "Add a mint-green theme for both the panel and the Settings window; keep text contrast high enough in light and dark."
- "My panel is 1920×480. Make the default layout clock on the left, usage in the middle, spend on the right."
- "Add a new usage source, XXX. Its API docs are at <link>. Store the key in the Keychain, the same way DeepSeek does."
- "Add a widget to the usage page that shows how long until the 5-hour limit resets."

Tip: for bigger changes, ask for the plan first — "tell me which files you'll change and how you'll test it; wait for my OK".

## 3. Make it prove the change

Before it hands the work back, have it run:

- **Build and tests**: `bash app/build.sh` and `bash app/test.sh` must pass.
- **Renders**: Reverie can draw any page off-screen with fixed sample data, no panel needed. For example
  `REVERIE_FIXTURE=quota-design REVERIE_THEME=pink REVERIE_SNAPSHOT=/tmp/x.png app/Reverie.app/Contents/MacOS/Reverie`
  Scene names, themes, language (`REVERIE_LANG=en`) and screen size (`REVERIE_SNAPSHOT_SIZE=1280x720`) are listed in the last section of `docs/design.md`.
- **Nothing else changed**: if the change touches the panel, build the app from the code *before* the change, keep it somewhere, then run `bash scripts/compare-pages.sh <that Reverie.app>` for a pixel-by-pixel comparison of every page.

One-liner: "After the change, run build and test and show me before/after renders. If anything fails, say so — don't call it done."

## 4. Install it on your Mac

The first time, use `bash scripts/install.sh app/Reverie.app --enable-autostart` (the README step). After each change, update with:

```bash
caffeinate -d -i bash scripts/deploy.sh app/Reverie.app
```

It installs the new build, checks the panel window, and rolls back to the old version if the check fails. Keep the Mac awake and unlocked while it runs (that's what `caffeinate` is for), otherwise the check fails and it rolls back. The old version is not kept after a successful deploy; to have a way back, copy `/Applications/Reverie.app` somewhere first and use `bash scripts/rollback.sh <that copy>` when needed.

## 5. Rules worth reminding the agent of

They're all in `AGENTS.md`, but a reminder helps:

- API keys live only in the macOS Keychain — never in settings, layout files or logs.
- Claude / Codex / Antigravity session logs and databases are read-only.
- Colors come from `T.palette` and type sizes from `T.Size`; no hard-coded numbers in pages.
- Settings text is written as `L("中文", "English")` — add both languages together.
- Sign with the `Reverie Local` certificate before deploying; an ad-hoc signed build makes you re-grant Accessibility every time.

## 6. If something breaks

- **Code**: use a branch per change (`git checkout -b my-change`). Not happy? First set uncommitted changes aside with `git stash -u` (or commit them on the branch), then `git checkout main` — switching branches directly carries uncommitted changes along.
- **Installed app**: check out a commit that worked, rebuild with `bash app/build.sh` and deploy again, or run `bash scripts/rollback.sh` with the copy you kept.
- **Layout**: the Layout Studio has undo, redo and "Restore" in its top-right corner.

## 7. Contributing back

PRs are welcome. Include before/after screenshots and the output of `bash app/test.sh`. Contributions are published under the same [license](../LICENSE): noncommercial, author credit kept.

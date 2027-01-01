<p align="center"><img src="./app/Resources/Reverie.iconset/icon_256x256.png" width="96" alt="Reverie"></p>

<h1 align="center">Reverie</h1>

<p align="center"><strong>把歌词、AI 额度和消费估算放到副屏上。</strong></p>

<p align="center"><a href="./README.md">English</a> · <b>中文</b> · <a href="./README.ja.md">日本語</a></p>

<p align="center"><strong><a href="https://github.com/Rurutia-Artemis/Reverie/releases/tag/v0.4.0">下载 Mac 版</a>　·　<a href="https://github.com/DUOROUNAI/Reverie/releases/tag/windows-v0.2.1">Windows x64 版</a></strong></p>

<p align="center">macOS 14 及以上 · 通用 DMG<br>Windows 10 版本 2004 及以上 · x64 · 安装器未签名</p>

<p align="center">本仓库维护 Mac 版。Windows 版由 <a href="https://github.com/DUOROUNAI/Reverie">@DUOROUNAI</a> 独立维护。</p>

写代码写到一半，想知道这首歌叫什么，或者 Claude 的额度还要多久才重置。以前得切两次窗口，现在往旁边看一眼就够了。

**Reverie 把这些小事放到副屏上。** 显示器下面那条窄屏、音响上的小屏，或是闲置的便携屏，都可以试试。没接副屏？先在主屏上试排。

<p align="center"><img src="docs/screenshots/music.gif" width="100%" alt="Mac 版：整屏天色时钟、播放页与换歌"></p>

## 一首歌的时间

Mac 上打开网易云音乐、Apple Music、Spotify 或 QQ 音乐。空闲时，整屏时钟随时间变换天色；开始或停止播放时，时钟和音乐页自然切换。换歌时封面翻动，颜色从封面扫过歌名。歌词唱到哪一行，哪一行就放大亮起，有翻译时可以一起看。暂停、切歌都不用把播放器拉回主屏。

只想听歌，不用登录任何 AI 服务。喜欢看频谱，可以为网易云音乐或 Apple Music 开启「真实频谱」（macOS 14.2+）。

## 这块屏，自己拼

<p align="center"><img src="docs/screenshots/widgets.zh.png" width="100%" alt="专注计时、电脑状态、天气、额度重置倒计时和月历"></p>

**Mac 版 v0.2.0 新增了五种积木**：额度重置倒计时、电脑状态、天气、月历和专注计时。加上原有的播放、歌词、额度和消费等，一共 **13 种**。

试着把专注计时放在左边，旁边留给天气和下一次额度重置。在主屏的「版式工作台」里直接拖，周围的积木会让位，松手就吸附。新积木可以一键切换大、中、小，也能拖边调整。换成 16:9、4:3 或竖屏，还能按比例分别排版。

<details>
<summary>版式工作台和 16:9 效果</summary>

<p align="center"><img src="docs/screenshots/studio.zh.png" width="90%" alt="版式工作台和 16:9 效果"></p>

<p align="center"><img src="docs/screenshots/grid.zh.png" width="75%" alt="版式工作台和 16:9 效果"></p>

</details>

## 额度还剩多少？用量折合多少钱？

<p align="center"><img src="docs/screenshots/quota.zh.png" width="100%" alt="额度页：Claude、Codex 和 Antigravity 的用量与重置时间"></p>

**Usage 看额度。** Claude Code、Codex 和 Antigravity 的用量、重置时间和消耗过快提醒都在这里。也可用自己的密钥接入 DeepSeek、Kimi、OpenRouter 等 21 个可选接口。

<p align="center"><img src="docs/screenshots/cost.zh.png" width="100%" alt="消费页：按来源、模型和日期折算 API 价格"></p>

**Spend 看估算。** 把近 7 天或本月的本机会话按 API 单价折算，按模型、按天看，也能切换总环、排行和趋势。**这不是订阅账单。**

用两个账号？在「设置 → 额度与消费 → 消费账号」里，三家都能各自选「全部合并」或按账号看，也能起别名、加独立配置目录。Orca 的 Antigravity 会话也统计在内。未识别账号的记录计入合计，缺价请求只标数量，不猜金额。订阅额度不会相加。

## Windows 上，停歌后换一幅风景

<a href="https://github.com/DUOROUNAI/Reverie"><img src="https://raw.githubusercontent.com/DUOROUNAI/Reverie/33a7014955fde10dccbf72e2ddaab07fd6c8e75b/windows/showcase/clock.png" width="100%" alt="多肉奈的 Windows 版：日落壁纸上的时钟"></a>

[多肉奈（@DUOROUNAI）](https://github.com/DUOROUNAI/Reverie) 独立开发和发布 Windows 适配版。听歌时显示歌词，空闲后可以轮播壁纸和时钟，也可以停在壁纸上。Windows 版不包含本次新增的 Mac 动效。可以接入 Wallpaper Engine，按前台应用切页，还能让时钟给桌宠让个位置。

Windows 版有 **31 种积木**，其中 13 种对应 Mac 原版，18 种是 Windows 扩展。Windows 的 Spend 按本机 Token 汇总，独立账本另列。上图是 Windows 版示例，代码、[功能对照](https://github.com/DUOROUNAI/Reverie/blob/windows-preview/windows/docs/comparison.md)和[构建说明](https://github.com/DUOROUNAI/Reverie/blob/windows-preview/windows/README.md)在独立仓库。

## 安装

### Mac

**[下载 Reverie 0.4.0](https://github.com/Rurutia-Artemis/Reverie/releases/download/v0.4.0/Reverie-0.4.0.dmg)**　约 15 MB，需要 macOS 14 或更新。Apple 芯片和 Intel 都能装，Intel 真机还没试过。

1. 双击下载好的文件，在弹出的窗口里把 Reverie 拖到「应用程序」。
2. 打开「应用程序」，双击 Reverie。系统会问「“Reverie”是从互联网下载的App。确定要打开它吗？」，点「打开」。
3. 接上小屏，跟着引导走四步：选屏、放歌、AI 额度、翻页。随时能跳过，没接小屏也能先看预览。

Reverie 不在程序坞里，它的图标在屏幕右上角的菜单栏。**找不到就再打开一次 Reverie，设置会自己出来。**

装好就能用，不需要先开任何权限。系统是中文就用中文，其他语言用英文，在引导和设置的右上角切换。

#### 不对劲的时候

| 你看到的 | 怎么办 |
|---|---|
| 小屏没有变化 | 打开「系统设置 → 显示器」，看有没有这块小屏。有的话，把它的「用途」改成「扩展显示器」。没有的话，检查线和电源。有些 USB 小屏要靠专用软件传图，Mac 认不出来，Reverie 也用不了。 |
| 小屏只有时钟 | 没放歌时就是时钟。放一首歌就会变。网易云音乐、Apple Music、Spotify 和 QQ 音乐直接能用，浏览器和别的应用要在「设置 → 音乐播放」里打开。 |
| Usage 里没有额度 | 它读的是这台电脑上的 [Claude Code](https://claude.com/claude-code)、[Codex CLI](https://github.com/openai/codex) 和 Antigravity（`agy`），装好并登录才有数字。只用网页版或桌面版读不到。用不上就点「收起这一页」。 |
| Spend 一直在统计 | 第一次要把以前的记录算一遍，记录多的话要几分钟。数完才出金额；中途退出，下次接着数。 |
| 有窗口被小屏挡住了 | 点菜单栏的 Reverie 图标，选「去设置里打开自动挪窗…」。在「设置 → 屏幕与通用」打开「挪开挡在后面的窗口」，再点「去允许」，在「辅助功能」列表里打开 Reverie。以后被挡住的窗口会自动挪到主屏。不打开也能照常用。 |

#### 更新

有新版时，菜单栏会提醒你。下载新版，先从菜单栏「退出 Reverie」，再把新的拖进「应用程序」，选「替换」。设置都会保留。

#### 卸载

1. 在「设置 → 屏幕与通用」关掉「开机自动启动」。填过密钥的话，在「设置 → 账号与接口」点「清除凭证」。
2. 从菜单栏「退出 Reverie」，把「应用程序」里的 Reverie 拖进废纸篓。

想连设置和缓存一起删：在访达里按 `⇧⌘G`，分别打开下面三个位置，把名字里带 Reverie 的那一项拖进废纸篓。

- `~/Library/Application Support`
- `~/Library/Logs`
- `~/Library/Preferences`（文件名是 `com.local.reverie.plist`）

### Windows

**[Windows x64 版 · 0.2.1](https://github.com/DUOROUNAI/Reverie/releases/tag/windows-v0.2.1)**　Windows 10 版本 2004 及以上（含 Windows 11）。先安装 [.NET 9 桌面运行时 x64](https://dotnet.microsoft.com/download/dotnet/9.0)，再从发行页选择 `.exe`。安装器**尚未签名**，同页提供 SHA-256。没接屏可以先用 Reverie Simulator 的「离线示例」。[Windows 安装及使用说明](https://github.com/DUOROUNAI/Reverie#第一次使用)

以下权限、隐私和源码步骤适用于 **Mac 版**。[更新日志](CHANGELOG.md)

> [!TIP]
> 想改点什么——换个积木、改个颜色、接一个新的数据来源？让 AI 编程助手来改。看 **[用 AI 助手改造 Reverie](docs/customize-with-ai.zh-CN.md)**。

<details>
<summary><strong>Mac 权限与数据来源</strong></summary>

### 会请求的授权

- **辅助功能** — 只有你在设置里打开「挪开挡在后面的窗口」或「阻止光标移入副屏」时才会用到。新装时这两项都关着，不允许也不影响别的功能。
- **系统录音** — 仅在你手动切换到「真实频谱」模式时才触发；只监听正在播放的音乐应用（网易云音乐或 Apple Music），不录音、不存盘。歌词缺失不会自动触发录音权限。
- **登录项** — 开了开机自启才会有。要是在系统设置里把它关掉了，菜单栏会提醒。

### 数据来源与联网请求

- 正在播放的信息来自 macOS MediaRemote，经 [mediaremote-adapter](https://github.com/ungive/mediaremote-adapter) 读取。
- 歌词和高清封面按「歌名 + 歌手」向网易云公开接口取。
- 额度通过调用 `claude -p`（控制请求 `get_usage`，不发提问、不耗额度）、`codex app-server`（`account/rateLimits/read`）和 `agy usage --json` 读取。Reverie 不使用也不保存它们的令牌。为了拿 Claude 的订阅倍数，会用 `/usr/bin/security` 读 Claude Code 存在钥匙串里的凭证项，只取档位字段，里面的令牌不使用、不缓存、不写日志；档位铭牌也可以在 设置 → 账号与接口 里手选。
- 可选的额度接口用你填的密钥调各家自己的接口；密钥只存在 macOS 钥匙串，不进设置、版式或日志。
- 天气来自 [Open-Meteo](https://open-meteo.com)（CC BY 4.0），只发城市坐标（两位小数）。搜城市时把输入的城市名发给 Open-Meteo 和苹果的地名查询，不用定位。没选城市就不联网。
- 每天向 GitHub 问一次有没有新版本，只提醒，不自动下载；在 设置 → 屏幕与通用 里可以关。
- 消费由 `~/.claude/projects/**/*.jsonl`、`~/.codex/sessions/**/*.jsonl`、`~/.codex/archived_sessions/**/*.jsonl` 和 Antigravity 本机会话库（只读）算出，价格来自 [models.dev](https://models.dev)；增量缓存在 `~/Library/Application Support/Reverie/`。
- **设置 → 额度与消费 → 消费账号** 默认合并，可分别筛选三家的账号、设置本机别名，或为独立账号添加配置目录。自动纳入 Orca 的本地 Antigravity 会话库；有对应的会话和轮次元数据时，按匿名账号归属。未识别的记录仍计入合计，缺价请求只提示、不折算。不合并订阅额度。

</details>

<details>
<summary><strong>Mac 源码编译、测试与卸载</strong></summary>

### 从源码编译

需要 Xcode Command Line Tools（macOS 14.2 以上的 SDK）。

```bash
git clone https://github.com/Rurutia-Artemis/Reverie.git
cd Reverie
bash scripts/setup.sh        # 拉取并编译 mediaremote-adapter（固定到指定提交）
bash scripts/make-cert.sh    # 只做一次：自签一个「Reverie Local」代码签名证书
REVERIE_ALLOW_ADHOC=0 bash app/build.sh            # 产出 app/Reverie.app
bash app/test.sh
codesign --verify --deep --strict app/Reverie.app
```

首次从源码安装，请在上面的检查通过后再运行下面的命令。不需要开机自启就去掉 `--enable-autostart`。

```bash
bash scripts/install.sh app/Reverie.app --enable-autostart  # 首次安装：装到「应用程序」并开机自启
```

以后更新：重新编译后跑 `bash scripts/deploy.sh app/Reverie.app`，它会换上新版、检查副屏窗口，检查不过自动退回旧版。

为什么要证书：macOS 把「辅助功能」授权绑在签名身份上。签名身份稳定，重编也不用重新授权；上面的构建命令在找不到稳定签名时会停止。

新装时引导会推荐最小的那块**外接非主屏**（跳过笔记本自带屏），点「用这块屏」之前不占任何屏；以后可以在 设置 → 屏幕与通用 里改，老安装沿用原来的屏。鼠标隔栏与全局翻页快捷键 `⌥↑ / ⌥↓` 新装默认关闭，按需在设置里打开即可。

**副屏硬件提醒**：副屏需要能被 macOS 识别为标准扩展显示器，优先推荐 HDMI 或 USB-C 视频直连的小屏（如便携屏、带鱼条形屏、随航 iPad 等）；部分仅靠 USB 传图且需专用驱动的百元机箱屏可能无法直接免驱使用。

给 AI 助手：在长期目录编译，核对测试无失败、签名验证通过。安装和开启自启前先询问；账号登录和系统授权交给本人。

### 开发

```bash
bash app/test.sh                                              # 单元测试
REVERIE_FIXTURE=quota-design REVERIE_SNAPSHOT=/tmp/x.png app/Reverie.app/Contents/MacOS/Reverie   # 固定数据出图，逐字节可复现
REVERIE_SNAPSHOT=/tmp/x.png REVERIE_PAGE=cost REVERIE_SNAPSHOT_SIZE=1920x1080 app/Reverie.app/Contents/MacOS/Reverie   # 实时数据按任意分辨率出图
swift scripts/check-window.swift                              # 副屏上现在有哪些窗口
```

项目规矩在 `AGENTS.md`，模块地图在 `docs/模块地图.md`，样式规范在 `docs/design.md`；字号颜色常量在 `app/Sources/UI/Theme.swift`。

### 卸载源码装的版本

```bash
launchctl bootout "gui/$(id -u)/com.local.reverie" 2>/dev/null || true
rm -rf /Applications/Reverie.app ~/Library/LaunchAgents/com.local.reverie.plist
# 如需一并清除本机缓存、日志和偏好设置（可选）：
rm -rf ~/Library/Application\ Support/Reverie ~/Library/Logs/Reverie
defaults delete com.local.reverie 2>/dev/null || true
```

</details>

<details>
<summary><strong>安卓局域网副屏（实验性）</strong></summary>

仓库里保留了完整编写的原生安卓客户端（`android/`，Kotlin + Jetpack Compose）与 macOS 局域网 WebSocket 服务端（`app/Sources/Remote/`），通信协议与示例报文见 [docs/android/README.md](docs/android/README.md) 与 [docs/android/protocol.md](docs/android/protocol.md)。该模块尚未在真机环境完成验收，目前 macOS 端默认关闭未在设置界面开放开关，留给有安卓闲置设备或有兴趣的开发者继续完善。

</details>

## 致谢

- [mediaremote-adapter](https://github.com/ungive/mediaremote-adapter) — macOS 15.4+ 上读「正在播放」
- [CodexBar](https://github.com/steipete/CodexBar) — 命令行探测方式和价格表的参考
- 天气数据：[Open-Meteo](https://open-meteo.com)（CC BY 4.0）
- 字体：阿里妈妈方圆体（Alimama FangYuanTi VF），版权归淘宝（中国）软件有限公司，按其免费商用许可内嵌；日文假名用 M PLUS Rounded 1c（SIL Open Font License）

与 Anthropic、OpenAI、Google、网易及上面提到的各家服务均无关联；各名称是其所有者的商标。

## 许可证（源码公开 · 禁止商用）

[PolyForm Noncommercial 1.0.0](./LICENSE) © 2026 [Rurutia-Artemis](https://github.com/Rurutia-Artemis)（Source-Available，非 OSI 开源协议）

- **禁止商用。** 非商业用途可以免费使用、修改和分享。
- **必须保留作者署名。** 分享原版或改过的版本，都要带上 `LICENSE` 里 `Required Notice` 那一行（作者和项目链接）和许可证条款。

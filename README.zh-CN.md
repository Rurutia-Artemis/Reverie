<p align="center">
  <img src="./assets/readme/hero.svg" width="100%" alt="Reverie：一块闲置的小副屏，变成音乐面板和 AI 用量面板">
</p>

<p align="center"><a href="./README.md">English</a> · <b>中文</b> · <a href="./README.ja.md">日本語</a> · <a href="./windows/">Windows</a></p>

# Reverie

一个 macOS 菜单栏小程序，把一块小副屏变成「正在播放」面板和 AI 用量面板。

<p align="center"><img src="docs/screenshots/music.gif" width="100%" alt="音乐页：封面、歌名、进度、播放控制和同步歌词"></p>
<p align="center"><img src="docs/screenshots/quota.zh.png" width="100%" alt="额度页：Claude、Codex、Antigravity 的额度圆环和订阅档位"></p>
<p align="center"><img src="docs/screenshots/cost.zh.png" width="100%" alt="消费页：总环和三家各模型花费、按天柱状图"></p>

**三页**，通过菜单栏图标切换（也可在设置里开启全局快捷键 `⌥↑ / ⌥↓` 和「阻止光标移入副屏」）：

- **音乐** — 封面、歌名、同步歌词（可带翻译）、进度，上一首 / 播放 / 下一首。新装默认支持网易云音乐、Apple Music、Spotify、QQ 音乐，认哪几个由你勾。背景是封面模糊后铺开的，每首歌都换一种颜色。可选显示真实音频频谱（当前支持网易云音乐和 Apple Music，其余播放器或无歌词时自动显示动态示意波形）。
- **额度** — Claude Code、Codex、Antigravity 的额度（5 小时、每周、按模型如 Fable、Codex 余额）、订阅档位、周期进度和「用得偏快」提醒。直接问本机的 `claude`、`codex`、`agy` 命令行（自动继承网络代理环境变量）。另有 21 家额度 / 余额接口（DeepSeek、Kimi、智谱 GLM、MiniMax、OpenRouter 等）填自己的密钥就能开。
- **消费** — 本机 Claude Code、Codex、Antigravity 的用量**按 API 价格折算**要花多少钱，按模型拆开，按你的系统时区归日统计近 7 天或本月；总环、排行、趋势三种样式。（订阅用户付的是固定月费，这只是参考数，不是账单。）

主题：黑、白、奶黄、淡粉，或跟随系统。界面默认中文，可在设置右上角切换 English；全界面统一采用内嵌阿里妈妈方圆体。

## 什么尺寸的屏都行，版式自己摆

按 2304×528 的带鱼副屏设计。换成别的屏（16:9、4:3、竖屏……）时，页面排在磁吸格子上，你可以在主屏的**版式工作台**里自己摆：从积木盒拖一块进画面、拉边改大小、拖着换位置。预览就是副屏本身，按真实尺寸画。从 800×480 的小屏、1920×480 和 2560×720 的长条屏，到 480×1920 的竖条屏，都按屏幕比例铺满。

积木有 13 块：额度卡、额度重置倒计时、消费总额、消费明细、封面、音乐控制、歌词与频谱、今日速览、时钟、天气、月历、电脑状态（处理器、内存、网速、磁盘、电池）、专注计时。其中额度卡、重置倒计时、消费明细、天气、月历、电脑状态和专注计时都有大、中、小三种排法，工作台里点一下就换。

<p align="center"><img src="docs/screenshots/widgets.zh.png" width="100%" alt="用专注计时、电脑状态、天气、重置倒计时和月历拼出的一页"></p>

<p align="center"><img src="docs/screenshots/studio.zh.png" width="80%" alt="设置里的版式工作台：额度页实时预览和带缩略图的积木盒"></p>
<p align="center"><img src="docs/screenshots/grid.zh.png" width="60%" alt="16:9 屏上的额度页，淡粉主题"></p>

## 数据从哪来

<p align="center">
  <img src="./assets/readme/workflow.svg" width="100%" alt="三个本机来源对应三页：macOS 正在播放 → 音乐；claude、codex、agy 命令行和可选额度接口 → 额度；本机会话记录按 models.dev 价格折算 → 消费">
</p>

## 安装

**[下载最新安装包](https://github.com/Rurutia-Artemis/Reverie/releases/latest)**（`Reverie-*.dmg`，macOS 14 以上，Apple 芯片和 Intel 都能用）：打开后把 Reverie 拖进「应用程序」，双击就能运行。安装包经过苹果公证，不会被系统拦下。

第一次打开会检测副屏并弹出版式工作台，选一套版式就能用；还没接副屏也可以先用模拟屏看效果。开机自启在 设置 → 屏幕与通用 里开。额度和消费页要用到已登录的 [Claude Code](https://claude.com/claude-code)、[Codex CLI](https://github.com/openai/codex) 或 Antigravity（`agy`），只用音乐页就不需要。真实频谱需要 macOS 14.2 以上。

### 从源码编译

需要 Xcode Command Line Tools（macOS 14.2 以上的 SDK）。

```bash
git clone https://github.com/Rurutia-Artemis/Reverie.git
cd Reverie
bash scripts/setup.sh        # 拉取并编译 mediaremote-adapter（固定到指定提交）
bash scripts/make-cert.sh    # 只做一次：自签一个「Reverie Local」代码签名证书
bash app/build.sh            # 产出 app/Reverie.app
bash scripts/install.sh app/Reverie.app --enable-autostart  # 首次安装：装到「应用程序」并开机自启
```

以后更新：重新编译后跑 `bash scripts/deploy.sh app/Reverie.app`，它会换上新版、检查副屏窗口，检查不过自动退回旧版。

为什么要证书：macOS 把「辅助功能」授权绑在签名身份上。签名身份稳定，重编也不用重新授权；没有证书时 `build.sh` 会退回临时签名，每次编完都得重新点授权。

第一次运行会自动选最小的那块**外接非主屏**（跳过笔记本自带屏）并记住，可以在 设置 → 屏幕与通用 里改；鼠标隔栏与全局翻页快捷键 `⌥↑ / ⌥↓` 新装默认关闭，按需在设置里打开即可。

这里介绍 macOS 原版。[Windows 适配版](./windows/)有独立的中文展示页、构建说明和[两端功能对照](./windows/docs/comparison.md)，沿用原作的非商业许可。

**副屏硬件提醒**：副屏需要能被 macOS 识别为标准扩展显示器，优先推荐 HDMI 或 USB-C 视频直连的小屏（如便携屏、带鱼条形屏、随航 iPad 等）；部分仅靠 USB 传图且需专用驱动的百元机箱屏可能无法直接免驱使用。

### 卸载

用安装包装的：在 设置 → 屏幕与通用 关掉开机自启，退出 Reverie，把「应用程序」里的 Reverie 拖进废纸篓。从源码装的：

```bash
launchctl bootout "gui/$(id -u)/com.local.reverie" 2>/dev/null || true
rm -rf /Applications/Reverie.app ~/Library/LaunchAgents/com.local.reverie.plist
# 如需一并清除本机缓存、日志和偏好设置（可选）：
rm -rf ~/Library/Application\ Support/Reverie ~/Library/Logs/Reverie
defaults delete com.local.reverie 2>/dev/null || true
```

> [!TIP]
> 想改点什么——换个积木、改个颜色、接一个新的数据来源？让 AI 编程助手来改。看 **[用 AI 助手改造 Reverie](docs/customize-with-ai.zh-CN.md)**。

## 安卓局域网副屏（实验性 · 社区可继续开发）

仓库里保留了完整编写的原生安卓客户端（`android/`，Kotlin + Jetpack Compose）与 macOS 局域网 WebSocket 服务端（`app/Sources/Remote/`），通信协议与示例报文见 [docs/android/README.md](docs/android/README.md) 与 [docs/android/protocol.md](docs/android/protocol.md)。该模块尚未在真机环境完成验收，目前 macOS 端默认关闭未在设置界面开放开关，留给有安卓闲置设备或有兴趣的开发者继续完善。

## 会请求的授权

- **辅助功能** — 用于把落到副屏的其它窗口挪回主屏，以及（开启鼠标隔栏时）防止光标进入副屏。
- **系统录音** — 仅在你手动切换到「真实频谱」模式时才触发；只监听正在播放的音乐应用（网易云音乐或 Apple Music），不录音、不存盘。歌词模式或无歌词时绝不触发。
- **登录项** — 开了开机自启才会有。要是在系统设置里把它关掉了，菜单栏会提醒。

## 隐私

全部在本机运行。

- 正在播放的信息来自 macOS MediaRemote，经 [mediaremote-adapter](https://github.com/ungive/mediaremote-adapter) 读取。
- 歌词和高清封面按「歌名 + 歌手」向网易云公开接口取。
- 额度靠起 `claude -p`（控制请求 `get_usage`，不发提问、不耗额度）、`codex app-server`（`account/rateLimits/read`）和 `agy usage --json` 读取。Reverie 不使用也不保存它们的令牌。为了拿 Claude 的订阅倍数，会用 `/usr/bin/security` 读 Claude Code 存在钥匙串里的凭证项，只取档位字段，里面的令牌不使用、不缓存、不写日志；档位铭牌也可以在 设置 → 账号 里手选。
- 可选的额度接口用你填的密钥调各家自己的接口；密钥只存在 macOS 钥匙串，不进设置、版式或日志。
- 天气来自 [Open-Meteo](https://open-meteo.com)（CC BY 4.0），只发城市坐标（两位小数）。搜城市时把输入的城市名发给 Open-Meteo 和苹果的地名查询，不用定位。没选城市就不联网。
- 每天向 GitHub 问一次有没有新版本，只提醒，不自动下载；在 设置 → 屏幕与通用 里可以关。
- 消费由 `~/.claude/projects/**/*.jsonl`、`~/.codex/sessions/**/*.jsonl`、`~/.codex/archived_sessions/**/*.jsonl` 和 Antigravity 本机会话库（只读）算出，价格来自 [models.dev](https://models.dev)；增量缓存在 `~/Library/Application Support/Reverie/`。
- **设置 → 额度与消费 → 消费账号** 默认合并，可分别筛选三家的账号、设置本机别名，或为独立账号添加配置目录。自动纳入 Orca 的本地 Antigravity 会话库；有对应的会话和轮次元数据时，按匿名账号归属。未识别的记录仍计入合计，缺价请求只提示、不折算。不合并订阅额度。

## 开发

```bash
bash app/test.sh                                              # 单元测试
REVERIE_FIXTURE=quota-design REVERIE_SNAPSHOT=/tmp/x.png app/Reverie.app/Contents/MacOS/Reverie   # 固定数据出图，逐字节可复现
REVERIE_SNAPSHOT=/tmp/x.png REVERIE_PAGE=cost REVERIE_SNAPSHOT_SIZE=1920x1080 app/Reverie.app/Contents/MacOS/Reverie   # 实时数据按任意分辨率出图
swift scripts/check-window.swift                              # 副屏上现在有哪些窗口
```

项目规矩在 `AGENTS.md`，模块地图在 `docs/模块地图.md`，样式规范在 `docs/design.md`；字号颜色常量在 `app/Sources/UI/Theme.swift`。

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

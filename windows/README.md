<p align="center"><img src="../app/Resources/ReverieIcon1024.png" width="82" alt=""></p>
<h1 align="center">Reverie for Windows</h1>
<p align="center">给桌上的第二块屏幕，留一片海。</p>
<p align="center"><a href="../README.zh-CN.md">macOS 原版</a> · <a href="#先用模拟器体验">模拟器</a> · <a href="docs/comparison.md">两端功能对照</a> · <a href="docs/port.md">设计与验证</a> · <a href="distribution/README.md">安装与回退</a></p>

![原作日落图案在 1920 × 462 音响屏上的铺展](showcase/sunset.png)

Windows 预览版依据 Rurutia-Artemis 的 [Reverie v0.2.0](https://github.com/Rurutia-Artemis/Reverie/tree/v0.2.0) 适配，由 [@DUOROUNAI](https://github.com/DUOROUNAI) 维护。可从[适配者的仓库下载 Windows x64 预览版](https://github.com/DUOROUNAI/Reverie/releases/tag/windows-v0.2.0-preview.2)，并查看[安装与回退说明](distribution/README.md)。安装包尚未签名。下载完整仓库后双击 [showcase/index.html](showcase/index.html) 即可离线切换主题、查看原版对照。

## 听歌、看时间，或只留壁纸

![音乐页的封面、进度和歌词](showcase/music.png)

播歌时可以自动切到音乐页，暂停后保留上次的歌曲。选一张本地壁纸或 Wallpaper Engine 项目，自由安排时钟和轮播。普通桌搭无需登录，也可以完全关闭用量和桌宠功能。

歌词、翻译和真实频谱来自 macOS 原作。默认显示滚动歌词，纯音乐只有提示语时改为示意律动，不自动采集音频。在「设置 → 音乐播放 → 右侧区域」选择「真实频谱」后，Windows 分析默认输出设备上的混合声音，可能包含其他应用。音频不写入文件，不使用麦克风。

工作台共收录 **31 种积木**。其中 13 种对应 macOS v0.2.0 原作，Windows 另有 18 种扩展。可在[逐项对照表和源码入口](docs/comparison.md)查看各项移植情况、用量口径和平台权限差异。

## 把常看的内容放在一起

![电脑状态、天气、重置倒计时、专注和月历](showcase/desk-night.png)

在版式工作台拖入积木，调整位置和尺寸。电脑状态显示 Windows 本机的处理器、内存、网络和磁盘数据。天气按选定城市查询。专注计时支持独立开始、暂停和重置。所有展示图均为示例。

Spend 页按 Claude、GPT 和 Gemini 分组，汇总本机能读取的 Token，包含输入、输出和缓存读写。可切换近 7 天与本月，查看总环、排行或趋势。K、M、B 分别代表千、百万、十亿。订阅用量不折算金额，DeepSeek 总账和桌宠账本独立显示。

## 先用模拟器体验

适用于 Windows 10 2004 及以上的 x64 设备。用 [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) 在完整仓库根目录打开 PowerShell。构建需要同一仓库里的 `app/Resources/Fonts`。

```powershell
Set-Location windows
dotnet restore ReverieWin/ReverieWin.csproj
dotnet build ReverieWin/ReverieWin.csproj --no-restore -c Release -o _shots/local
dotnet .\_shots\local\ReverieWin.dll --desktop --simulator
```

- **离线示例**适合先看界面，不需要音响屏或账号。
- **跟随本机**使用 `--desktop --simulator-live`。可读取已保存的页面和已启用的服务。播放控件会操作实际播放器。Wallpaper Engine 场景在模拟器中显示封面。
- **连接副屏**时先在 Windows 选择扩展显示，退出其他正在运行的 Reverie 实例，再用 `--desktop` 启动。首次引导选好屏幕、内容和轮播，之后从托盘打开设置。

更多操作见[模拟器指南](docs/preview-20261226.md)和[桌宠信号说明](docs/presence.md)。显示器色温、触控、第三方播放器和动态场景仍需在目标设备验收。更新提醒按需启用，仅提示 [Windows 仓库](https://github.com/DUOROUNAI/Reverie/releases)的正式版，不自动下载安装。预览版请在发行页手动查看。

## 原作与许可

沿用仓库的 [PolyForm Noncommercial 1.0.0 非商业许可](../LICENSE)。保留原作者声明及[依赖许可](distribution/README.md)。

Required Notice: Copyright (c) 2026 Rurutia-Artemis (https://github.com/Rurutia-Artemis/Reverie)

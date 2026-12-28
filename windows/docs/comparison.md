# Reverie 原作和 Windows 版有什么不同

<!-- app/Sources Swift SHA-256 (LF): c6f8f5b3606a654336a0767a63533bb7b5dfddf614e3ecc762f387b3b60f4954 -->

[Windows 首页](../../README.md) · [原作中文说明](../../README.zh-CN.md) · [设计同步和画面对照](port.md) · [安装与回退](../distribution/README.md)

对照基准是 [macOS v0.2.0 · de4ff85](https://github.com/Rurutia-Artemis/Reverie/tree/de4ff855f2bf65e2a989e1e8b838e75484998874) 与 Windows 0.2.1 适配源码。本文描述两端仓库里的功能，已安装的旧预览包可能不同。原作由 Rurutia-Artemis 开发，Windows 适配由 DUOROUNAI 维护。

## 先看最常用的区别

| 你关心的功能 | macOS 原作 | Windows 适配 |
| --- | --- | --- |
| 壁纸与轮播 | 音乐页使用封面铺底，空闲时可显示时钟或切换到额度页 | Windows 新增 Wallpaper Engine、本地图片与视频、可拖动的壁纸时钟和自定义轮播，可按前台应用切页或调暗 |
| 桌宠与独立账本 | 原作有用量和费用页 | Windows 另设 Coopanion 桌宠页和 DeepSeek 独立账本。可让时钟临时避让桌宠 |
| 测试方式 | 工作台有布局预览 | 可直接在副屏测试，壁纸可试放 30 秒。Windows 还提供主屏模拟器，可看离线示例或跟随本机。「跟随本机」会控制真实播放器 |
| 音乐页 | 已有播放控制、进度显示、封面、滚动歌词、翻译和真实频谱 | 沿用原作。针对网易云增加进度拖动与定位确认，并可尝试唤起启用的播放器 |
| 真实频谱 | 使用支持的播放进程音频 | 显式选择时分析默认播放设备的输出混音，可能包含其他应用声音。普通无词律动不会自动开启采集 |
| Usage | 按 Claude、Codex、Antigravity 等来源展示额度 | 主要按 Claude、GPT、Gemini 展示。额度来源与具体模型不是一一对应关系 |
| Spend | 按本机用量和 API 单价估算美元 | 同样的总环、分栏、排行和趋势，使用本机记录的 Token。独立账本仍按各自原始口径 |
| 版式 | 13 种积木、四种画布比例、主屏拖放编辑 | 共 31 种积木，含 13 种原作对应类型和 18 种 Windows 扩展。部分单块设置不同 |
| 画面 | SwiftUI、原作字体、主题与动效 | 复用图标、字体资源和部分 Swift 设计数值，WPF 负责实际绘制。另有四种质感与副屏校色 |

**待机时会发生什么？**　原作音乐页已有[待机时钟](../../app/Sources/UI/MusicPage.swift#L70-L83)。开启[空闲时显示额度](../../app/Sources/App/AppDelegate.swift#L334-L347)后，原作能从音乐页切到额度页，恢复播放时自动切回。Windows 版把[动态壁纸](../ReverieWin/MainWindow.Ambient.cs)作为可选页面加入轮播，可以只放壁纸或在上面叠加时钟。音乐页可保留暂停的曲目。

**怎样看下面的对照**　“复用”指同一份资源或从原作声明提取的数值。“移植”指沿用功能和交互，用 Windows 接口实现。“差异”含主动调整和仍待补齐的部分。“新增”只指这次对照的原作版本中没有同等入口。源码有对应关系不代表所有设备或播放器均已验收。

## 原作 13 种积木逐项对照

与原作 [WidgetKind](../../app/Sources/UI/BoardModel.swift) 逐个核对，Windows 类型见 [BoardModel.cs](../ReverieWin/Services/BoardModel.cs)。三档指工作台提供大、中、小版式，其他积木仍可在允许范围内拉伸。具体布局由画布、剩余网格和内容决定。

| 类型 | 积木 | 三档 | Windows 对应逻辑和差异 |
| --- | --- | --- | --- |
| `statusOverview` | 今日速览 | — | [MainWindow.Board2](../ReverieWin/MainWindow.Board2.cs) 汇集当天数据。先确认数据口径，勿把独立账本和订阅 Token 相加 |
| `clock` | 时钟 | — | [MainWindow.Board2](../ReverieWin/MainWindow.Board2.cs) 显示本地时间。可拖动的壁纸时钟是另一入口 |
| `quotaProvider` | 额度卡 | 有 | [QuotaCore](../ReverieWin/Services/QuotaCore.cs) 解析来源，[QuotaSweep](../ReverieWin/QuotaSweep.cs) 负责额度动画。名称和共享额度归组有调整 |
| `resetCountdown` | 额度重置倒计时 | 有 | [MainWindow.DeskTiles](../ReverieWin/MainWindow.DeskTiles.cs) 按可用的重置时间显示 |
| `costOverview` | 消费总额 | — | [SpendSummary](../ReverieWin/Services/SpendSummary.cs) 汇总本机 Token，沿用总环 |
| `costDetail` | 消费明细 | 有 | [MainWindow.Board2](../ReverieWin/MainWindow.Board2.cs) 展示模型分栏、排行或趋势，计量单位改为 Token |
| `musicCover` | 专辑封面 | — | [AlbumArt](../ReverieWin/Services/AlbumArt.cs) 负责搜索与缓存，保留贴边、留边和背景染色 |
| `musicControls` | 音乐控制 | — | [MainWindow.MusicCommands](../ReverieWin/MainWindow.MusicCommands.cs) 路由播放请求。播放器支持的进度与控制能力不同 |
| `musicLyrics` | 歌词与频谱 | — | [MainWindow.Motion](../ReverieWin/MainWindow.Motion.cs) 处理歌词切换与节拍条。单块配置与全局频谱开关的区别见下表 |
| `systemStatus` | 电脑状态 | 有 | [MachinePulse](../ReverieWin/Services/MachinePulse.cs) 使用本机 Windows 指标。处理器口径、磁盘与电池显示不能直接套用 Mac 结果 |
| `weather` | 天气 | 有 | [DayPlan](../ReverieWin/Services/DayPlan.cs) 按城市查询 Open-Meteo。需网络，离线测试只覆盖样例 |
| `monthCalendar` | 月历 | 有 | [MainWindow.DeskTiles](../ReverieWin/MainWindow.DeskTiles.cs) 按本地日期绘制月历，与日常日期工具区分 |
| `focusTimer` | 专注计时 | 有 | [MainWindow.DeskTiles](../ReverieWin/MainWindow.DeskTiles.cs) 支持独立计时和操作，需在实际尺寸核对点击区 |

## 音乐和音频权限

两端在有足够空间时最多画 44 根律动条，按积木宽度缩减到最少 9 根，间距 9 个设计单位。真实频谱都使用 2048 点 FFT，分析约 40 Hz 至 14 kHz，随采样率限制上界。两端采集的声音范围有区别。没有采样值时使用按时间变化的示意波形，暂停后压低。

| 原作源码 | Windows 对应 | 差异与边界 |
| --- | --- | --- |
| [NowPlayingStore](../../app/Sources/Music/NowPlayingStore.swift) · [PlaybackReducer](../../app/Sources/Music/PlaybackReducer.swift) · [SourceFiltering](../../app/Sources/Music/SourceFiltering.swift) | [SmtcService](../ReverieWin/Services/SmtcService.cs) · [MainWindow.xaml](../ReverieWin/MainWindow.xaml.cs) | **移植**　按允许来源接入系统媒体会话。支持范围受播放器向 Windows 提供的曲目、播放状态与时间线影响 |
| [Controls](../../app/Sources/Music/Controls.swift) · [NeteaseService](../../app/Sources/Music/NeteaseService.swift) | [NeteaseRail](../ReverieWin/Services/NeteaseRail.cs) · [NeteaseProgress](../ReverieWin/Services/NeteaseProgress.cs) · [SeekPreview](../ReverieWin/Services/SeekPreview.cs) · [MusicLauncher](../ReverieWin/Services/MusicLauncher.cs) | **差异**　原作已有播放、暂停、切歌和[进度显示](../../app/Sources/UI/Components.swift#L351-L379)。Windows 针对网易云支持后台拖动，先校验进度条，松手后等播放器确认。无法确定位置时不发送点击 |
| [CoverBackdrop](../../app/Sources/Music/CoverBackdrop.swift) · [MusicPage](../../app/Sources/UI/MusicPage.swift) | [AlbumArt](../ReverieWin/Services/AlbumArt.cs) · [MainWindow.Ambient](../ReverieWin/MainWindow.Ambient.cs) | **移植与扩展**　封面、控制区、渐变和专辑色来自原作思路，Windows 有额外壁纸背景和无染色选择 |
| [Lyrics](../../app/Sources/Music/Lyrics.swift) · [BoardPageView](../../app/Sources/UI/BoardPageView.swift) | [LyricsService](../ReverieWin/Services/LyricsService.cs) · [MainWindow.Board](../ReverieWin/MainWindow.Board.cs) · [MainWindow.Board2](../ReverieWin/MainWindow.Board2.cs) | **移植与修正**　过滤署名并按时间配对翻译。加载中留空。去掉署名后若只剩“纯音乐，请欣赏”这类完整提示，按无歌词处理。保留混合文本和真实短句 |
| [AudioSpectrum](../../app/Sources/Music/AudioSpectrum.swift) · [AppDelegate](../../app/Sources/App/AppDelegate.swift) | [AudioSpectrum](../ReverieWin/Services/AudioSpectrum.cs) · [MainWindow.xaml](../ReverieWin/MainWindow.xaml.cs) | **差异**　真实频谱原作已有。原作可以按播放进程采样，Windows 采用 WASAPI 默认输出回环，其他应用声音也可能参与。此路径不使用麦克风，不保存音频文件 |
| [BoardWidgetInspector](../../app/Sources/Settings/BoardWidgetInspector.swift) | [SettingsStudio](../ReverieWin/SettingsStudio.cs) · [BoardModel](../ReverieWin/Services/BoardModel.cs) | **部分移植**　原作有跟随全局、单独歌词、单独频谱的积木选项。Windows 渲染识别这三种配置，但工作台未提供等价的单块切换入口。实际采集由全局选项控制 |

在 Windows 的「设置 → 音乐播放 → 右侧区域」选择「滚动歌词」时，跟随全局的积木会在确认没有歌词后显示示意律动。想让每首歌都显示真实频谱，选择「真实频谱」。只有检测到允许的播放器正在播放并需要音乐内容时才会尝试采集。没有真实数据时仍可能看到示意律动，条形在动不能证明采集成功。

## 工作台、主题和五种日常积木

| 原作源码 | Windows 对应 | 差异与边界 |
| --- | --- | --- |
| [Theme](../../app/Sources/UI/Theme.swift) · [Components](../../app/Sources/UI/Components.swift) · [BoardModel](../../app/Sources/UI/BoardModel.swift) | [MacUI.g](../ReverieWin/Services/MacUI.g.cs) · [Palette](../ReverieWin/Services/Palette.cs) · [BoardModel](../ReverieWin/Services/BoardModel.cs) | **复用**　[同步脚本](../distribution/sync-design.mjs)提取主题、网格断点和环的部分几何。画布支持长横、横、方、竖四个比例档 |
| [RootView](../../app/Sources/UI/RootView.swift) · [BoardPageView](../../app/Sources/UI/BoardPageView.swift) · [BoardDataWidgets](../../app/Sources/UI/BoardDataWidgets.swift) | [MainWindow.Board](../ReverieWin/MainWindow.Board.cs) · [MainWindow.Board2](../ReverieWin/MainWindow.Board2.cs) · [WindowsPages](../ReverieWin/Services/WindowsPages.cs) | **移植**　保留分页与混搭。原作三类主页面之外，Windows 可加入其他账本或壁纸。页面实体用 WPF 构造 |
| [BoardDeskWidgets](../../app/Sources/UI/BoardDeskWidgets.swift) · [SystemMonitor](../../app/Sources/Desk/SystemMonitor.swift) | [MainWindow.DeskTiles](../ReverieWin/MainWindow.DeskTiles.cs) · [MachinePulse](../ReverieWin/Services/MachinePulse.cs) | **复用与移植**　提取 DeskFit 分档、留白和部分尺寸。性能计数、系统盘、网速和电源信息来自 Windows，硬件缺少数据时不能假设为零 |
| [Weather](../../app/Sources/Desk/Weather.swift) · [FocusTimer](../../app/Sources/Desk/FocusTimer.swift) | [DayPlan](../ReverieWin/Services/DayPlan.cs) · [MainWindow.Daily](../ReverieWin/MainWindow.Daily.cs) · [MainWindow.DeskTiles](../ReverieWin/MainWindow.DeskTiles.cs) | **移植**　天气、月历、重置倒计时和专注使用 Windows 的配置与刷新逻辑。城市搜索、时区、休眠后的计时需实测 |
| [BoardStudioView](../../app/Sources/Settings/BoardStudioView.swift) · [StudioDraftModel](../../app/Sources/Settings/StudioDraftModel.swift) · [StudioStage](../../app/Sources/Settings/StudioStage.swift) · [StudioWidgetBox](../../app/Sources/Settings/StudioWidgetBox.swift) | [SettingsStudio](../ReverieWin/SettingsStudio.cs) · [SettingsStudio.Gestures](../ReverieWin/SettingsStudio.Gestures.cs) · [SettingsStudio.Placement](../ReverieWin/SettingsStudio.Placement.cs) · [MainWindow.Draft](../ReverieWin/MainWindow.Draft.cs) | **移植**　主屏拖放、磁吸、调整大小、三档卡片和草稿操作。不同 DPI 下需单独验证边缘命中、触控、应用与撤销 |
| [Motion](../../app/Sources/UI/Motion.swift) · [ViewModels](../../app/Sources/UI/ViewModels.swift) | [MainWindow.Motion](../ReverieWin/MainWindow.Motion.cs) · [MainWindow.MotionChecks](../ReverieWin/MainWindow.MotionChecks.cs) | **移植**　歌词换句、交叉淡化和数值动画使用 WPF 时钟与调度。离线校准可查更新时机，不能据此宣称逐帧完全一样 |
| [Typography](../../app/Sources/UI/Typography.swift) · [原作字体与图标](../../app/Resources/) | [MainWindow.Typography](../ReverieWin/MainWindow.Typography.cs) · [LiveFonts](../ReverieWin/Services/LiveFonts.cs) · [资源引用](../ReverieWin/ReverieWin.csproj) | **复用与差异**　图标资源同步，Rounded M+ 1c 直接嵌入。原作方圆体可变字库在 WPF 加载测试出现格式错误，保留系统和本机字体回退 |
| [SettingsDesignKit](../../app/Sources/Settings/SettingsDesignKit.swift) · [SettingsPanes](../../app/Sources/Settings/SettingsPanes.swift) · [SettingsWindow](../../app/Sources/Settings/SettingsWindow.swift) · [L10n](../../app/Sources/Settings/L10n.swift) | [SettingsKit](../ReverieWin/SettingsKit.cs) · [SettingsPanes](../ReverieWin/SettingsPanes.cs) · [SettingsWindow.xaml](../ReverieWin/SettingsWindow.xaml.cs) · [ThemedFrame](../ReverieWin/ThemedFrame.cs) | **移植与扩展**　中英界面、主题、原作日落引导。窗口控件按 Windows 操作，标题栏跟随主题，增加淡粉月色与材质预览 |

## 额度、用量与账号

| 原作源码 | Windows 对应 | 差异与边界 |
| --- | --- | --- |
| [QuotaLayout](../../app/Sources/Quota/QuotaLayout.swift) · [QuotaPage](../../app/Sources/UI/QuotaPage.swift) | [MacUI.g](../ReverieWin/Services/MacUI.g.cs) · [QuotaSweep](../ReverieWin/QuotaSweep.cs) · [MainWindow.Board2](../ReverieWin/MainWindow.Board2.cs) | **复用与移植**　提取环直径、线宽、间隔等。Windows 重新绘制并适应网格，显示已用或剩余 |
| [UsageProbe](../../app/Sources/Quota/UsageProbe.swift) · [QuotaSnapshot](../../app/Sources/Quota/QuotaSnapshot.swift) · [QuotaRefreshState](../../app/Sources/Quota/QuotaRefreshState.swift) · [QuotaStore](../../app/Sources/Quota/QuotaStore.swift) | [UsageProbe](../ReverieWin/Services/UsageProbe.cs) · [QuotaCore](../ReverieWin/Services/QuotaCore.cs) · [QuotaStore](../ReverieWin/Services/QuotaStore.cs) · [SharedQuotaChecks](../ReverieWin/SharedQuotaChecks.cs) | **移植与扩展**　查询本机可用来源，处理超时和历史读数。共享额度按来源识别。外部服务显示的组合配额不等于单个模型的独立额度 |
| [ExtraProviders](../../app/Sources/Quota/ExtraProviders.swift) · [ExtraProviderFetchers](../../app/Sources/Quota/ExtraProviderFetchers.swift) · [ProviderKeys](../../app/Sources/Settings/ProviderKeys.swift) · [SettingsAccounts](../../app/Sources/Settings/SettingsAccounts.swift) | [ExtraFetcher](../ReverieWin/Services/ExtraFetcher.cs) · [ExtraParse](../ReverieWin/Services/ExtraParse.cs) · [AppSettings](../ReverieWin/Services/AppSettings.cs) · [SettingsPanes](../ReverieWin/SettingsPanes.cs) | **平台差异**　额外服务按本机配置启用，macOS 钥匙串对应 Windows 当前用户的 DPAPI 凭证保护。未逐家进行联网验收 |
| [CostPage](../../app/Sources/UI/CostPage.swift) · [CostLayouts](../../app/Sources/UI/CostLayouts.swift) · [CostLayoutsRankTrend](../../app/Sources/UI/CostLayoutsRankTrend.swift) | [SpendSummary](../ReverieWin/Services/SpendSummary.cs) · [MainWindow.Board2](../ReverieWin/MainWindow.Board2.cs) · [MacUI.g](../ReverieWin/Services/MacUI.g.cs) | **复用布局，变更口径**　总环、三栏、排行和趋势使用 7 天或本月。Windows 以本机 Token 展示输入、输出与缓存读写，金额与 Token 不能横向比较 |
| [CostStore](../../app/Sources/Cost/CostStore.swift) · [CostModel](../../app/Sources/Cost/CostModel.swift) · [CostDedup](../../app/Sources/Cost/CostDedup.swift) · [JSONLReader](../../app/Sources/Cost/JSONLReader.swift) | [CostScanner](../ReverieWin/Services/CostScanner.cs) · [CostSnapshots](../ReverieWin/Services/CostSnapshots.cs) · [UsageService](../ReverieWin/Services/UsageService.cs) | **移植**　Windows 按本机可读记录扫描、去重、缓存和归日，按模型家族汇总。更换设备、未产生记录或日志不完整均影响统计 |
| [AntigravityReader](../../app/Sources/Cost/AntigravityReader.swift) · [ProtoWire](../../app/Sources/Cost/ProtoWire.swift) · [PricingCatalog](../../app/Sources/Cost/PricingCatalog.swift) | [CostScanner](../ReverieWin/Services/CostScanner.cs) · [CostSnapshotChecks](../ReverieWin/Services/CostSnapshotChecks.cs) | **差异**　保留本地记录解析。无价格的模型也可计入 Token。旧估算逻辑的存在不表示 Spend 显示了实际扣款 |
| [OrcaAccountIndex](../../app/Sources/Cost/OrcaAccountIndex.swift) · [SpendAccounts](../../app/Sources/Cost/SpendAccounts.swift) · [CostAccountSettings](../../app/Sources/Settings/CostAccountSettings.swift) · [SpendFolders](../../app/Sources/Settings/SpendFolders.swift) | [UsageService](../ReverieWin/Services/UsageService.cs) · [SettingsPanes](../ReverieWin/SettingsPanes.cs) | **未对齐**　原作有 Orca 账号归属和额外配置目录管理。本版未找到等价的完整管理流程。独立 DeepSeek 或桌宠账本不能代替它 |

## 屏幕、系统、远程和发布

| 原作源码 | Windows 对应 | 差异与边界 |
| --- | --- | --- |
| [ScreenModel](../../app/Sources/Screen/ScreenModel.swift) · [SubscreenPanel](../../app/Sources/Screen/SubscreenPanel.swift) | [ScreenLocator](../ReverieWin/Services/ScreenLocator.cs) · [MainWindow.xaml](../ReverieWin/MainWindow.xaml.cs) | **移植**　以目标设备与物理像素定位。断开或主动交还时隐藏。仍在目标副屏但暂时未贴合时保留画面并重试 |
| [WindowEvictor](../../app/Sources/Screen/WindowEvictor.swift) · [EvictGeometry](../../app/Sources/Screen/EvictGeometry.swift) · [CursorFence](../../app/Sources/Screen/CursorFence.swift) · [FenceGeometry](../../app/Sources/Screen/FenceGeometry.swift) | [WindowEvictor](../ReverieWin/Services/WindowEvictor.cs) · [WindowEvictor.Edge](../ReverieWin/Services/WindowEvictor.Edge.cs) · [CursorFence](../ReverieWin/Services/CursorFence.cs) · [FenceGeometry](../ReverieWin/Services/FenceGeometry.cs) | **移植与扩展**　普通窗口避让和光标锁独立。Windows 放行桌宠，外部窗口依赖系统通知，快速拖动可能短暂越界 |
| [DockEdgeGuard](../../app/Sources/Screen/DockEdgeGuard.swift) · [SystemGlue](../../app/Sources/App/SystemGlue.swift) | [MainWindow.xaml](../ReverieWin/MainWindow.xaml.cs) · [App.xaml](../ReverieWin/App.xaml.cs) | **平台专属**　Mac 程序坞保护不直接适用。Windows 使用任务栏托盘、窗口消息与 Ctrl+Alt+PgUp/PgDn 翻页 |
| [ReverieApp](../../app/Sources/App/ReverieApp.swift) · [Config](../../app/Sources/App/Config.swift) · [SettingsStore](../../app/Sources/Settings/SettingsStore.swift) · [SettingsBackend](../../app/Sources/Settings/SettingsBackend.swift) | [App.xaml](../ReverieWin/App.xaml.cs) · [AppSettings](../ReverieWin/Services/AppSettings.cs) · [AmbientSetup](../ReverieWin/AmbientSetup.cs) | **移植**　启动、设置持久化和首次引导按 Windows 实现。两端配置文件不能直接互换，初次设置之后可从托盘再次调整 |
| [BoundedProcess](../../app/Sources/App/BoundedProcess.swift) · [MemoryWatch](../../app/Sources/App/MemoryWatch.swift) · [ReverieLog](../../app/Sources/App/ReverieLog.swift) | [UsageProbe](../ReverieWin/Services/UsageProbe.cs) · [MainWindow.xaml](../ReverieWin/MainWindow.xaml.cs) | **部分移植**　Windows 有外部查询和可选面板诊断。未确认提供与原作相同的内存阈值告警、受管重启和日志体系 |
| [UpdateChecker](../../app/Sources/App/UpdateChecker.swift) · [macOS 打包脚本](../../scripts/package-dmg.sh) | [WindowsUpdates](../ReverieWin/Services/WindowsUpdates.cs) · [安装器](../distribution/Setup.cs) · [构建说明](../distribution/README.md) | **平台差异**　Windows 预览版需要 x64 .NET 9 桌面运行时。开启检查后，仅提示 [Windows 仓库](https://github.com/DUOROUNAI/Reverie/releases)的正式版，不自动下载或安装。预览版需手动查看 |
| [RemoteProtocol](../../app/Sources/Remote/RemoteProtocol.swift) · [RemoteServer](../../app/Sources/Remote/RemoteServer.swift) · [RemoteStateBridge](../../app/Sources/Remote/RemoteStateBridge.swift) | [RemoteProtocol](../ReverieWin/Services/RemoteProtocol.cs) · [RemoteServer](../ReverieWin/Services/RemoteServer.cs) · [RemoteStateBridge](../ReverieWin/Services/RemoteStateBridge.cs) · [MainWindow.Remote](../ReverieWin/MainWindow.Remote.cs) | **实验性**　有 v1 协议、配对与状态桥接代码。Android 客户端发现、完整配对、控制与断线重连尚未作跨设备验收 |
| [Fixtures](../../app/Sources/Fixtures/Fixtures.swift) · [原作测试](../../app/Tests/) | [Windows 校准入口](../tests/Calibration/Calibration.cs) · [画面对照](../tests/Calibration/CompareWidgets.ps1) | **验证方式不同**　原作逻辑测试与 Windows 离线套件不能直接按用例数换算。画面对照只量指定的 17 个位置 |

## Windows 额外提供

按积木类型计，Windows 的 18 种扩展包括独立账本 6 种、桌宠 5 种、日常工具 6 种和动态壁纸 1 种。同一积木的尺寸、主题和多个实例只计一次。工作台「日常」分类中的 10 种包含 4 种原作对应积木和 6 种 Windows 工具。

| 功能 | 入口与限制 | 实现 |
| --- | --- | --- |
| 壁纸与轮播 | 首次设置或「壁纸与轮播」。支持内置、本地、引擎、时钟位置和场景静音。工坊搜索与公开收藏需要网络。部分引擎场景在预览时只显示封面 | [AmbientSetup](../ReverieWin/AmbientSetup.cs) · [AmbientClock](../ReverieWin/AmbientClock.cs) · [WorkshopPicker](../ReverieWin/WorkshopPicker.cs) · [WallpaperEngine](../ReverieWin/Services/WallpaperEngine.cs) · [WallpaperLibrary](../ReverieWin/Services/WallpaperLibrary.cs) |
| 外观和校色 | 设置页与副屏共用材质，可调透明度，按副屏保存冷暖和色调。校正范围限于应用支持的画面，不改变硬件白点 | [BackdropFinish](../ReverieWin/BackdropFinish.cs) · [SettingsStudio.Transparency](../ReverieWin/SettingsStudio.Transparency.cs) · [MainWindow.PanelTone](../ReverieWin/MainWindow.PanelTone.cs) |
| 独立账本与桌宠 | 可选接入 DeepSeek 和 Coopanion。识别到有效记录才展示，普通音乐、壁纸和时钟无需 AI 账号 | [MainWindow.Dsh](../ReverieWin/MainWindow.Dsh.cs) · [PetDiscovery](../ReverieWin/Services/PetDiscovery.cs) · [PetPresence](../ReverieWin/Services/PetPresence.cs) |
| 主屏模拟器 | 离线样例或跟随本机。试排与正式应用分开。跟随本机时播放器按钮会控制实际应用 | [MainWindow.Simulator](../ReverieWin/MainWindow.Simulator.cs) · [MainWindow.LiveSimulator](../ReverieWin/MainWindow.LiveSimulator.cs) · [使用说明](preview-20261226.md) |

## 上游更新后怎样复查

在完整仓库的 `windows/` 下运行 `node distribution/check-comparison.mjs` 和 `node distribution/sync-design.mjs --check`。第一项对照 Swift 源码摘要、文件清单、链接、版本和积木类型，第二项检查实际提取的设计输入与资源。两者都不能证明业务逻辑相同。

上游修改现有文件也需要审阅。以本文基准为起点，在原作仓库根目录用 `git diff --stat de4ff85 -- app/Sources app/Resources` 定位变化。按上表检查对应 Windows 代码，补上行为差异、测试和新基准。核对完成后再把脚本报告的新摘要记入本文顶部注释，并同步展示与发布说明。离线、视觉及实机检查见[验证说明](port.md)。

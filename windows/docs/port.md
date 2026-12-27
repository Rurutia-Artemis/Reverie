# Windows 适配对照

[两端功能、来源和未对齐项](comparison.md) · [Windows 首页](../README.md)

基准为 [Rurutia-Artemis/Reverie 的 de4ff85](https://github.com/Rurutia-Artemis/Reverie/tree/de4ff855f2bf65e2a989e1e8b838e75484998874)，`app/VERSION` 为 0.2.0。Windows 预览版为 0.2.0-preview.2。原作的界面定义优先。Windows 自有功能保留独立入口。

## 从原作取哪些内容

| 原作文件 | Windows 使用方式 |
| --- | --- |
| [Theme.swift](../../app/Sources/UI/Theme.swift) | 读取四个主题的色值、字号和渐变色。夜间自定义字色仍由用户设置决定。 |
| [BoardModel.swift](../../app/Sources/UI/BoardModel.swift) | 按画面比例选画布，读取四档网格、边距和间距。长竖屏沿用原作 0.2 的比例下限。 |
| [BoardPageView.swift](../../app/Sources/UI/BoardPageView.swift) | 提取背景暖光与冷光的颜色、中心位置和半径。 |
| [BoardDeskWidgets.swift](../../app/Sources/UI/BoardDeskWidgets.swift) | 将 DeskFit 的分档条件、留白、标题、底栏和进度条尺寸转成 C#。大卡专注时长、计时环和系统仪表主要尺寸来自同一文件。 |
| [QuotaLayout.swift](../../app/Sources/Quota/QuotaLayout.swift)、[Components.swift](../../app/Sources/UI/Components.swift)、[CostPage.swift](../../app/Sources/UI/CostPage.swift) | 读取同心环直径、线宽、间隔、底环透明度和图例深浅。 |
| [CostLayouts.swift](../../app/Sources/UI/CostLayouts.swift)、[CostLayoutsRankTrend.swift](../../app/Sources/UI/CostLayoutsRankTrend.swift) | 总环、分栏、排行和趋势的布局规则。Token 简写规则取自 CostPage.swift。 |
| [原作资源](../../app/Resources/) | PNG 原样同步。ICO 封装原作图标组的五种尺寸。WPF 直接嵌入该目录中的两款 Rounded M+ 1c 字体。 |

[同步脚本](../distribution/sync-design.mjs)生成 [MacUI.g.cs](../ReverieWin/Services/MacUI.g.cs)，并记录这九份 Swift 输入的摘要。生成文件可随源码一起审阅。编译和运行不需要 Swift 环境。同步检查发现文件变化后，先阅读上游改动，特别是新交互、视图顺序、动画和无障碍行为。脚本只转换已列出的声明。无法解析时需更新脚本。未被脚本覆盖的 SwiftUI 逻辑仍需人工移植。

## 平台差异

- SwiftUI 和 AppKit 的视图树留在 macOS。Windows 用 WPF 实现布局、文字测量、发光、按键命中和动画。工作台、模拟器和实际副屏使用同一套日常积木。应用运行时不会读取对照图。
- 原作的方圆体可变字体在本次 WPF 字形加载测试中返回格式错误。Windows 保留用户已装字体及系统回退。未改写原字体。字形、字距、发光和抗锯齿可能不同。
- 电脑状态按 Windows 实际硬件展示逻辑线程、内存、网络及系统盘。用量按模型名展示 GPT、Claude 和 Gemini。原作截图中的平台名保留在原图里。
- Windows 保留 Wallpaper Engine、本地壁纸、音响屏校色、网易云后台控制和真实数据模拟器。屏幕选择、播放器访问、系统权限和安装回退均由 Windows 实现。自动更新仅提醒。
- 不把 2304 × 528 的桌面图检查结果外推到其他尺寸、所有经典页面或实机触控。

## 如何复核

在完整仓库的 `windows` 目录运行。使用 Node.js 检查上游变化，离线测试需要先还原 .NET 依赖。

```powershell
node distribution/check-comparison.mjs
node distribution/sync-design.mjs --check
.\tests\Calibration\RunOffline.ps1
.\tests\Calibration\CompareWidgets.ps1
.\distribution\SourceAudit.ps1
```

如已审阅上游变化，执行 `node distribution/sync-design.mjs` 更新生成文件，再运行上面的检查。对照脚本独立读取原作发布图和刚生成的 Windows 测试图，检查五张卡的左右边和顶边，以及计时环左右端点。允许最多 2 像素的栅格化差异。该检查不评估字体和光晕。

[打开离线对照页](../showcase/index.html#compare)可拖动分界线。两幅图均为 2304 × 528 的示例。专项截图还覆盖五种宽高档、四个主题和音响屏。

同一五卡布局按原作 `UI/RootView.swift` 的顺序渲染。先计算逻辑画布，在其中排版，再等比缩放到目标尺寸。1920 × 462 使用 2194 × 528 的逻辑画布，双行卡片仍为 480 高。离线 `--desk` 检查电脑状态、天气的完整字段以及窄卡分档。17 个坐标的基准图仍为 2304 × 528。

### macOS 原作

![原作五块积木](../../docs/screenshots/widgets.zh.png)

### Windows 适配

![Windows 五块积木](../showcase/desk-night.png)

发布前请用真实副屏重新检查显示器重连、拖放与触控、播放器最小化时的后台跳转、歌词、动态壁纸及更新回退。离线测试不会控制正在播放的音乐。

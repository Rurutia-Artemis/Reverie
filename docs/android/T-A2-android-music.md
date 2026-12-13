# 任务书 T-A2：安卓 App 骨架 + 连接 + 音乐页（给 Codex）

先读：`docs/android/方案.md`、`docs/android/protocol.md`（T-A1 产出，字段以它为准）、`CLAUDE.md`、`docs/模块地图.md`，以及 Mac 端界面源码 `app/Sources/UI/`（Theme.swift、Components.swift、MusicPage.swift、RootView.swift）。

## 只做这件事

在仓库新目录 `android/` 建一个原生安卓 App（Kotlin + Jetpack Compose，单 module `app`，包名 `com.local.reverie.android`，minSdk 29，targetSdk / compileSdk 36），完成：连接 Mac、配对、断线重连，以及音乐页（含歌词模式）的完整显示与控制。额度页、消费页本轮只放占位（页面切换能切过去、显示「下一步做」），T-A3 再做。

## 环境（已核实）

- JDK：`/opt/homebrew/opt/openjdk@21`（系统 `/usr/bin/java` 不可用，构建时设 `JAVA_HOME`）。
- Android SDK：`~/Library/Android/sdk`（已有 platforms/android-36、build-tools 35/36、platform-tools）；`sdkmanager` 在 `/opt/homebrew/bin`。缺什么组件用 sdkmanager 装，写进报告。
- 用 Gradle Wrapper（`android/gradlew`），版本选当前稳定版，写进报告。

## 要求

1. 连接：NSD 发现 `_reverie._tcp`；首次输入 6 位配对码，拿到 token 存 DataStore；以后自动连上次那台；断线重连退避 1→2→4→…→30 秒；断开时画面压暗并显示「正在连接 Mac…」。WebSocket 用 OkHttp。
2. 画布：所有页面按 1280×720 画布排版，再等比缩放到屏幕（比例不同就留底色边），和 Mac 的 `RootView` 一样；横屏、沉浸全屏、保持常亮。
3. 音乐页照 `MusicPage.swift` 移植：封面 528、歌名歌手、歌名下面那块（简洁 / 歌词 / 专辑 / 额度 / 律动，按 `appearance` 里的设置）、进度条（本地按 elapsedAt 推进）、播放控制与红心、未播放大时钟、其他应用在播放、暂停封面压暗；歌词模式（点歌名或歌词按钮进出）。背景用 Mac 发来的 backdrop 小图放大铺满加遮罩，遮罩公式照 `CoverBackdrop.swift` 的 `CoverTint.overlay` 和 `Components.swift` 的 `CoverBackground`。
4. 尺寸、字号、圆角、颜色常量全部照 `Theme.swift` 原值搬到一个 `Theme.kt`，界面里不散写数字。字体：把 `app/Resources/Fonts/` 里的阿里妈妈方圆体复制进 `android/app/src/main/res/font/`，`appearance` 选方圆体时用它，否则用系统字体。
5. 控制：播放暂停、上一首、下一首、红心发 `cmd`（带当前 trackKey）。
6. 截图测试：用 Roborazzi（JVM 上渲染 Compose，不需要模拟器）。用 `docs/android/samples/` 里的 JSON（没有就先起 `REVERIE_REMOTE_TEST=1` 的 Mac 测试实例，用 `scripts/remote-probe.swift` 抓一份存进去）喂界面，出这几张 1280×720 图存 `docs/android/shots/`：播放中（浅色、深色各一）、歌词模式、未播放、歌名下面五种各一张。
7. 更新 `docs/模块地图.md`（加 Android 一节）和 `CHANGELOG.md`。

## 不许做

- 不改 `app/`、`scripts/`（除非 samples 抓取需要只读运行）、`AGENTS.md`、`CLAUDE.md`。
- 不提交 git，不装到任何真机。
- 不自己发挥设计：Mac 怎么画就怎么画，有拿不准的地方写进报告。

## 完成判据（报告里给出命令和输出摘要）

- `cd android && JAVA_HOME=/opt/homebrew/opt/openjdk@21 ./gradlew assembleDebug` 成功，给出 APK 路径。
- 单元测试（协议解析、进度推进、重连退避）通过，写出数量。
- Roborazzi 截图全部生成，列出文件；对每张写一句和 Mac 对应 fixture 图（`REVERIE_FIXTURE=music-playing` 等）比有什么不同。
- 列出新增 / 修改的文件。

时间上限 3 小时；卡住超过 30 分钟就停下，写清卡在哪、试过什么。

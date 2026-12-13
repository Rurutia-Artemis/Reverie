# 任务书 T-A3：安卓额度页、消费页 + 触屏细节（给 Codex）

先读：`docs/android/方案.md`、`docs/android/protocol.md`、`docs/android/T-A2-report.md`、`docs/模块地图.md`，Mac 端 `app/Sources/UI/QuotaPage.swift`、`CostPage.swift`、`Components.swift`、`Theme.swift`，以及安卓现有代码 `android/`。

## 只做这件事

1. 额度页照 `QuotaPage.swift` 移植：按来源分卡片、同心圆环 + 图例、单项大圆环、订阅档位小牌、偏快黄牌、白点（按时间应剩位置）、卡片宽度规则（两张卡片 744/404、四项以内等）、卡片下的周期进度条、过期降饱和、各种无数据状态。数据来自 `quota` 消息。
2. 消费页照 `CostPage.swift` 移植：两张卡片均分、圆环中间总额（不带 $，按金额分档变色，含彩虹档）、模型图例、7 天 / 本月切换（安卓上点了发命令给 Mac？协议里没有就只在安卓本地切换显示 Mac 发来的那份，并在报告里写清）、按天柱状图（照最新的 `DailyBars`：柱子等宽、标签单独一行贴边收、今天金额右上角）。
3. 触屏细节：
   - 右上角「音乐 / 额度 / 消费 / 设置」平时隐藏；点屏幕空白处出现，3 秒没操作自动隐藏（Mac 是鼠标移到右上角出现）。
   - 横滑翻页（三页循环），和 Mac 两指横滑一致。
   - 歌词模式带翻译时当前句块高度照 Mac 的 150（现在翻译行离下一句太近）。
4. Roborazzi 截图存 `docs/android/shots/`：额度页（quota-design、两项、单项、过期、无数据，浅色和深色各一张主图）、消费页（7 天、本月 28 天、本月 31 天、彩虹档金额）。对照 Mac fixture（`REVERIE_FIXTURE=quota-design`、`cost-design` 等）逐张写差异。
5. 更新 `docs/模块地图.md` Android 一节和 `CHANGELOG.md`。

## 不许做

- 不改 `app/`、`scripts/`、`AGENTS.md`、`CLAUDE.md`；不提交 git；不装真机。
- 不自己发挥设计，Mac 怎么画就怎么画；拿不准写进报告。

## 环境

`JAVA_HOME=/opt/homebrew/opt/openjdk@21`，`ANDROID_HOME=~/Library/Android/sdk`（已装 android-36、android-37.0），`GRADLE_USER_HOME=.codex-build/T-A2/gradle-home`（沿用已下载的缓存），compileSdk 37。

## 完成判据（报告里给出命令和输出摘要）

- `./gradlew assembleDebug testDebugUnitTest` 成功，写出测试数量。
- 截图全部生成并逐张写差异。
- 列出新增 / 修改的文件。最终报告写进 `docs/android/T-A3-report.md`。

时间上限 3 小时；卡住超过 30 分钟就停下，写清卡在哪、试过什么。

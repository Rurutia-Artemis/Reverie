# Reverie 0.4.0 第二份：时间卡、右上角的栏、新用户引导

2027-01-02。基线是提交 `baade78`，里面已有第一份（数完才显示金额，`86f1d42`）。本份把撤回分支的提交 `095edc5` 整个搬过来，凡是和第一份冲突的花费规则，一律照第一份。

全部用临时目录离屏跑，没安装、没打开 App、没碰 /Applications 和真实设置。有一处例外，见「对真实日志的影响」。

## 结果

| 项 | 结果 |
|---|---|
| 验收命令（23 组） | 退出码 0 |
| 全量 `bash app/test.sh`（沙箱外，一次） | 退出码 0，29 组 |
| `bash app/test.sh remote` | 退出码 0 |
| 故意改坏 20 处 | 全部让对应测试失败 |
| 23 组放进审查沙箱 | 可写工作区档退出码 0；只读档停在 `OrcaAccountIndexTests` |
| 与 `095edc5` 逐图对照 | 306 个场景，只有预期的地方不同 |
| 部分金额的旧代码 | 搜不到残留 |

**跑的是哪份代码**：`baade78` 加本份未提交的改动。`app` 目录树哈希 `fc88214eadfa9cf2f3dbcda98894da6fd4a1b502`，由全部文件放进临时索引后 `git write-tree` 算出。上面的测试和改坏都在这棵树上跑。提交后 `git rev-parse <提交>:app` 应当相同，不同就说明代码又变了。

全量的 29 组与 `bash app/test.sh --list` 一致。`OrcaAccountIndexTests`、`SettingsSpendTests`、`SettingsThemeTests` 通过时不打印「passed」，所以按名字数会少。

## 和 `095edc5` 差在哪

`git diff 095edc5 -- <路径>` 可以逐行看。下面这些文件与它逐字节相同：

- App、Quota、Screen：`ReverieApp`、`QuotaStore`、`ScreenModel`、`SubscreenPanel`、`WindowEvictor`
- Settings：`BoardStudioView`、`GuideWindow`、`L10n`、`SettingsAccounts`、`SettingsBackend`、`SettingsStore`、`SettingsWindow`
- UI：`BoardModel`、`CornerBar`、`MusicPage`、`PageFlow`、`Theme`、`ViewModels`
- 测试：`BoardMigrationTests`、`BoardModelTests`、`EvictGeometryTests`、`PageFlowTests`、`ScreenModelTests`

改了的：

| 改动 | 为什么 |
|---|---|
| 统计、手机消息、设置里的账号金额（`Cost/`、`RemoteStateBridge`、`CostAccountSettings`、`cost-bench`、手机协议说明）用第一份的 | 金额只从 `CostStore.result(at:)` 经 `CostVM` 出来 |
| 删掉「还在数」、金额旁的沙漏、边数边转的圆环、`SpendHold`、结算编号、`wholeToday`、`knownToday`，连同它们的测试 | 没数完就不显示金额，这些都用不上 |
| 数完以前只写「正在统计」，去掉那段解释和「先看 Music」按钮 | 任务要求这时只说这一句 |
| 时间卡没数完时写「今天 正在统计」，额度页也一样 | 任务要求时间卡也要说。第一份的额度页这时没有这一行，以本份为准 |
| 时间卡有没有金额，时钟和日期都不动 | 数完时版面不跳 |
| 有一部分没读到时，显示读到的金额并注明「部分未读取」；一分都没读到才是整页提示和「再算一次」 | 照第一份的表；`095edc5` 是整页提示 |
| 只有缺价记录的人看到「—」，不看到「还没有可以统计的记录」 | 照第一份的表；他有记录 |
| `SpendReleaseTests` 删掉 | 中断续数、移动归档、目录读不到，第一份的 `SpendProgressTests` 已经都有 |
| 小圆环下的说明允许缩到六成（原来七成半） | 英文「Some unread」会被截断，主干也有这个毛病 |
| `QuotaPage`、`BoardRenderData` 里的 `todayCost` 变成可选 | 只有宣传片脚本 `scripts/motion-reel` 还传它，那个脚本不在本单范围；App 从不传 |

## 四次审查修过的问题

改坏一栏是在临时副本里把规则改回错的样子，再跑对应的组。每次退出码都是 1。

| 问题 | 测试 | 改坏后先报的错 |
|---|---|---|
| 菜单只打开设置，不挪窗口、不改开关 | `GuideTests.testCoveredWindowAction` | 顺手打开开关：the setting is untouched；顺手要权限：no permission is requested |
| 旧宽屏迁移不碰新安装 | `GuideTests.testDisplayMigration` | a fresh install from an earlier candidate is excluded too |
| 自己选过屏后不再迁移 | 同上 | an explicit choice ends the migration |
| 真正的老安装照旧迁移一次 | 同上 | an old install moves to the new bar once |
| 起了标题的「今日速览」不写假的 $0 | `TimeCardTests.testCustomTitle` | 不知道写成 0：zero is written；没数完写 0：a real $0, counting and an amount all differ |
| 没有记录的人看到「还没有可以统计的记录」 | `TimeCardTests.testSpendStates`、`testNoRecords`，`SpendCompleteTests.testNoRecords` | 当成 0：none week: Spend time card；换成正在统计：and words its notice by them |
| 从 0.2.0、0.3.0 升级不改设置、不出引导 | `GuideTests.testExistingInstall`、`testUpgrades` | an existing install keeps moving windows；an existing install never sees the guide |
| 系统不是中文时首次用英文 | `GuideTests.testFreshInstall` | a fresh install on an English Mac starts in English |

`testCustomTitle` 用存好的版式和真的 `RootView` 画整页，走真正的网格分支，并先断言当前页确实是网格、速览没有并进时间卡。没有手传开关。

## 花费规则

| 规则 | 测试 | 改坏后先报的错 |
|---|---|---|
| 没数完时时间卡写「正在统计」 | `TimeCardTests.testSpendStates` | counting: Spend says counting only before the first result |
| 没数完时积木只画「正在统计」 | `TimeCardTests.testCountingBlocks` | the ring total says only that |
| 平时重扫不动已有金额 | `TimeCardTests.testSpendStates` | a routine rescan keeps the finished amounts, unmarked |
| 有记录没读到时不写偏低的今天 | `TimeCardTests.testSpendStates` | unread week: Spend time card. expected nil |
| 各种状态下时间卡一样大，时钟和日期不动 | `TimeCardTests.testSteady` | 「正在统计」 stands on the amount's baseline；the clock and date stay put |

没读到和缺价的写法见 `docs/evidence/spend-complete/report.md` 的表。「今天」和本周比上周在时间卡、今日速览上照这张表；手机消息沿用第一份的代码和测试。

## 第一份审查留下的两条

- **筛选**：只有 Codex 没读到、别家也没有记录时，只看 Claude 的积木不再说「有记录没读到」。`CostVM` 记下没读到的是哪几家，筛选时取交集。测试 `SpendCompleteTests.testUnreadFilter`；不取交集就报 a filtered block carries its own mark。
- **日志**：测试不再读主人的 `cost.log`。写真实日志的那个出口在内存里计数（`CostStore.logWrites`），`testLogOutlet` 断言为 0；`testNoBareStore` 拦下直接造 `CostStore()` 的测试文件。改坏过两次：测试改写真实日志，报 each newly unread root is logged once, to the stand-in；两边都写，报 nothing in this run has written the real cost.log. expected 0, got 8。这两次在较早的树上跑，不算在上面的 20 处里，也没有重跑，因为会写进真实日志。

`testLogOutlet` 只数它运行之前的写入。验收命令里它那组排第一；全量时排在它后面的组靠 `testNoBareStore` 拦，另外看了 `cost.log` 的大小和修改时间，验收、全量和 `remote` 跑完都没变。

## 很小的金额

- **页面**（总额、各家、型号、排行、走势、小积木、圆环）：大于 0、不到 $0.005 写「<$0.01」；$0.005 起四舍五入，写 $0.01。
- **设置里的账号列表**：大于 0、不到 $0.01 都写「<$0.01」。

两处门槛不同，都没有改。测试 `TimeCardTests.testTinyAmounts`；页面门槛改成一分钱就报 expected $0.01, got <$0.01。

## 画面

- **与 `095edc5` 对照**：306 个场景，含四种比例、四个主题、边框、栏、排行和走势、英文、引导、设置和菜单。不同的只有三类：正在统计、全没读到（都是预期的），以及竖屏上没有「今天」那一行时，日期上移 2 点，和有金额时的位置一致。
- **与第一份对照**：音乐页 48 张（3 种状态 × 4 种比例 × 4 个主题）相同。额度和消费页因为换成时间卡而不同。
- **翻页**：6 张逐帧图与 `095edc5` 逐字节相同。2304×528 的 10 个方向重新量过：1.17 秒内停稳，字离圆环、封面和别的字最近 14 像素。
- **重新出图并逐张看过**：`time-card/` 的 `states-*.jpg` 四张和 `styles-counting-mixed.jpg`，`new-user-guide/` 的 `pages-*.jpg` 三张。其余证据图对应的场景没变，没有重出。
- **README 截图**：`cost`、`grid`、`quota` 中英文六张，重新渲染后和仓库里的相同。`studio.png`、`studio.zh.png` 与现在略有差别，不在本单可改范围，没有换。

## 验收命令里没有的 6 组

全部 29 组都在沙箱外跑过。验收命令只点名 23 组，因为审查沙箱会挡住另外 6 组用到的系统操作。原因是早先在 `9b13c19` 上逐组查的，这次没有重查：

| 组 | 沙箱里的第一处失败 |
|---|---|
| `QuotaSnapshotTests`、`CostTests`、`BoardModelTests`、`MemoryWatchLogTests` | 原子写入报 EPERM |
| `CostMemoryTests` | `FileManager.createFile` 报 EPERM |
| `SpendProgressTests` | 按名字取时区返回空；另外要写临时文件 |

这 23 组先在沙箱外编好，再放进 `codex sandbox`。只读档停在 `OrcaAccountIndexTests` 第 9 行，它要建临时目录，后面的组因此没跑到；第一份也停在这里。

## 对真实日志的影响

为证明日志测试有效，我故意让测试写真实日志，结果往主人的 `~/Library/Logs/Reverie/cost.log` 里加了测试内容（`cost scan incomplete: claude-records…` 和 `codex-records…`）。事后只用 `grep -c` 在日志最后 1500 字节里数过一次，有 11 行，总数可能更多；没有看别的内容。那是主人的文件，没有清。内容是假目录名，不含金额和账号。

## 没验的

- 真鼠标操作栏和引导窗口、按住退出、真实翻页的流畅度、旁白。
- 系统的「辅助功能」提示、允许后挪窗口。
- 拔线、镜像、换屏；全新 Mac 从下载到走完引导；Intel 真机。
- 真手机连接。
- 用 0.2.0、0.3.0 的旧程序生成设置再升级：在撤回分支较早的提交上做过，之后 `SettingsStore.swift` 又改过迁移规则，没有重做。现在由 `testUpgrades` 按旧版写下的键核对。
- 其他三种比例的翻页间距没有重量，只对了逐帧图。
- 真实记录和冻结样本的统计用时、内存没有重测，数字见第一份报告。
- README 的下载链接指向 v0.4.0，发布前打不开。

## 降标准五查

`only` 是产品代码里按来源筛选花费的方法，名字和测试框架的写法相同。没有略过或删减测试来让它通过。

- app/Sources/UI/BoardPageView.swift：误认，第 323 行，主干已有。
- app/Tests/SpendCompleteTests.swift：误认，第 321 行（主干已有）和第 351 行。
- app/Tests/TimeCardTests.swift：误认，第 247 行。

## 界面证据

- 适配拼图（电脑窗口）：docs/evidence/time-card/states-16x9.jpg
- 四步引导：docs/evidence/new-user-guide/guide.jpg
- 时间卡四个主题：docs/evidence/time-card/themes.jpg
- 每种没有金额的状态：docs/evidence/time-card/states-2304x528.jpg

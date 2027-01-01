# Spend 数完才显示金额：实施报告

> 这是第一份的记录，只对下表的 `app` 树成立。第二份改了三处：额度页没数完时写「今天 正在统计」，`testTodayRow` 随之改写；`testRealLogUntouched` 换成不读真实日志的 `testLogOutlet` 和 `testNoBareStore`；筛选后的积木只按选中的来源说没读到。见 `docs/evidence/release-0.4.0/report.md`。

2027-01-02，审查第 2 轮收尾后。核对方法：`git rev-parse <提交>:app`。

| `app` 树 | 对应的提交 | 在这棵树上跑的 |
|---|---|---|
| `e5b3e1143dd4dd48e30f8bca6358a89d74d7c738` | 这份报告所在的提交 | 验收命令、全量、`remote`、19 张固定图对照、冻结样本四种跑法、10 张状态图对照、日志的 4 项故意改坏、家目录写入检查、`SpendCompleteTests` 进沙箱 |
| `e9f86c10bcd53afcffb8b82f37a4e4bd49bc7181` | `aba3bf2`、候选 `1b11bda` | 上一轮的验收命令、全量、`remote`、固定图和样本；31 项故意改坏、21 组进沙箱、渲染 `states.jpg`、逐张看没有金额的几种状态 |
| `0ac32aa069f5e271ad5e1a1f48c2acf7c41f9500` | `79c3643` 到 `e39f96b` | 本机真实记录的全量统计和平时重扫、浅色和英文界面 |

表里前两棵树之间，App 代码只改了 `CostStore.swift` 里测试替身和写日志的出口，算钱和画面的代码没动。

## 审查第 2 轮的收尾

- **问题**：`CostStore` 的日志出口是写死的。测试交回没读到的目录或缺价型号时，会写进主人真实的 `~/Library/Logs/Reverie/cost.log`；沙箱拒绝写入时，错误又被 `try?` 吞掉。
- **改法**：写日志和后台扫描合成一个测试替身 `CostStore.StandIn`，要换就两样一起换。测试一律用 `testCostStore()` 造，日志只进内存。没读到的目录那几条断言都留着，另外核对了记哪几条、同一目录不重复记。
- **检查**：`testRealLogUntouched` 用每次运行都不同的目录名去查真实日志，并拦下任何测试文件直接造 `CostStore()`。
- **同类**：`SpendProgressTests`、`OrcaAccountIndexTests`、`CostDateTests` 也直接造过，其中前两组写进过真实日志，都已改掉。
- **全量核对**：记下全部 27 组对家目录的每次写入。改之前 20 次，全是 `cost.log`；改之后 0 次。偏好设置由系统进程代写，这个办法看不到，另外查了偏好目录。全量跑完，`cost.log` 的大小和修改时间不变。
- **改动范围外的一处，没有改**：`DeskWidgetTests.swift` 第 280 行起的天气测试用单独的偏好域 `reverie.tests.weather`，测完清空内容，但会在 `~/Library/Preferences` 留下一个同名的 plist，不碰 App 自己的设置。
- **已经写进去的没有清**：`cost.log` 里还留着以前跑测试写的行，包括这次故意改坏时写的 6 行。那是主人的文件，没有动。

| 故意改坏 | 先报错的用例 |
|---|---|
| 不用替身，写真实日志 | each newly unread root is logged once, to the stand-in |
| 两边都写 | the tests never reach the real cost.log |
| 同一目录重复记 | each newly unread root is logged once, to the stand-in |
| 别的测试文件直接造 `CostStore()` | OrcaAccountIndexTests.swift must use testCostStore() |

**金额、页面和截图没变**：样本四种跑法的汇总表仍和主干逐字节相同；19 张固定图和主干包逐字节相同；`states.jpg` 用到的 10 张图重新渲染后，和上一棵树的逐字节相同，所以 `states.jpg` 没有重新生成。

## 审查第 1 轮的返修

| 问题 | 根因 | 改法 | 在旧做法上会失败的用例 |
|---|---|---|---|
| 阻断 1：缺价时本周比上周出假变化 | 比较只看没读到，不看缺价 | 每笔金额都带着缺价条数和没读到，两边都算全了才比 | `testWeekChange`：本周只有缺价请求，旧做法写 -100% |
| 阻断 2：缺价的那天手机收到 0 | 手机按整家判断，Mac 按天判断 | 两边都用 `Spend.known`；要发的任一天或合计不知道，整条发「正在统计」 | `testUnknownDay`：手机和 Mac 逐天一致 |
| 阻断 3：测试靠转接走旧接口 | 转接把本月读成近 7 天 | 删掉转接，`CostDateTests`、`OrcaAccountIndexTests` 直接读 `result(at:)` 的真实周期 | `CostTests`：expected month, got week |
| 阻断 4：额度页和积木多了一行 | 没有数时也加了「正在统计」 | 删掉，照主干没有数就没有这一行 | `testTodayRow`：三种比例渲染后逐字节比 |
| 建议 a | 没数完和全没读到时，合计是 0 | 合计和每日合计都返回 nil | `expectCounting`、`testUnread` |
| 建议 b | 时区变过又变回来时，被拒的一轮不重数 | 立刻重数一次；旧的一轮不碰新一轮的状态 | `testTimeZoneFlip`、`testOldScanReturns` |
| 建议 c | 进度上限写得太宽 | 见「定下的做法」里的进度文件，设计页同步改了 | 不适用 |
| 建议 d | 测试自己拼结果，时间写死多处 | `SpendCompleteTests` 都经真实的 `CostStore` 生成，时间只写一处 | 不适用 |

查同类错时另外改了三处：占比和「哪天最高」也在有漏算时写「—」；设置页没读到的账号不再写 $0；手机不再单独去掉缺价的那一家。

## 规则放在哪

数没数完由 `CostStore` 判断；知道、不知道还是 0，能不能比，由 `CostModel.swift` 的 `Spend` 判断。其他地方都不自己判断。

- `CostStore.result(at:)` 是金额的唯一出口，返回 `SpendResult?`；nil 就是「正在统计」。返回前核对时区和日期。
- `SpendResult` 的构造函数是 `fileprivate`，只在 `publish()` 里生成。近 7 天、本月、来源、型号、每日数、账号列表一次算好，出自同一轮扫描。别的文件写不出半截结果，编译就过不去。
- 文件夹、时区、日期一变，`invalidate()` 清空结果并叫停旧的一轮。旧缓存只用来少读文件，不显示。
- `Spend` 带三样：算出来的钱、缺价条数、有没有没读到。有钱就写算出来的部分；一分没算出来又有漏算，就是不知道；什么都没漏的 0 才是 0。两边都没漏算才能比。
- 平时重扫不动结果，数完整份换掉。换账号从数完的那轮重算。

## 样本核对

同一份冻结样本：2.26 GiB、1177 个文件。主干和上次撤回的分支之前跑的也是它。

| 跑法 | 用时 | 最高内存 |
|---|---|---|
| 主干（之前测的） | 560.8 秒 | 34 MB |
| 撤回的分支（之前测的） | 37.5 秒 | 91 MB |
| 本版，空缓存一次数完 | 4.7 秒 | 73 MB |
| 本版，照 App 第一次统计的档位 | 5.1 秒 | 71 MB |
| 本版，2 秒时中断再接着数 | 2.0 + 0.6 秒 | 75 MB |
| 本版，先数一半、补全后增量 | 4.9 秒 | 71 MB |

- **金额**：本版四种跑法的汇总表和主干的逐字节相同（sha256 前 12 位 `165332d84b57`）。
- **用时会随机器忙闲变**：上一棵树测同样四项是 12.5、4.8、5.1、17.1 秒，再之前最快是 2.4、2.3、2.3、5.3 秒。
- **本机真实记录**（返修前测的，返修没改读文件的部分，没有重跑；只读，约 38 GiB、9600 多个文件）：空缓存数完 77.7 秒，最高 295 MB，低于 400 MB 上限。
- **平时重扫**（也是返修前测的）用后台档，慢而不抢资源：本机忙时一轮 95.7 秒，期间画面不变。

## 测试

- **验收命令**：退出码 0，21 组。
- **全量 `bash app/test.sh`**（沙箱外，跑一次）：退出码 0，27 组：SourceFilteringTests、ScreenModelTests、PlaybackReducerTests、SourceAllowlistTests、QuotaSnapshotTests、ExtraProvidersTests、EvictGeometryTests、LyricsTests、MusicFlowTests、PageFlowTests、CostTests、CostDedupTests、OrcaAccountIndexTests、SpendScanTests、SpendCompleteTests、SpendProgressTests、SettingsSpendTests、CostMemoryTests、RemoteProtocolTests、FenceGeometryTests、MemoryWatchTests、MemoryWatchLogTests、L10nTests、BoardModelTests、DeskWidgetTests、SettingsThemeTests、RefreshSafetyTests。
- **`bash app/test.sh remote`**：退出码 0。
- **固定图**：`scripts/compare-pages.sh` 的 19 张和主干包逐字节相同。
- **没有金额的几种状态**：返修后离屏渲染看过正在统计、部分未读取、缺价、没有记录，都是深色中文，消费页出了带鱼屏和横屏，额度页加竖屏，排行和走势看了部分未读取和缺价。浅色和英文是返修前看的，这次没有重看。

### 新增的两组

- `SpendCompleteTests`：只动内存，不写文件，不按名字查时区。覆盖启动时的旧缓存、$100 只读到 $10、平时重扫、换文件夹、换账号、换时区、时区变过又变回来、跨零点、没读到、缺价、比较、没有记录，都同时核对界面、设置文字和手机消息。
- `SpendProgressTests`：中断后接着数、文件移动或归档、价格表或时区变了进度作废、目录读不到。要写临时文件，所以单独成组。

### 原有测试的改动

转接已经整段删掉。改过的原有测试只换了取数的写法，期望的数一个没改、一条没删：

- `CostDateTests`：改读 `result(at:)`，近 7 天和本月各读真实的周期。
- `OrcaAccountIndexTests`、`CostTests`、`CostBoundaryTests`、`SpendScanTests`：改用真实的 `SpendResult`，金额读 `known`。
- `SettingsSpendTests`、`SpendProgressTests`：跟着 `SpendAccount` 和来源的字段改名。

### 故意改坏，测试要能抓到

每次只改坏一处，再跑 `SpendCompleteTests`（第 3 项跑 `CostTests`）。31 项在 `e9f86c1` 上全部报错（退出码 1），前 4 类就是把每个阻断项改回旧做法。

| 改坏的地方 | 先报错的用例 |
|---|---|
| 阻断 1：比较只看没读到，不看缺价 | only unpriced requests this week: not a 100% drop |
| 阻断 2：手机只按整家判断，某天缺价照发 0 | the phone and the Mac agree on every day |
| 阻断 3：本月读成近 7 天（跑 CostTests） | initial summary and totals populated: month |
| 阻断 4：带鱼屏额度页没数时加一行 | no today row, text or gap while counting at (2304.0, 528.0) |
| 阻断 4：竖排左栏没数时加一行 | no today row, text or gap while counting at (720.0, 1280.0) |
| 阻断 4：横排状态条没数时加字 | no today row, text or gap while counting at (1280.0, 720.0) |
| 建议 a：统计中合计写 0 | nothing read yet: the total and the days are unknown, not zero (week) |
| 建议 a：全没读到写 0 | nothing could be read: unknown, not zero |
| 建议 a：没有数据的那天写 0 | nothing read yet: the total and the days are unknown, not zero (week) |
| 建议 b：时区变了又变回来，不重数 | the recount is running |
| 建议 b：被拒的一轮不清「正在跑」 | the recount starts at once, exactly once |
| 建议 b：旧的一轮清掉新一轮的状态 | the newer scan keeps running |
| 启动时把旧缓存直接当结果 | a compatible cache from an earlier run: no amount in the page data (week) |
| 没扫完的一轮也收下 | a stopped scan is not accepted |
| 换上新结果前先清空 | nothing but the old result is visible until the swap |
| 换文件夹不作废 | folders changed: no amount in the page data (week) |
| 换账号从正在更新的缓存算 | choosing an account before the first count: no amount in the page data (week) |
| 不核对时区 | the time zone changed but the timer has not fired: no amount in the page data (week) |
| 不核对扫描代次 | a scan of the old folders is rejected |
| 不核对日期 | past midnight before the timer fires: no amount in the page data (week) |
| 跨零点的一轮照样显示 | another round starts at once |
| 没读全的换掉读全的 | a scan with unread records never replaces a complete result |
| 没有记录当成 0 | nothing could be read: no amount |
| 本月用近 7 天的数 | the first finished scan: page total (month) |
| 没结果时不说正在统计 | nothing read yet: no amount in the page data (week) |
| 漏算的 0 当成真的 0 | nothing could be read: unknown, not zero |
| 没读全不注明 | nothing could be read: unknown, not zero |
| 手机照发偏低金额 | the phone never gets a zero for unread records |
| 手机没结果时说数完了 | nothing read yet: the phone gets the counting state (week) |
| 设置页没结果时写没有记录 | nothing read yet: settings say counting |
| 设置页没读到的账号写 $0 | settings do not write an unread zero |

## 每个显示或发出金额的地方

查法：在 `app/Sources` 里搜 `result(at:`、`SpendResult(`、`CostVM(`、`Money.`、`Figure(money|spend`、`.usd`、`todayCost`、`weekChange`、`accountRows`、`CostSummary.build`、`CostTotals.build`、`RemoteCost(`。

取数的入口只有下面 4 处，都读 `cost.result(at:)`：

| 入口 | 供给谁 |
|---|---|
| `RootView.swift` `spendVM` | 下表所有页面和积木 |
| `SettingsPanes.swift` 消费账号 | 设置里的账号金额 |
| `SettingsPanes.swift` 扫描状态 | 只用来源个数和时间，没有金额 |
| `RemoteStateBridge.swift` `costMessage` | 手机消息 |

`AppDelegate.swift` 的离屏出图也读它，只看有没有数完，不取金额。

| 显示的地方 | 内容 | 来源 |
|---|---|---|
| `CostLayouts.swift` | 总额、各家金额、型号金额、圆环和每日柱 | `CostVM` |
| `CostLayoutsRankTrend.swift` | 总额、日均和最高日、各家和型号金额、每日金额 | `CostVM` |
| `CostPage.swift` | 左栏「今天」、本周比上周 | `CostVM` |
| `QuotaPage.swift` | 左栏「今天」 | `spendVM` 的 `today` |
| `BoardPageView.swift` | 左栏和速览的「今天」、本周比上周 | `CostVM` |
| `BoardDataWidgets.swift` | 总额、各家、型号、排行和每日柱 | `CostVM` |
| `CostAccountSettings.swift` | 合计、各账号金额 | `SpendResult.period(_:).accounts` |
| `RemoteStateBridge.swift` | 手机的来源、型号、每日和合计 | `CostVM` |

- `CostVM` 只有 `CostVM.make(_ result: SpendResult?, …)` 这一条生成路径，离屏示例 `Fixtures.cost` 除外。
- `accountRows`、`CostSummary.build`、`CostTotals.build` 在 App 里只被 `SpendResult` 和测速入口调用。
- 例外都是写死的示例数，不读真实记录：`Fixtures`、设置截图的 `sample`、版式工作台的 `54.2`、手机联调的固定数据。

### 有漏算时各写什么

「没读到」指这个来源有记录没读到；「缺价」指有请求查不到价格。「一分没算出」指剩下的金额是 0。没有数完的结果时，下面都不出数。

| 金额 | 没读到 | 缺价 |
|---|---|---|
| Mac 总额 | 写读到的部分，旁注「部分未读取」；一分没算出写「—」 | 写算出来的部分；一分没算出写「—」 |
| Mac 来源金额 | 写读到的部分；一分没算出写「—」 | 同左 |
| Mac 来源下的说明 | 「部分记录未读取」，只在来源写「—」时出 | 「N 条缺价未计」，只在来源写「—」时出 |
| Mac 型号金额 | 只列算出了钱的型号，没有这一行就是没算出来 | 同左 |
| Mac 每天的数字（走势） | 写读到的部分；那天一分没算出写「—」 | 同左 |
| Mac 日均 | 跟总额：总额写「—」它也写「—」 | 同左 |
| Mac 左栏、额度页、积木的「今天」 | 没有这一行 | 写算出来的部分；一分没算出就没有这一行 |
| Mac 本周比上周 | 没有这一行 | 两周里任一周有缺价就没有这一行 |
| Mac 占比、哪天最高 | 写「—」 | 本期任一来源有缺价就写「—」 |
| 柱、圆环、占比条的长短 | 按算出来的部分画，不带数字 | 同左 |
| 设置：合计和各账号 | 写读到的部分；一分没算出写「—」；注明「部分记录未读取」 | 写算出来的部分；一分没算出写「—」；注明「N 条缺价未计」 |
| 手机：全部金额（只有 Claude、Codex） | 整条发「正在统计」 | 要发的每一天和合计都写得出数才发，数和 Mac 相同；否则整条发「正在统计」 |

- **缺价会让比较少出现**：只要本期有一条缺价请求，占比和「哪天最高」就写「—」，本周比上周也可能没有。这是不出假变化的代价。
- **矮柱不等于 0**：不知道的那天，柱子仍是最短的一截，和主干画法一样；走势页那天的数字写「—」。
- **算出一部分时，消费页和手机不注明缺价**：和主干一样，条数在设置里看。
- **Antigravity 不发给手机**：它没读到或缺价，不影响手机上 Claude 和 Codex 的数。只有这两家都没有记录、Antigravity 又没读到时，手机才发「正在统计」，不说「没有记录」。

## 定下的做法

- **没读到**：不替换同一天已经读全的结果。手上没有读全的才显示这轮，并注明「部分未读取」；没数的来源写「—」。
- **手机**：协议没有「没读到」的写法，有记录没读到时发「正在统计」，不发偏低的金额；缺价见上表。
- **同一天里后来有目录读不到**：继续显示之前读全的那份，更新时间如实变旧。
- **设置里的扫描状态**：后台重扫时照旧写「正在扫描…」，这是主干原有的按钮状态，金额不受影响。
- **叫停扫描**：读完手上的文件才停，单个大文件中途不断。
- **进度文件**：`cost-progress.json` 只在读完一个文件后存，最多每 15 秒一次；换文件夹等叫停时也存。所以退出 App 会丢掉上次存过之后读的部分。正在读一个特别大的文件时退出，那个文件下次从头读，丢的可能不止 15 秒。

## 没验的

- 没有安装、没有打开 App，真实副屏上的窗口没看过。
- 没有用真手机连过；消息格式按 `UsageModels.kt` 的校验规则核对了 days、标签和每日数的个数。
- 跨零点和换时区用固定时刻测，没有等真实的零点。

## 降标准五查

- app/Tests/SpendCompleteTests.swift：误认。第 321 行的 `only` 是产品代码里按来源筛选花费的方法，名字和测试框架的写法相同；没有略过或删除测试。

### 验收命令里没有的 6 组

全部 27 组都在沙箱外跑过并通过。验收命令只点名 21 组，因为审查沙箱会挡住另外 6 组用到的系统操作。下表的原因是在上一版（`9b13c19`）上用同一沙箱逐组查的，这一版没有重查这 6 组：

| 组 | 沙箱里的第一处失败 |
|---|---|
| `QuotaSnapshotTests`、`CostTests`、`BoardModelTests`、`MemoryWatchLogTests` | 原子写入报 EPERM |
| `CostMemoryTests` | `FileManager.createFile` 报 EPERM |
| `SpendProgressTests` | `TimeZone(identifier:)` 返回空；这一版另外要写临时文件 |

验收命令里的 21 组在 `e9f86c1` 上编好后放进沙箱跑过：可写工作区档退出码 0；只读档停在 `OrcaAccountIndexTests`，它第 9 行要建临时目录，主干也是这样。沙箱里编译不了本项目，主干同样编译不了（Swift 宏插件起不来），所以验收命令要在沙箱外跑。最终的树只把 `SpendCompleteTests` 重新放进沙箱，两档都退出码 0。

没有删除、跳过或放宽这些测试。本单的规则另由能在沙箱里跑的 `SpendCompleteTests` 覆盖。

## 界面证据

- 适配拼图（电脑窗口）：docs/evidence/spend-complete/states.jpg

从上到下依次是正在统计、部分未读取、缺价、没有记录、算完，左边 2304×528，右边 1280×720。在 `e9f86c1` 上离屏渲染，最终的树重出后逐字节相同，数字都是固定示例，不是真实花费。

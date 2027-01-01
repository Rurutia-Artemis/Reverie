# Spend 数完才显示金额：实施报告

2027-01-01，基线 `271a4bd`，代码提交 `79c3643`。全量测试在提交前跑，当时的 `app` 树是 `0ac32aa069f5e271ad5e1a1f48c2acf7c41f9500`，和这个提交里的相同（`git rev-parse 79c3643:app`）；之后的提交只改文档。

## 规则放在哪

全部在 `CostStore`，其他地方不判断数没数完。

- `CostStore.result(at:)` 是金额的唯一出口，返回 `SpendResult?`；nil 就是「正在统计」。返回前核对时区和日期。
- `SpendResult` 的构造函数是 `fileprivate`，只在 `publish()` 里生成。近 7 天、本月、来源、型号、每日数、账号列表一次算好，出自同一轮扫描。别的文件写不出半截结果，编译就过不去。
- 文件夹、时区、日期一变，`invalidate()` 清空结果并叫停旧的一轮。旧缓存只用来少读文件，不显示。
- 平时重扫不动结果，数完整份换掉。换账号从数完的那轮重算。

## 样本核对

同一份冻结样本：2.26 GiB、1177 个文件。主干和上次撤回的分支之前跑的也是它。

| 跑法 | 用时 | 最高内存 |
|---|---|---|
| 主干（之前测的） | 560.8 秒 | 34 MB |
| 撤回的分支（之前测的） | 37.5 秒 | 91 MB |
| 本版，空缓存一次数完 | 2.4 秒 | 72 MB |
| 本版，照 App 第一次统计的档位 | 2.3 秒 | 72 MB |
| 本版，2 秒时中断再接着数 | 2.0 + 0.3 秒 | 72 MB |
| 本版，先数一半、补全后增量 | 5.3 秒 | 71 MB |

- **金额**：本版四种跑法的汇总表和主干的逐字节相同（sha256 前 12 位 `165332d84b57`）。
- **用时会随机器忙闲变**：同一天较早测同样的四项是 12.9、4.9、4.7、6.8 秒，最高 74 MB。最后一轮文件多半已在系统缓存里。
- **本机真实记录**（只读，约 38 GiB、9600 多个文件）：空缓存数完 77.7 秒，最高 295 MB，低于 400 MB 上限。
- **平时重扫**用后台档，慢而不抢资源：本机忙时一轮 95.7 秒，期间画面不变。

## 测试

- **验收命令**：退出码 0，21 组。
- **全量 `bash app/test.sh`**（沙箱外，跑一次）：退出码 0，74.7 秒，27 组：SourceFilteringTests、ScreenModelTests、PlaybackReducerTests、SourceAllowlistTests、QuotaSnapshotTests、ExtraProvidersTests、EvictGeometryTests、LyricsTests、MusicFlowTests、PageFlowTests、CostTests、CostDedupTests、OrcaAccountIndexTests、SpendScanTests、SpendCompleteTests、SpendProgressTests、SettingsSpendTests、CostMemoryTests、RemoteProtocolTests、FenceGeometryTests、MemoryWatchTests、MemoryWatchLogTests、L10nTests、BoardModelTests、DeskWidgetTests、SettingsThemeTests、RefreshSafetyTests。
- **`bash app/test.sh remote`**：退出码 0。
- **固定图**：`scripts/compare-pages.sh` 的 19 张和主干包逐字节相同。
- **三种新状态**：离屏渲染看过正在统计、部分未读取、没有记录，含深浅色、中英文、带鱼屏、横屏和竖屏（不是每种组合都出了）。看图时改了两处：圆环里的字碰到环边，英文「Today Calculating」超出左栏。

### 新增的两组

- `SpendCompleteTests`：只动内存，不写文件，不按名字查时区。覆盖启动时的旧缓存、$100 只读到 $10、平时重扫、换文件夹、换账号、换时区、跨零点、没读到、缺价、没有记录，都同时核对界面、设置文字和手机消息。
- `SpendProgressTests`：中断后接着数、文件移动或归档、价格表或时区变了进度作废、目录读不到。要写临时文件，所以单独成组。

### 原有测试的改动

原有测试文件没有改断言，只在 `main.swift` 登记了两组。`CostDateTests` 和 `OrcaAccountIndexTests` 用到已删掉的旧接口（`summary`、`accounts`、`setPeriod` 等），又不在可改清单里，所以在 `SpendCompleteTests.swift` 末尾放了只给测试用的转接，都转到 `result(at:)`。App 里没有这些接口。

### 故意改坏，测试要能抓到

每次只改坏一处，再跑 `SpendCompleteTests`。18 项全部报错（退出码 1）。

| 改坏的地方 | 先报错的用例 |
|---|---|
| 启动时把旧缓存直接当结果 | a compatible cache from an earlier run: no amount in the page data (week) |
| 没扫完的一轮也收下 | a stopped scan is not accepted |
| 换上新结果前先清空 | nothing but the old result is visible until the swap |
| 换文件夹不作废 | folders changed: no amount in the page data (week) |
| 换账号从正在更新的缓存算 | choosing an account before the first count: no amount in the page data (week) |
| 不核对时区 | the time zone changed but the timer has not fired: no amount in the page data (week) |
| 不核对扫描代次 | a scan of the old folders is rejected |
| 不核对日期 | past midnight before the timer fires: no amount in the page data (week) |
| 跨零点的一轮照样显示 | a scan that began yesterday: no amount in the page data (week) |
| 没读全的换掉读全的 | a scan with unread records never replaces a complete result |
| 没有记录当成 0 | nothing could be read: no amount |
| 本月用近 7 天的数 | the first finished scan: page total (month) |
| 没结果时不说正在统计 | nothing read yet: no amount in the page data (week) |
| 没读到的来源写 0 | an unread provider is not a zero |
| 没读全不注明 | the phone never gets a zero for unread records |
| 手机照发偏低金额 | the phone never gets a zero for unread records |
| 手机没结果时说数完了 | nothing read yet: the phone gets the counting state (week) |
| 设置页没结果时写没有记录 | nothing read yet: settings say counting |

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

## 定下的做法

- **没读到**：不替换同一天已经读全的结果。手上没有读全的才显示这轮，并注明「部分未读取」；没数的来源写「—」，「今天」和本周比上周不出。
- **手机**：协议没有「没读到」的写法，有记录没读到时发「正在统计」，不发偏低的金额。只有缺价用量的来源不发。
- **同一天里后来有目录读不到**：继续显示之前读全的那份，更新时间如实变旧。
- **设置里的扫描状态**：后台重扫时照旧写「正在扫描…」，这是主干原有的按钮状态，金额不受影响。
- **叫停扫描**：读完手上的文件才停，单个大文件中途不断。
- **进度文件**：`cost-progress.json` 每 15 秒和换文件夹等叫停时存一次。退出 App 最多丢 15 秒的进度。

## 没验的

- 没有安装、没有打开 App，真实副屏上的窗口没看过。
- 没有用真手机连过；消息格式按 `UsageModels.kt` 的校验规则核对了 days、标签和每日数的个数。
- 跨零点和换时区用固定时刻测，没有等真实的零点。

## 降标准五查

- app/Tests/SpendCompleteTests.swift：误认。第 256 行的 `only` 是产品代码里按来源筛选花费的方法，名字和测试框架的写法相同；没有略过或删除测试。

### 验收命令里没有的 6 组

全部 27 组都在沙箱外跑过并通过。验收命令只点名 21 组，因为审查沙箱会挡住另外 6 组用到的系统操作。下表的原因是在上一版（`9b13c19`）上用同一沙箱逐组查的，这一版没有重查：

| 组 | 沙箱里的第一处失败 |
|---|---|
| `QuotaSnapshotTests`、`CostTests`、`BoardModelTests`、`MemoryWatchLogTests` | 原子写入报 EPERM |
| `CostMemoryTests` | `FileManager.createFile` 报 EPERM |
| `SpendProgressTests` | `TimeZone(identifier:)` 返回空；这一版另外要写临时文件 |

没有删除、跳过或放宽这些测试。本单的规则另由能在沙箱里跑的 `SpendCompleteTests` 覆盖。

## 界面证据

- 适配拼图（电脑窗口）：docs/evidence/spend-complete/states.jpg

从上到下依次是正在统计、部分未读取、没有记录、算完，左边 2304×528，右边 1280×720。用提交后的代码离屏渲染，数字都是固定示例，不是真实花费。

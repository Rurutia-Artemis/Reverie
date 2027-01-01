# Reverie 局域网协议 v1

本文件是安卓端实现的线格式契约，对应 `app/Sources/Remote/RemoteProtocol.swift`。不读取 Mac 的本地文件、账号或凭证。

## 连接与通用约定

- WebSocket：`ws://<Mac 的私网 IP>:<port>/ws`，无 TLS、无额外子协议。客户端固定使用 `/ws`；Network.framework listener 不依赖 URL 路径进行鉴权，鉴权始终由第一条 `hello` 完成。
- Bonjour 类型 `_reverie._tcp`，默认域 `local.`，实例名为 Mac 名；端口从 47800 到 47809 顺序尝试，仅端口占用时递增。Bonjour SRV 端口和 TXT 中字符串 `port` 都是实际监听端口。
- 只接受 10/8、172.16/12、192.168/16、169.254/16、127/8、`::1`、fe80::/10、fd00::/8；IPv4-mapped IPv6 按其 IPv4 判断。不接受公网、100.64/10、fc00::/8 或未指定地址。
- 每帧是一个 UTF-8 JSON 对象，WebSocket text 帧；每条必带 `type: String`、`v: Int`（固定 1）。未知附加字段忽略；不支持的版本、类型、控制动作、字段类型或缺失必填字段会拒绝。安卓向 Mac 单条消息最大 16 KiB；Mac 的封面消息可能超过此值，安卓接收限额应至少 4 MiB。
- 下文 `?` 表示字段可省略或为 JSON null，两者同义。其余字段必填；数值为有限 JSON number。`Double` 不能用字符串代替；`Int` 是 JSON 整数。空数组/空字典有效。颜色统一为 sRGB **`#RRGGBBAA`**，含透明度，大小写不影响含义。
- 所有 `*At`、`now` 时间戳为 **Unix 秒 Double**（UTC），没有毫秒换算；歌词、进度、时长为秒。`windowMinutes` 为分钟，`updatedMinutes` / `stale` 为整数分钟；`staleAfter` 为秒。
- 第一条消息必须是 hello。成功后依次收到 welcome、appearance、music、lyrics、artwork、quota、cost。后六类是完整替换消息，不是补丁；新连接总是收到六类，即使歌词/图片/额度/消费暂无数据。
- 后续按实际数据变化推送，同类在 100ms 窗口内合并为最后一份，内容不变不发。没有每秒进度消息。额度过期、更新时间文字与消费日期等时间派生状态最多每 30 秒检查一次；`now` 以分钟对齐。播放锚点不受这个检查影响。
- lyrics 在曲目切换时清空一次、异步取得后发完整歌词；未变不重发。artwork 在曲目切换时清空，缩略图、高清图或封面底色设置导致背景重算时可再发。安卓先核对 `trackKey`，旧歌的资源必须丢弃；省略的图片字段表示清空，不能继续显示旧歌封面。
- Mac 每 15 秒发 WebSocket **ping 控制帧**，客户端必须回复 pong；60 秒没有响应则断开（不是 JSON 心跳）。未完成配对的连接也会在 60 秒无响应后断开。最多同时保留 32 条连接（含待配对），慢客户端发送积压超过 8 MiB 时断开该客户端。

## 配对、设备与拒绝

### hello（安卓 → Mac）

| 字段 | 类型 | 含义 |
|---|---|---|
| code? | String | 6 个 ASCII 数字，保留前导零；与 token 必须且只能提供一个 |
| token? | String | 32 字节随机 token 的 64 位小写 hex；后续连接使用 |
| device | String | 设备显示名，去掉首尾空白后 1–100 个字符，不含控制字符 |

```json
{"type":"hello","v":1,"code":"000000","device":"客厅安卓副屏"}
```

重连示例（示意 token，不是有效凭证）：

```json
{"type":"hello","v":1,"token":"abababababababababababababababababababababababababababababababab","device":"客厅安卓副屏"}
```

### welcome（Mac → 安卓）

| 字段 | 类型 | 含义 |
|---|---|---|
| token? | String | 仅配对码首次配对时返回新 token；token 重连时省略，不应清除已有 token |
| macName | String | Mac 的显示名 |

```json
{"type":"welcome","v":1,"token":"abababababababababababababababababababababababababababababababab","macName":"Mac mini"}
```

安卓安全保存 token。Mac 的 `remoteDevices` 只保存 `{name:String, tokenSHA256:String, pairedAt:Double, lastSeen:Double}`，哈希是 **token 的 UTF-8 hex 字符串**的 SHA-256（不是解码后的 32 字节），64 位小写 hex。配对成功更新 lastSeen，此后收到 pong 最多每分钟持久更新一次。设置移除设备会撤销 token 并断开其所有连接。重新生成配对码只影响新配对，已配对 token 保持有效。多台同名设备允许并存，每次配对码配对均生成独立 token。

### reject（Mac → 安卓，发完即断开）

| 字段 | 类型 | 含义 |
|---|---|---|
| reason | String | 下列机器可读原因，安卓可映射为本地提示 |

原因：`invalidHello`（首条非 hello 或 hello 格式非法）、`invalidCode`（配对码错误）、`invalidToken`（token 不存在/已撤销）、`rateLimited`（地址被临时锁定）、`invalidMessage`（解码失败、非文本、不支持的消息、认证后发送 hello 等）。非私网来源在协议鉴权前直接断开，不保证 reject。

```json
{"type":"reject","v":1,"reason":"invalidCode"}
```

同一来源地址连续 5 次错误配对码后，5 分钟内所有配对请求（含 token）返回 rateLimited；第 5 次本身返回 invalidCode（格式非法则 invalidHello），下一次开始 rateLimited。成功认证清零该地址错误次数；错误记录闲置 5 分钟后过期。此限制在服务进程内维护；不写用户设置。

## 控制

### cmd（安卓 → Mac）

| 字段 | 类型 | 含义 |
|---|---|---|
| action | String 枚举 | `playPause`、`next`、`prev`、`like`、`setCostPeriod` |
| trackKey | String? | 音乐控制必填，最近一条 music 中非空的 trackKey，原样回传；`setCostPeriod` 不带此字段 |
| period | String? | 仅 `setCostPeriod` 必填，枚举 `week` / `month` |

```json
{"type":"cmd","v":1,"action":"playPause","trackKey":"WyJmaXh0dXJlIiwibXVzaWMtcGxheWluZyJd"}
```

trackKey 是包含来源与歌曲身份的 opaque 字符串。Mac 先匹配当前身份，再调用 `NowPlayingStore.playPause/next/prev/toggleLike(expected:)`，复用 reducer 的核对；不匹配静默忽略。不发送命令回执；实际状态由后续 music 推送体现。`phase != track`、trackKey 为空时禁止控制，liked 为空时 like 不可用。

消费周期切换与歌曲身份无关，空闲或没有 music 时也可发送：

```json
{"type":"cmd","v":1,"action":"setCostPeriod","period":"month"}
```

Mac 在 `RemoteStateBridge` 将 `period` 写入 `SettingsStore.costPeriod`，复用 Mac 切换周期的订阅与统计流程；后续 `cost` 全量消息携带新周期与金额。安卓等待同周期消息后展示，不把旧周期数据换标题。非法/缺失 period、周期命令携带 trackKey、音乐命令缺失/空 trackKey 或携带 period 均拒绝。命令仍要求已配对认证，无额外回执。隔离测试实例只修改 MemoryBackend。

## 全量状态

### appearance

| 字段 | 类型 | 含义 |
|---|---|---|
| palette | Object | 下表，已解析「跟随系统」与自定义色，不让安卓再猜主题 |
| coverTint | String | `light` / `normal` / `strong`，对应淡 / 标准 / 浓 |
| musicMiddle | String | `none` / `lyrics` / `album` / `quota` / `beat`，歌名下面显示内容 |
| lyricsTranslation | Bool | 显示歌词翻译 |
| lyricsMode | Bool | Mac 当前歌词模式 |
| idleShowsQuota | Bool | 未播放时自动显示额度的设置 |
| fontScheme | String | `systemRounded` / `alimama`，系统圆体或阿里妈妈方圆体 |
| fontWeightAdjust | Double | 方圆体粗细调节，-3…3，步长 1 |
| fontBevel | Double | 方圆体圆角轴，1…100 |
| japaneseFont | String | 日文字体名：Hiragino Sans / Hiragino Mincho ProN / YuGothic / Klee |

palette：`name:String`（night/graphite/navy/ember/light 或 custom-…）、`isLight:Bool`；`colors:Object<String,String>` 必有 bg、text（已应用自定义主文字色）、text2、text3、panelTop、panelBottom、capsuleTop、capsuleBottom、ink、warn、playFill、playIcon、bottomShade、like、textOnCover，每个值为颜色 hex；`inkScale`、`glowWarm`、`glowCool`、`albumGlow`、`shadow`、`panelShadow` 均为 Double 无单位强度系数。`bottomShade` / `textOnCover` 的透明度已包含在 hex 中；其它绘制透明度照 Mac 的 Theme / CoverBackground 公式乘算。

```json
{"type":"appearance","v":1,"palette":{"name":"night","isLight":false,"colors":{"bg":"#07080AFF","text":"#F5F5F7FF","text2":"#9C9CA3FF","text3":"#6B6B72FF","panelTop":"#17181DFF","panelBottom":"#0E0F12FF","capsuleTop":"#1B1C22FF","capsuleBottom":"#111216FF","ink":"#FFFFFFFF","warn":"#FFC04DFF","playFill":"#FFFFFFFF","playIcon":"#111114FF","bottomShade":"#00000059","like":"#FF375FFF","textOnCover":"#F5F5F7AD"},"inkScale":1,"glowWarm":0.14,"glowCool":0.14,"albumGlow":1,"shadow":1,"panelShadow":0},"coverTint":"normal","musicMiddle":"lyrics","lyricsTranslation":false,"lyricsMode":false,"idleShowsQuota":false,"fontScheme":"alimama","fontWeightAdjust":0,"fontBevel":60,"japaneseFont":"Hiragino Sans"}
```

### music

| 字段 | 类型 | 含义 |
|---|---|---|
| phase | String | `idle` / `otherApp` / `track` |
| otherAppName? | String | phase=otherApp 时的应用显示名，其它状态省略 |
| title / artist / album / sourceName | String | 歌名 / 歌手 / 专辑 / 来源显示名，无数据为空串 |
| albumYear? / trackNo? | Int | 发行年份 / 专辑曲序，未知为空 |
| sourceDot | String | 来源圆点颜色 hex |
| elapsed | Double | 播放时间锚点处的已播放秒数 |
| elapsedAt | Double | 该锚点对应的 Unix 秒，可带小数 |
| playing | Bool | 是否正在播放 |
| playbackRate | Double | 播放速率，无单位，正常 1；只在 playing=true 时推进 |
| duration | Double | 总秒数，0 表示未知 |
| liked? | Bool | 喜欢状态，空表示不支持；false 是支持但未喜欢 |
| trackKey? | String | 歌曲与来源身份，不透明；无有效曲目为空 |
| palette | Object<String,String> | 封面取色 glow、glow2、progressStart、progressEnd 必有；accent2 可省略（没有第二强调色）；全部 hex |

```json
{"type":"music","v":1,"phase":"track","title":"海边的第七个夏天","artist":"林间 Lin Jian","album":"Slow Tide","albumYear":2024,"trackNo":3,"sourceName":"网易云音乐","sourceDot":"#E83A3AFF","elapsed":94,"elapsedAt":1790000000.125,"playing":true,"playbackRate":1,"duration":246,"liked":true,"trackKey":"WyJmaXh0dXJlIiwibXVzaWMtcGxheWluZyJd","palette":{"glow":"#FF8A5BFF","glow2":"#2E6E7AFF","progressStart":"#FF8A5BFF","progressEnd":"#F7C99BFF","accent2":"#3FA9B8FF"}}
```

进度：`value = playing ? elapsed + (当前 Unix 秒 - elapsedAt) * playbackRate : elapsed`；下限 0，duration>0 时上限 duration。安卓应考虑设备时钟差，收到后将锚点换算为本地单调时钟推进；协议没有时钟校准消息。Mac 的 `elapsedAt` 使用 TrackState 的原始同步时刻，不是发送时刻。idle/otherApp 下 elapsed、elapsedAt、rate 为 0，title/artist/album/sourceName 空串，playing=false，duration=0，trackKey/liked/年份/曲序省略，palette 为 neutral 色，sourceDot 为默认来源红。`currentLine` **不发送**，安卓按 `elapsed + 0.2` 找最后一个 `t <= elapsed+0.2` 的歌词；有歌词但尚未到第一句时与 Mac 一样显示第 0 句。

### lyrics

| 字段 | 类型 | 含义 |
|---|---|---|
| trackKey? | String | 对应歌曲；空表示无曲目并清空歌词 |
| lines | Array | 按 t 升序的全部歌词；无歌词为空数组 |
| lines[].t | Double | 从歌曲开头计的秒数 |
| lines[].text | String | 原文 |
| lines[].tr? | String | 翻译，未知为空 |

```json
{"type":"lyrics","v":1,"trackKey":"WyJmaXh0dXJlIiwibXVzaWMtcGxheWluZyJd","lines":[{"t":60,"text":"潮が引いていく頃","tr":"潮水退去的时候"},{"t":72,"text":"僕はまだ同じ場所に"}]}
```

### artwork

| 字段 | 类型 | 含义 |
|---|---|---|
| trackKey? | String | 对应歌曲；空表示清空资源 |
| coverJPEG? | String | 原始 JPEG 字节的标准 base64，无 data: 前缀；像素最长边 ≤640，质量 0.85，无图为空 |
| backdropPNG? | String | Mac 已经算好的 CoverBackdrop 小图 PNG 的 base64，最长边约 96px；无图为空 |
| backdropLuminance? | Double | 背景平均亮度 0…1；与 backdropPNG 一起用于遮罩，未算出为空 |

以下是**无图阶段的完整有效消息**；有图时两个字符串分别是实际 JPEG / PNG 的完整 base64，不能发送省略号或图片 URL。

```json
{"type":"artwork","v":1,"trackKey":"WyJmaXh0dXJlIiwibXVzaWMtcGxheWluZyJd","coverJPEG":null,"backdropPNG":null,"backdropLuminance":null}
```

安卓不重复模糊 PNG；按 Mac `CoverBackground` 的取色、`CoverTint.overlay` 与 palette 深浅叠遮罩。改变 coverTint 会产生新背景，即使 trackKey 相同也需替换。

### quota

数据来自 `quota.vm(selected:titles:showUsed:now:)`，已经应用显示项顺序、最多 6 项/每来源最多 4 项、档位覆盖和不可用判定。

| 字段 | 类型 | 含义 |
|---|---|---|
| status | String | `ok` / `unavailable`；ok 时 cards 也可以为空（未选择显示项） |
| reason? | String | unavailable 的完整页面提示文案 |
| cards | Array | 按展示顺序的卡片，下表 |
| updatedMinutes? | Int | 最近总更新时间距 now 的分钟数，未取得为空 |
| updatedAt? | Double | snapshot.generatedAt 的 Unix 秒 |
| providerUpdatedAt | Object<String,Double> | 各来源最后成功更新时间，键是 Claude / Codex |
| staleAfter | Double | 来源数据过期阈值，秒（max(900,刷新间隔秒×3)） |
| stale | Object<String,Int> | 过期来源 → 距今分钟，-1 表示未知；没有过期则 {} |
| problems | Object<String,String> | 需显示的来源问题短句，可能与保留的旧卡片并存 |
| plans | Object<String,String> | 来源 → 订阅档位牌子（例如 Max 20x / Pro），无档位可无该键 |
| showUsed | Bool | true 显示已用，false 显示剩余 |
| now | Double | VM 计算时刻，Unix 秒 |

cards 每项：`id:String`（稳定项 ID）、`provider:String`（Claude/Codex）、`title:String`、`kind:String`（percent/balance/missing）、`colors:[String]`（正好两个 hex，顺序与 QuotaColors 的 c1/c2 一致）。条件字段均可为空：`used:Double?`（已用百分数，0…100，percent 时有效）、`windowMinutes:Double?`（周期长度分钟）、`resetsAt:Double?`（重置 Unix 秒）、`amount:Double?`（balance 金额/积分）、`unit:String?`（其单位）。missing 不带数值；percent 可以没有窗口/重置时间，此时不算偏快。

```json
{"type":"quota","v":1,"status":"ok","cards":[{"id":"claude.weekly","provider":"Claude","title":"每周","kind":"percent","used":40,"windowMinutes":10080,"resetsAt":1790481600,"colors":["#FF5A36FF","#FF9A6EFF"]},{"id":"codex.credits","provider":"Codex","title":"Credits","kind":"balance","amount":0,"unit":"credits","colors":["#E8B64CFF","#F7D98AFF"]},{"id":"codex.weekly","provider":"Codex","title":"每周","kind":"missing","colors":["#2F7BFFFF","#64D2FFFF"]}],"updatedMinutes":2,"updatedAt":1790297880,"providerUpdatedAt":{"Claude":1790297880},"staleAfter":900,"stale":{},"problems":{"Codex":"命令行未登录"},"plans":{"Claude":"Max 20x","Codex":"Pro"},"showUsed":false,"now":1790298000}
```

剩余 `clamp(100-used,0,100)`。若窗口>0 且 resetsAt>now，按时间应剩 `clamp((resetsAt-now)/60/windowMinutes,0,1)*100`；应剩减实际剩余 **>5** 为偏快。resetsAt<=now 显示「已过重置时间」，不判断偏快。stale 的来源整块降饱和，problems 文字不能被成功卡片覆盖。全不可用示例：

```json
{"type":"quota","v":1,"status":"unavailable","reason":"正在读取额度…","cards":[],"providerUpdatedAt":{},"staleAfter":900,"stale":{},"problems":{},"plans":{},"showUsed":false,"now":1790298000}
```

### cost

数据来自 `CostStore.result(at:)`，和 Mac 副屏、设置页是同一份整轮数完的结果，经 `CostVM.make` 分组排名；金额是本机会话按 API 价格的美元折算，不是订阅账单。

只有三种状态，不发数到一半的金额：

| 状态 | scanning | providers | days / dayLabels | updatedMinutes / updatedAt |
|---|---|---|---|---|
| 正在统计 | true | [] | [] | 不带 |
| 数完，有金额 | false | 有内容 | 对齐 | 有 |
| 数完，没有记录 | false | [] | [] | 有 |

- 正在统计：启动后还没数完、换了记录文件夹、换了系统时区、过了零点还没重新数完。平时后台重新数时照发上一份结果，`scanning` 仍是 false。
- 协议没有「没读到」的写法：Claude 或 Codex 有记录没读到时也发「正在统计」，不发偏低的金额；这两家都没有记录、Antigravity 又没读到时也一样。要发的任何一天或合计，只有查不到价格的用量、算不出一分钱时，整条也发「正在统计」，不发成 0，也不单独去掉那一家。和 Mac 写「—」用的是同一个判断（`Spend.known`）；Mac 写得出数的，手机收到同一个数。

| 字段 | 类型 | 含义 |
|---|---|---|
| providers | Array | 来源卡片，保留显示顺序；正在统计或没有记录时 [] |
| providers[].name | String | Claude / Codex |
| providers[].models | Array | 按金额降序，最多 4 项，多余合为「其他」 |
| models[].id / name | String | 模型稳定 ID / 显示名 |
| models[].usd | Double | 美元折算，无货币符号 |
| models[].tokens | Int | 该模型总 token 数，不是千/百万单位 |
| models[].colors | Array<String> | 两个 hex，顺序与 CostVM colors.0 / colors.1 一致 |
| providers[].daily | Array<Double> | 从周期开始到今天每天的美元折算金额，含零日；与 days/dayLabels 对齐 |
| providers[].total | Double | models[].usd 总和，美元 |
| period | String | `week`（近7天） / `month`（本月到今天），跟随 Mac 当前选项 |
| days | Array<Int> | Mac 系统时区的 YYYYMMDD 日期键，完整数组；无数据 [] |
| dayLabels | Array<String> | 与 daily/days 一一对应，空字符串表示该日不标字；末项「今天」 |
| updatedMinutes? | Int | 这份结果数完距 now 的分钟数；正在统计时不带 |
| updatedAt? | Double | 这份结果数完的时刻，Unix 秒；正在统计时不带 |
| scanning | Bool | 还没有能显示的结果时 true，此时不带任何金额 |
| now | Double | VM 计算时刻 Unix 秒 |

```json
{"type":"cost","v":1,"providers":[{"name":"Claude","models":[{"id":"opus55","name":"Opus 5.5","usd":1.25,"tokens":123000,"colors":["#FF5A36FF","#FF9A6EFF"]}],"daily":[0,0,0,0,0,0,1.25],"total":1.25}],"period":"week","days":[20260919,20260920,20260921,20260922,20260923,20260924,20260925],"dayLabels":["周六","周日","周一","周二","周三","周四","今天"],"updatedMinutes":2,"updatedAt":1790297880,"scanning":false,"now":1790298000}
{"type":"cost","v":1,"providers":[],"period":"week","days":[],"dayLabels":[],"scanning":true,"now":1790298000}
```

## 调试

正常运行默认 `remoteEnabled=false`，不监听、不广播。只有设置新增加的 remoteEnabled / remotePairingCode / remoteDevices 三个持久键由此模块写入，remoteDevices 的值为 Codable JSON Data。

隔离服务实例：

```bash
REVERIE_REMOTE_TEST=1 app/Reverie.app/Contents/MacOS/Reverie
```

此入口使用 MemoryBackend，强制开启、固定配对码 `000000`，在 AppKit/单实例锁之前运行；不启副屏、不起 stream、不清其它实例 stream、不驱逐窗口、不启动额度 CLI/消费扫描，不读写 `com.local.reverie` 的 UserDefaults。音乐/额度/消费是固定测试数据，artwork 可为空。cmd 匹配固定曲目时仅 NSLog `Remote test cmd received action=playPause (no playback side effects)`，不控制真实播放。测试 token 仅在测试进程内有效，退出即失效。不要把测试实例当正式数据源。

```bash
swift scripts/remote-probe.swift 127.0.0.1 47800 --code 000000
swift scripts/remote-probe.swift 127.0.0.1 47800 --code 000000 --cmd playPause
swift scripts/remote-probe.swift 127.0.0.1 47800 --token <之前收到的token>
swift scripts/remote-probe.swift 127.0.0.1 47800 --code 999999
bash app/test.sh remote
```

probe 默认打印前 7 条（welcome + 六类），`--count N` 改条数，`--timeout 秒` 默认 20；reject 退出码 3，连接/解析/超时错误退出码 2，成功退出码 0。`--cmd` 在收到 music 后自动回传 trackKey，`--track-key 值` 可测试过期身份。可用 `--save-token /临时路径` 把首次 token 以 0600 权限写到指定文件，之后 `--token-file /临时路径` 重连，避免终端直接打印凭证。退出后清理自测 token 文件。

受限编译环境可在 swift 命令前设置 `CLANG_MODULE_CACHE_PATH="$PWD/app/.build/module-cache" SWIFT_MODULE_CACHE_PATH="$PWD/app/.build/swift-module-cache"`，不改变协议行为。测试进程只写标准输出/标准错误，不另建用户日志文件。

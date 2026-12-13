# 任务书 T-A1：Mac 端局域网推送服务（给 Codex）

先读：`docs/android/方案.md`、`CLAUDE.md`、`docs/模块地图.md`。

## 只做这件事

在 Reverie（macOS，SwiftUI，Swift 6.4）里加一个局域网 WebSocket 服务，把音乐、额度、消费、外观设置实时推给安卓 App，并接收安卓发来的控制命令。

## 要求

1. 新目录 `app/Sources/Remote/`：
   - `RemoteProtocol.swift`：第一行 `// reverie:logic`，只依赖 Foundation。所有消息的 Codable 结构、编码解码、配对码 / token 校验、私有地址判断。
   - `RemoteServer.swift`：Network.framework 的 `NWListener` + `NWProtocolWebSocket.Options`，端口 47800（被占用就递增试到 47809，实际端口写进 Bonjour TXT `port`），Bonjour 类型 `_reverie._tcp`；多客户端；心跳 15 秒 ping，60 秒无响应断开。
2. 消息（JSON，每条带 `"type"` 和 `"v":1`）。字段名、类型、单位、可空性全部写进 `docs/android/protocol.md`，安卓端只照这份文档实现，所以文档必须完整、带每种消息的示例：
   - 安卓→Mac：`hello{code?|token?, device}`；`cmd{action: playPause|next|prev|like, trackKey}`（trackKey 对不上当前歌就忽略，复用 `NowPlayingStore` 现有的核对）。
   - Mac→安卓：`welcome{token?, macName}`；`reject{reason}`；`appearance`（配色 Palette 解析后的实际颜色值 hex、是否浅色、封面底色浓淡、歌名下面显示什么、歌词翻译开关、字体方案及粗细圆角）；`music`（MusicVM 里显示要用的全部字段：phase、title、artist、album、albumYear、trackNo、sourceName、elapsed + elapsedAt(unix 秒，Double) + playing + playbackRate、duration、liked、trackKey、palette 各色 hex、currentLine 不发由安卓按时间算）；`lyrics{trackKey, lines:[{t,text,tr}]}`（每首一次）；`artwork{trackKey, coverJPEG(base64, 最长边≤640), backdropPNG(base64, Mac 已算好的 CoverBackdrop 小图), backdropLuminance}`（每首一次，拿到高清图后可再发一次）；`quota`（QuotaPage 显示要用的完整数据，按 `quota.vm(...)` 的结果编码，含 plan 牌子、各卡片、重置时间 unix 秒、偏快判断要用的窗口长度、更新时间、过期/不可用状态）；`cost`（CostVM 的完整数据，含 7 天/本月当前选项与按天数组和日期标签）。
   - 新连接配对成功后立刻发一遍全量（appearance、music、lyrics、artwork、quota、cost），之后有变化才发，同类消息 100ms 内合并。
3. 设置：`SettingsStore` 加 `remoteEnabled`（默认 false）、`remotePairingCode`（6 位数字，首次随机生成）、`remoteDevices`（[{name, tokenSHA256, pairedAt, lastSeen}]，token 只存 SHA-256）。设置窗口里在现有分栏中加「安卓副屏」一栏：开关、配对码 + 重新生成、本机 IP 与端口、设备列表与移除、连接中的设备数。照现有分栏的写法和图标风格。
4. `AppDelegate` 里接线：`remoteEnabled` 开 → 启动服务，关 → 停止并断开所有连接。总开关关着时不监听、不广播。
5. 只接受私有地址和回环；配对码连续错 5 次，该地址 5 分钟内拒绝。
6. 测试：`app/Tests/` 加 `RemoteProtocolTests`（编码解码往返、hello 校验、私有地址判断、token 哈希），接进 `app/test.sh`。
7. 自测客户端 `scripts/remote-probe.swift`：`swift scripts/remote-probe.swift [host] [port] --code 123456` 或 `--token ...`，连上后打印收到的前 N 条消息类型和关键字段，`--cmd playPause` 发一条命令。
8. 更新 `docs/模块地图.md`（加 Remote 一节：入口、接口、怎么只测这块、规矩）和 `CHANGELOG.md`（最上面加一条，中文，写实际验证结果）。

## 不许做

- 不改现有三页的界面和行为；`remoteEnabled` 关着时 App 行为与现在完全一样。
- 不动 `AGENTS.md`、`CLAUDE.md`（工作区里它们有别人的未提交改动），不动 `android/`。
- 不部署到 /Applications，不提交 git，不改用户的 UserDefaults（`com.local.reverie`）里已有的键；测试用临时 suite 并在结束时删除。
- 不加第三方依赖。

## 完成判据（全部要在报告里给出实际命令和输出摘要）

- `bash app/build.sh` 成功；`bash app/test.sh` 全部通过（写出每组结果）。
- 用 `REVERIE_SNAPSHOT` 出一张 quota 和 music fixture 图，确认界面没变（和改动前同参数出图逐字节比较，列出比较结果）。
- 起一个开着服务的实例（可用环境变量 `REVERIE_REMOTE_TEST=1` 强制开启并用固定配对码 `000000`、且不碰用户设置；这个开关要写进 protocol.md 的「调试」节。用户正在用的 Reverie 一直在跑：测试实例必须像 `REVERIE_SNAPSHOT` 那样不拿单实例锁、不起副屏面板、不清理别的实例的 stream、不驱逐窗口，可以用 fixture 数据代替实时数据），用 `remote-probe.swift` 配对成功并收到全量 6 类消息，打印出来；错误码被拒；`--cmd playPause` 被 Mac 收到（日志里能看到，不要求真的控制播放）。
- 报告列出新增 / 修改的每个文件。

时间上限 2 小时；卡住超过 30 分钟就停下，写清卡在哪、试过什么。

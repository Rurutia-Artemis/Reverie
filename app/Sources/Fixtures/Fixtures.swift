import SwiftUI
import AppKit

/// 确定性快照用的固定数据：固定时钟、程序画的封面、内存里的设置。
/// fixture 模式不联网、不读网易云数据库、不问 Claude Code / Codex 命令行、不请求权限、不启动适配器与驱逐器、不上屏。
enum FixtureScene: String, CaseIterable {
    case layoutStudio = "layout-studio"
    case settingsStudio = "settings-studio"
    case settingsAppearance = "settings-appearance"
    case settingsAccounts = "settings-accounts"
    case settingsMusic = "settings-music"
    case settingsQuota = "settings-quota"
    case settingsScreen = "settings-screen"

    var settingsPane: SettingsPane? {
        switch self {
        case .layoutStudio, .settingsStudio: .studio
        case .settingsAppearance: .appearance
        case .settingsAccounts: .account
        case .settingsMusic: .music
        case .settingsQuota: .quota
        case .settingsScreen: .screen
        default: nil
        }
    }
    case musicPlaying = "music-playing"
    case musicPaused = "music-paused"
    case musicIdle = "music-idle"
    case musicLyrics = "music-lyrics"
    case musicTranslation = "music-translation"
    case musicTranslationLyrics = "music-translation-lyrics"
    case musicOther = "music-other"
    // 整屏时钟「天色」的三个时刻；配 REVERIE_SNAPSHOT_SIZE 出四种比例，REVERIE_CLOCK=HH:mm 可看任意时刻。
    case clockDay = "clock-1008"
    case clockDusk = "clock-1742"
    case clockNight = "clock-2215"
    case musicNoLyrics = "music-nolyrics"
    case quotaCN = "quota-cn"
    case quotaDesign = "quota-design"
    case quotaLive = "quota-live"
    case quotaBusy = "quota-busy"
    case quota1 = "quota-1"
    case quota4 = "quota-4"
    case quota6 = "quota-6"
    case quota0 = "quota-0"
    case quotaMissing = "quota-missing"
    case quotaStale = "quota-stale"
    case quotaUnavailable = "quota-unavailable"
    case quotaCodex2 = "quota-codex2"
    case quotaAlert = "quota-alert"
    case quotaLow = "quota-low"
    case quotaFull = "quota-full"
    case costDesign = "cost-design"
    case costMonth = "cost-month"
    case costZero = "cost-zero"
}

enum Fixtures {
    /// REVERIE_COVER=framed 出留边封面的图。
    /// REVERIE_COST_STYLE=ring|rank|trend 出各消费样式的图。
    static var costStyle: CostStyle { ProcessInfo.processInfo.environment["REVERIE_COST_STYLE"].flatMap(CostStyle.init(rawValue:)) ?? .ring }
    static var coverStyle: CoverStyle { ProcessInfo.processInfo.environment["REVERIE_COVER"].flatMap(CoverStyle.init(rawValue:)) ?? .fullBleed }
    /// 2026-09-25 周五 10:00 JST
    static let now = Date(timeIntervalSince1970: 1_790_298_000)

    /// 整屏时钟的固定图各自的时刻；其他场景一律是 `now`。
    static func clock(_ scene: FixtureScene) -> Date {
        let at: String? = switch scene {
        case .clockDay: "10:08"
        case .clockDusk: "17:42"
        case .clockNight: "22:15"
        default: ProcessInfo.processInfo.environment["REVERIE_CLOCK"]
        }
        let p = (at ?? "").split(separator: ":").compactMap { Double($0) }
        return p.count == 2 ? now.addingTimeInterval((p[0] - 10) * 3600 + p[1] * 60) : now
    }

    static let palette = AlbumPalette(glow: Color(hex: 0xFF8A5B), glow2: Color(hex: 0x2E6E7A),
                                      progressStart: Color(hex: 0xFF8A5B), progressEnd: Color(hex: 0xF7C99B), accent2: Color(hex: 0x3FA9B8))

    static let lyrics: [LyricLine] = [
        LyricLine(time: 60, text: "潮水退去的时候"),
        LyricLine(time: 72, text: "我还站在原来的地方"),
        LyricLine(time: 88, text: "风把第七个夏天吹得很远"),
        LyricLine(time: 101, text: "远到听不见你的回答"),
        LyricLine(time: 115, text: "只剩下海和灯塔"),
    ]

    /// 外文歌 + 网易云翻译（歌词是为 fixture 写的，不是真实歌曲）。
    static let translated: [LyricLine] = [
        LyricLine(time: 60, text: "潮が引いていく頃", translation: "潮水退去的时候"),
        LyricLine(time: 72, text: "僕はまだ同じ場所に", translation: "我还站在原来的地方"),
        LyricLine(time: 88, text: "七度目の夏を風が運んでいく", translation: "风把第七个夏天吹得很远"),
        LyricLine(time: 101, text: "君の返事が聞こえないほど遠く", translation: "远到听不见你的回答"),
        LyricLine(time: 115, text: "残ったのは海と灯台だけ", translation: "只剩下海和灯塔"),
    ]

    @MainActor static let cover: NSImage? = {
        let r = ImageRenderer(content: FixtureCoverArt().frame(width: 1024, height: 1024))
        r.scale = 1
        return r.nsImage
    }()

    @MainActor static func music(_ scene: FixtureScene) -> MusicVM {
        var vm = MusicVM()
        vm.now = now
        vm.now = clock(scene)
        switch scene {
        case .musicIdle, .clockDay, .clockDusk, .clockNight: vm.phase = .idle; return vm
        case .musicOther: vm.phase = .otherApp(name: "Safari"); return vm
        default: break
        }
        vm.phase = .track
        let env = ProcessInfo.processInfo.environment       // 出图时可换歌名、歌手，查长标题排版
        vm.title = env["REVERIE_TITLE"] ?? "海边的第七个夏天"
        vm.artist = env["REVERIE_ARTIST"] ?? "林间 Lin Jian"
        vm.album = "Slow Tide"
        vm.albumYear = 2024
        vm.trackNo = 3
        vm.sourceName = L("网易云音乐", "NetEase Cloud Music")
        vm.sourceDot = Color(hex: 0xE83A3A)
        vm.elapsed = 94
        vm.duration = 246
        vm.playing = scene != .musicPaused
        // REVERIE_COVER=图片路径 时用真实封面出图（查封面取色和背景）。
        let art = env["REVERIE_COVER"].flatMap { NSImage(contentsOfFile: $0) } ?? cover
        if let t = env["REVERIE_TINT"].flatMap(CoverTint.init(rawValue:)) { CoverTint.current = t }   // 出图时指定封面色浓淡
        vm.artwork = art
        vm.backdrop = art.flatMap(CoverBackdrop.make)
        vm.palette = palette
        if let a = art, env["REVERIE_COVER"] != nil { vm.palette = AlbumPaletteExtractor.extract(a) ?? palette }
        vm.lyrics = scene == .musicTranslation || scene == .musicTranslationLyrics ? translated : (scene == .musicNoLyrics ? [] : lyrics)
        vm.currentLine = 2
        return vm
    }

    private static func pct(_ id: String, _ provider: String, _ title: String, used: Double, window: Double, resetIn minutes: Double) -> QuotaCard {
        QuotaCard(id: id, provider: provider, title: title,
                  value: .percent(used: used, windowMinutes: window, resetsAt: now.addingTimeInterval(minutes * 60)))
    }
    static let claude5h = pct("claude.fiveHour", "Claude", L("5 小时", "5 hours"), used: 25, window: 300, resetIn: 102)
    static let claudeWeek = pct("claude.weekly", "Claude", L("每周", "Weekly"), used: 40, window: 10080, resetIn: 3060)
    static let claudeFable = pct("claude.row.fable", "Claude", L("Fable 每周", "Fable weekly"), used: 78, window: 10080, resetIn: 3060)
    static let codexWeek = pct("codex.weekly", "Codex", L("每周", "Weekly"), used: 31, window: 10080, resetIn: 5230)
    static let codex5h = pct("codex.fiveHour", "Codex", L("5 小时", "5 hours"), used: 52, window: 300, resetIn: 185)
    static let codex5hMissing = QuotaCard(id: "codex.fiveHour", provider: "Codex", title: L("5 小时", "5 hours"), value: .missing)
    static let codexReview = QuotaCard(id: "codex.codeReview", provider: "Codex", title: L("代码审查", "Code review"), value: .percent(used: 35, windowMinutes: nil, resetsAt: nil))
    static let codex5hFast = pct("codex.fiveHour", "Codex", L("5 小时", "5 hours"), used: 52, window: 300, resetIn: 185)
    static let ag5h = pct("antigravity.fiveHour", "Antigravity", L("5 小时", "5 hours"), used: 18, window: 300, resetIn: 130)
    static let agWeek = pct("antigravity.weekly", "Antigravity", L("每周", "Weekly"), used: 46, window: 10080, resetIn: 4020)
    static let codexCredits = QuotaCard(id: "codex.credits", provider: "Codex", title: "Credits", value: .balance(amount: 61386, unit: L("余额", "Balance")))
    static let codexResets = QuotaCard(id: "codex.resets", provider: "Codex", title: L("重置", "Resets"), value: .balance(amount: 1, unit: L("可用次数", "Available")))

    /// 消费页设计稿用的示意数字（不是真实花费）。
    /// REVERIE_COST_STATE=counting|unread|unpriced|empty 看没有金额时的样子：还没数完、Codex 没读到、Codex 只有查不到价格的用量、一条记录也没有。
    enum CostState: String { case counting, unread, unpriced, empty }
    private static let costState = ProcessInfo.processInfo.environment["REVERIE_COST_STATE"].flatMap(CostState.init(rawValue:))

    static func cost(month: Bool = false, state: CostState? = costState) -> CostVM {
        if state == .counting { return .make(nil, period: month ? .month : .week, now: now) }
        var vm = CostVM()
        if state == .empty { vm.period = month ? .month : .week; vm.now = now; return vm }
        vm.now = now
        vm.updatedMinutes = 2
        vm.period = month ? .month : .week
        vm.weekChange = 0.12
        // REVERIE_COST_SCALE=30 把示意金额整体放大，用来看大金额会不会挤。
        let k = ProcessInfo.processInfo.environment["REVERIE_COST_SCALE"].flatMap(Double.init) ?? 1
        vm.dayLabels = CostVM.labels(for: Array(20260919...20260925), period: .week)
        vm.providers = [
            .init(name: "Claude", models: [
                .init(id: "opus56", name: "Opus 5.6", usd: 186.4 * k, tokens: 41_200_000, colors: (Color(hex: 0xFF5A36), Color(hex: 0xFF9A6E))),
                .init(id: "sonnet56", name: "Sonnet 5.6", usd: 92.7 * k, tokens: 58_900_000, colors: (Color(hex: 0xFF9500), Color(hex: 0xFFC862))),
                .init(id: "opus55", name: "Opus 5.5", usd: 78.3 * k, tokens: 21_600_000, colors: (Color(hex: 0xE0785A), Color(hex: 0xF4B299))),
                .init(id: "fable52", name: "Fable 5.2", usd: 54.9 * k, tokens: 12_400_000, colors: (Color(hex: 0xFF2D6F), Color(hex: 0xFF7AA2))),
            ], daily: [48 * k, 61 * k, 52 * k, 70 * k, 66 * k, 74 * k, 41.3 * k]),
            .init(name: "Codex", models: [
                .init(id: "astra", name: "GPT-6.3 Astra", usd: 61.2 * k, tokens: 24_300_000, colors: (Color(hex: 0x2F7BFF), Color(hex: 0x64D2FF))),
                .init(id: "luna56", name: "GPT-5.6 Luna", usd: 17.8 * k, tokens: 9_100_000, colors: (Color(hex: 0x5E5CE6), Color(hex: 0xA5A3FF))),
                .init(id: "luna6", name: "GPT-6 Luna", usd: 10.4 * k, tokens: 5_200_000, colors: (Color(hex: 0x1FCF94), Color(hex: 0x7CF2C8))),
                .init(id: "other", name: L("其他", "Other"), usd: 6.9 * k, tokens: 3_800_000, colors: (Color(hex: 0x14B8C8), Color(hex: 0x7EE8F0))),
            ], daily: [9 * k, 16 * k, 12 * k, 18 * k, 14 * k, 17 * k, 10.3 * k]),
            .init(name: "Antigravity", models: [
                .init(id: "neon", name: "Gemini 4 Neon", usd: 12.6 * k, tokens: 26_100_000, colors: (Color(hex: 0x7B5CFF), Color(hex: 0xB59CFF))),
                .init(id: "flashlite", name: "Gemini 3.5 Flash Lite", usd: 0.4 * k, tokens: 900_000, colors: (Color(hex: 0xC15CF0), Color(hex: 0xE6A6FF))),
            ], daily: [0.4 * k, 0.8 * k, 0.6 * k, 1.0 * k, 4.2 * k, 3.4 * k, 2.6 * k]),
        ]
        if month {
            // 本月 1–25 日（REVERIE_COST_DAYS=3 看月初）：金额按 7 天的比例放大，每天的起伏是固定的示意数。
            let n = min(25, max(1, ProcessInfo.processInfo.environment["REVERIE_COST_DAYS"].flatMap(Int.init) ?? 25))
            vm.dayLabels = CostVM.labels(for: Array(20260901...(20260900 + n)), period: .month)
            let wave: [Double] = Array([0.35, 0.5, 0.42, 0.6, 0.3, 0.25, 0.55, 0.62, 0.48, 0.7, 0.66, 0.4, 0.32, 0.58, 0.74, 0.69, 0.52, 0.81, 0.77, 0.44, 0.38, 0.72, 0.86, 0.9, 0.45].prefix(n))
            vm.providers = vm.providers.map { p in
                let f = p.name == "Claude" ? 3.67 : 3.47
                let top = p.name == "Claude" ? 92.0 : 23.0
                return .init(name: p.name, models: p.models.map { .init(id: $0.id, name: $0.name, usd: $0.usd * f, tokens: Int(Double($0.tokens) * f), colors: $0.colors) },
                             daily: wave.enumerated().map { i, w in i == wave.count - 1 ? p.daily.last ?? 0 : w * top * k })
            }
        }
        if state == .unread || state == .unpriced {
            let lost = state == .unread ? Spend(unread: true) : Spend(unpriced: 2)
            vm.unreadSources = state == .unread ? [.codex] : []; vm.weekChange = nil
            vm.providers = vm.providers.map { $0.name == "Codex" ? .init(name: $0.name, models: [], days: $0.days.map { _ in lost }) : $0 }
        }
        return vm
    }

    static func quota(_ scene: FixtureScene) -> QuotaVM {
        var vm = QuotaVM()
        vm.now = now
        vm.updatedMinutes = 2
        vm.plans = ["Claude": "Ultra", "Codex": "Pro", "Antigravity": "Ultra"]
        let design = [claudeWeek, claudeFable, codexWeek, ag5h, agWeek]
        switch scene {
        case .quotaCN:
            let deepseek = QuotaCard(id: "deepseek.balance", provider: QuotaStore.providerName(.deepseek),
                                     title: L("账户余额", "Account balance"), value: .balance(amount: 128.5, unit: "CNY"))
            vm.cards = [deepseek,
                        pct("zai.weekly", QuotaStore.providerName(.zai), L("每周", "Weekly"), used: 28, window: 10080, resetIn: 3630),
                        pct("kimi.weekly", QuotaStore.providerName(.kimi), L("每周", "Weekly"), used: 41, window: 10080, resetIn: 3200),
                        pct("kimi.fiveHour", QuotaStore.providerName(.kimi), L("5 小时", "5 hours"), used: 54, window: 300, resetIn: 158),
                        pct("alibaba.weekly", QuotaStore.providerName(.alibaba), L("每周", "Weekly"), used: 19, window: 10080, resetIn: 4100),
                        pct("alibaba.fiveHour", QuotaStore.providerName(.alibaba), L("5 小时", "5 hours"), used: 32, window: 300, resetIn: 165)]
            vm.plans = [QuotaStore.providerName(.zai): "GLM Coding", QuotaStore.providerName(.kimi): "Pro",
                        QuotaStore.providerName(.alibaba): L("编程套餐", "Coding Plan")]
        case .quota1: vm.cards = [claudeWeek]
        case .quotaLive: vm.cards = [claude5h, claudeWeek, claudeFable, codexWeek]   // 2026-09-25 实际：Codex Pro 只有每周
        case .quotaBusy:    // 2026-09-27 实际：刚重置完一周，每周和 Fable 都偏快，两行都带小牌
            vm.cards = [pct("claude.fiveHour", "Claude", L("5 小时", "5 hours"), used: 71, window: 300, resetIn: 91),
                        pct("claude.weekly", "Claude", L("每周", "Weekly"), used: 13, window: 10080, resetIn: 9900),
                        pct("claude.row.claude-weekly-scoped-fable", "Claude", L("Fable 每周", "Fable weekly"), used: 20, window: 10080, resetIn: 9900),
                        pct("codex.weekly", "Codex", L("每周", "Weekly"), used: 5, window: 10080, resetIn: 9840)]
        case .quota4: vm.cards = [claude5h, claudeWeek, codexWeek, codexCredits]
        case .quota6: vm.cards = [claude5h, claudeWeek, claudeFable, codexWeek, codex5h, codexReview]
        case .quota0: vm.cards = []
        case .quotaMissing:
            vm.cards = [claude5h, codex5hMissing]
            vm.problems = ["Codex": Copy.u1_t]
        case .quotaStale:
            vm.cards = [claude5h, claudeWeek, claudeFable, codexWeek, codex5hMissing]
            vm.stale = ["Claude": 570]
        case .quotaUnavailable: vm.status = .unavailable(L("Claude Code 命令行没有登录，在终端运行 claude auth login\nCodex 额度暂时没取到，稍后自动重试", "Claude Code is not signed in. Run in Terminal: claude auth login\nCouldn't read Codex limits; retrying soon"))
        case .quotaCodex2: vm.cards = [claudeWeek, claudeFable, codexWeek, codex5hFast, ag5h, agWeek]
        case .quotaFull:    // 不设总数上限：三个来源 8 项，含 Codex 积分和重置
            vm.cards = [claude5h, claudeWeek, claudeFable, codexWeek, codexCredits, codexResets, ag5h, agWeek]
        case .quotaLow:     // 5 小时、Fable 每周都剩不到 10%：圆环中间每 10 秒和每周轮换
            vm.cards = [claudeWeek, pct("claude.row.fable", "Claude", L("Fable 每周", "Fable weekly"), used: 93, window: 10080, resetIn: 3060), codexWeek,
                        pct("antigravity.fiveHour", "Antigravity", L("5 小时", "5 hours"), used: 94, window: 300, resetIn: 130), agWeek]
        case .quotaAlert:
            vm.cards = [claudeWeek, claudeFable, codexWeek, ag5h, agWeek]
            vm.stale = ["Claude": 15, "Antigravity": 15]
            vm.problems = ["Codex": Copy.u1_t]
        default: vm.cards = design.flatMap { $0.id == "codex.weekly" ? [$0, codexCredits] : [$0] }   // 默认示例：Codex 每周 + 积分
        }
        return vm
    }
}

/// 程序画的封面：海边日落（不用真实专辑图）。
struct FixtureCoverArt: View {
    var body: some View {
        GeometryReader { g in
            let w = g.size.width, h = g.size.height
            ZStack(alignment: .top) {
                LinearGradient(colors: [Color(hex: 0x173F4B), Color(hex: 0x3D7A80), Color(hex: 0xE9875E), Color(hex: 0xF5CFA0)],
                               startPoint: .top, endPoint: UnitPoint(x: 0.5, y: 0.62))
                Circle().fill(Color(hex: 0xFFE7C2))
                    .frame(width: w * 0.30, height: w * 0.30)
                    .position(x: w * 0.5, y: h * 0.56)
                    .shadow(color: Color(hex: 0xFFD49A, 0.8), radius: w * 0.06)
                VStack(spacing: 0) {
                    Spacer()
                    ZStack(alignment: .top) {
                        LinearGradient(colors: [Color(hex: 0x21505A), Color(hex: 0x0D2830)], startPoint: .top, endPoint: .bottom)
                        VStack(spacing: h * 0.028) {
                            ForEach(0..<6, id: \.self) { i in
                                Capsule().fill(Color(hex: 0xFFD9A8, 0.55 - Double(i) * 0.08))
                                    .frame(width: w * (0.26 - CGFloat(i) * 0.03), height: max(1.5, h * 0.006))
                            }
                        }
                        .padding(.top, h * 0.03)
                    }
                    .frame(height: h * 0.38)
                }
                Text("SLOW TIDE")
                    .font(.system(size: w * 0.045, weight: .semibold, design: .serif))
                    .tracking(w * 0.012)
                    .foregroundStyle(Color(hex: 0xFFF4E4, 0.9))
                    .padding(.top, h * 0.07)
            }
        }
    }
}

enum FixtureRenderer {
    /// REVERIE_WIDGETS="weather:0,0,2,2;focusTimer:2,0,1,1"：只画点名的积木（列,行,占几列,占几行），用来逐块看样子和拼宣传图。
    private static func namedWidgets() -> [BoardWidget]? {
        ProcessInfo.processInfo.environment["REVERIE_WIDGETS"]?.split(separator: ";").compactMap { item in
            let parts = item.split(separator: ":"), n = parts.last?.split(separator: ",").compactMap { Int($0) } ?? []
            guard parts.count == 2, n.count == 4, let kind = WidgetKind(rawValue: String(parts[0])) else { return nil }
            return BoardWidget(id: String(item), kind: kind, surface: kind.defaultSurface,
                               slot: GridSlot(col: n[0], row: n[1], colSpan: n[2], rowSpan: n[3]))
        }
    }

    /// 渲染一个场景到 PNG（2x），返回是否成功。
    @MainActor static func render(_ scene: FixtureScene, to path: String, size: CGSize = Stage.canvas,
                                  preset: BoardPreset = .auto, scale: CGFloat = 2) -> Bool {
        let prevCostTZ = CostParse.timeZone, prevTextTZ = TimeText.timeZone
        CostParse.timeZone = CostParse.tokyo
        TimeText.timeZone = TimeText.tokyo
        defer { CostParse.timeZone = prevCostTZ; TimeText.timeZone = prevTextTZ }
        if let pane = scene.settingsPane { return renderSettings(pane, to: path, scale: scale) }
        let canvas = BoardCanvas(screen: size)
        let layout = BoardLayout.official(preset, profile: canvas.profile)
        let role: BoardPageRole
        if scene.rawValue.hasPrefix("music-") || scene.rawValue.hasPrefix("clock-") { role = .music }
        else if scene.rawValue.hasPrefix("cost-") { role = .cost }
        else { role = .quota }
        let index = layout.index(id: nil, fallback: role)
        var page = layout.pages[index]
        // REVERIE_GRID_CLASSIC=1：带鱼屏官方页按网格积木画，用来和原版画法并排对照。
        if ProcessInfo.processInfo.environment["REVERIE_GRID_CLASSIC"] == "1" { page.trackMode = .grid }
        if let widgets = namedWidgets() { page = BoardPage(id: "widgets", widgets: widgets) }
        let grid: MagneticGrid
        if scene == .quotaCN {
            grid = .standard(.ultrawide)
            page = BoardPage(id: "quota", role: .quota, widgets: [QuotaProvider.deepseek, .zai, .kimi, .alibaba].enumerated().map { i, provider in
                BoardWidget(id: provider.rawValue, kind: .quotaProvider, surface: .card,
                            slot: GridSlot(col: i * 3, row: 0, colSpan: 3, rowSpan: 2),
                            config: WidgetConfig(provider: provider))
            })
        } else {
            grid = layout.grid
        }
        let view = page.rendersClassic(on: canvas) ? classicView(scene) : gridView(scene, page: page, layout: layout,
                                                                                   grid: grid, canvas: canvas.size)
        // REVERIE_CHROME=1 打开角落的栏；REVERIE_BAR=open|hover|settings|ask|hold 定在某个样子；REVERIE_TIME_FRAME=1 显示时间卡边框。
        let env = ProcessInfo.processInfo.environment, chrome = env["REVERIE_CHROME"] == "1", bar = env["REVERIE_BAR"]
        let fit = min(size.width / canvas.size.width, size.height / canvas.size.height)
        let content = view.frame(width: canvas.size.width, height: canvas.size.height)
            .environment(\.colorScheme, .dark).environment(\.chromeVisible, chrome || bar != nil).environment(\.barOpen, chrome || bar != nil)
            .environment(\.barFixture, bar.map(BarFixture.named))
            .environment(\.timeCardFrame, env["REVERIE_TIME_FRAME"] == "1")
        let sized = size == canvas.size ? AnyView(content) : AnyView(content.scaleEffect(fit).frame(width: size.width, height: size.height).background(T.bg))
        return write(sized, to: path, scale: scale)
    }

    @MainActor private static func renderSettings(_ pane: SettingsPane, to path: String, scale: CGFloat) -> Bool {
        let env = ProcessInfo.processInfo.environment
        let language = Lang.current
        let settings = SettingsStore(backend: MemoryBackend())
        settings.language = language
        settings.backdrop = env["REVERIE_THEME"].flatMap(Backdrop.init(rawValue:)) ?? .light
        // REVERIE_STUDIO_SCREEN=1280x720 把「当前副屏」换成别的比例，工作台按那个比例出图。
        settings.boardTargetSize = env["REVERIE_STUDIO_SCREEN"].flatMap { raw -> CGSize? in
            let parts = raw.split(separator: "x").compactMap { Double($0) }
            return parts.count == 2 ? CGSize(width: parts[0], height: parts[1]) : nil
        } ?? BoardCanvas.classicSize
        let previewRole = env["REVERIE_STUDIO_PAGE"].flatMap(BoardPageRole.init(rawValue:)) ?? .cost
        settings.selectBoardPage(role: previewRole)
        settings.timeCardFrame = env["REVERIE_TIME_FRAME"] == "1"
        settings.claudePlanLabel = "Ultra"
        settings.codexPlanLabel = "Pro"
        settings.antigravityPlanLabel = "Ultra"
        settings.allowedSources = SourceFilterLogic.defaultAllowedSources(netease: SourceCatalog.neteaseBundleID)
        settings.lyricsTranslation = true
        settings.remotePairingCode = "281604"
        let items = [Fixtures.claude5h, Fixtures.claudeWeek, Fixtures.claudeFable,
                     Fixtures.codexWeek, Fixtures.codex5h, Fixtures.codexCredits, Fixtures.agWeek, Fixtures.ag5h]
        settings.quotaSeen = items.map(\.id)
        settings.quotaSelected = [Fixtures.claudeWeek, Fixtures.claudeFable, Fixtures.codexWeek, Fixtures.codexCredits, Fixtures.agWeek].map(\.id)
        settings.quotaTitles = Dictionary(uniqueKeysWithValues: items.map { ($0.id, $0.title) })
        if pane == .account {
            settings.setExtraProviderEnabled(true, for: .deepseek)
            settings.setExtraProviderEnabled(true, for: .kimi)
        }

        let app = AppModel()
        app.settingsPane = pane
        app.axTrusted = false
        app.autostartOn = true
        app.targetName = L("USB 横向副屏", "USB wide display")
        app.displays = [.init(id: 2, uuid: "fixture-display", name: app.targetName!,
                              frame: CGRect(origin: .zero, size: settings.boardTargetSize ?? BoardCanvas.classicSize), isPrimary: false)]
        settings.targetDisplayUUID = "fixture-display"
        app.displayState = .ready
        app.remoteServer = RemoteServer(settings: settings)
        if env["REVERIE_LOGIN_BLOCKED"] == "1" { app.autostartBlocked = true; app.autostartOn = false }
        var preview: BoardSettings?
        var selection: String?
        var addAt: GridSlot?
        if pane == .studio {
            var draft = settings.board
            let profile = BoardCanvas(screen: settings.boardTargetSize!).profile
            var layout = draft.layout(for: profile)
            let index = layout.index(id: nil, fallback: previewRole)
            var page = layout.pages[index]
            if let widgets = namedWidgets() { page.trackMode = .grid; page.widgets = widgets }
            // REVERIE_STUDIO_WIDGET=none 不选积木，下方显示积木盒；REVERIE_STUDIO_ADD_AT=列,行（从 1 数）再点亮一个空位。
            // REVERIE_STUDIO_EDIT=1 改一项选中积木的设置，让本页改走网格画法。
            let requested = env["REVERIE_STUDIO_WIDGET"]
            let kind = requested == "none" ? nil : requested.flatMap(WidgetKind.init(rawValue:))
                ?? (previewRole == .cost ? .costDetail : (previewRole == .quota ? .quotaProvider : .musicLyrics))
            // 点名的积木不在这一页时，本页只摆它一块，用来看它的设置项。
            if let kind, !page.widgets.contains(where: { $0.kind == kind }) {
                let span = layout.grid.span(for: .medium, kind: kind)
                page.trackMode = .grid
                page.widgets = [BoardWidget(id: kind.rawValue, kind: kind, surface: kind.defaultSurface,
                                            slot: GridSlot(col: 0, row: 0, colSpan: span.columns, rowSpan: span.rows))]
            }
            if let kind, let detail = page.widgets.firstIndex(where: { $0.kind == kind }) {
                selection = page.widgets[detail].id
                if env["REVERIE_STUDIO_EDIT"] == "1" {
                    switch kind {
                    case .costDetail: page.widgets[detail].config.style = .columns
                    case .statusOverview: page.widgets[detail].config.customTitle = L("今日速览", "Status overview")
                    default: page.widgets[detail].config.displayMode = .lyrics
                    }
                }
            }
            if env["REVERIE_STUDIO_EMPTY"] == "1" { page.widgets.removeAll { $0.kind != .clock && $0.kind != .statusOverview } }
            layout.changePage(page)
            draft.save(layout, for: profile)
            preview = draft
            if let raw = env["REVERIE_STUDIO_ADD_AT"] {
                let parts = raw.split(separator: ",").compactMap { Int($0) }
                if parts.count == 2 { addAt = GridSlot(col: parts[0] - 1, row: parts[1] - 1, colSpan: 1, rowSpan: 1) }
            }
        }

        let width: CGFloat = env["REVERIE_SETTINGS_MINIMUM"] == "1" ? 980 : 1160
        let height = env["REVERIE_SETTINGS_HEIGHT"].flatMap(Double.init).map { CGFloat($0) } ?? (width == 980 ? 680 : 760)
        let content = SettingsView(settings: settings, app: app, quota: QuotaStore(), cost: CostStore(),
                                   snapshot: true, preview: preview, initialSelection: selection,
                                   initialProvider: env["REVERIE_SETTINGS_PROVIDER"].flatMap(QuotaProvider.init(rawValue:)) ?? .deepseek,
                                   addAtInSnapshot: addAt)
            .frame(width: width, height: height)
            .environment(\.displayScale, scale)
        return write(content, to: path, scale: scale)
    }

    @MainActor static func write<V: View>(_ view: V, to path: String, scale: CGFloat) -> Bool {
        let r = ImageRenderer(content: view)
        r.scale = scale
        guard let img = r.nsImage, let tiff = img.tiffRepresentation, let rep = NSBitmapImageRep(data: tiff),
              let png = rep.representation(using: .png, properties: [:]) else { return false }
        return (try? png.write(to: URL(fileURLWithPath: path))) != nil
    }

    private static func fixtureSpend(_ scene: FixtureScene, period: CostPeriod? = nil) -> CostVM {
        var vm = Fixtures.cost(month: period.map { $0 == .month } ?? (scene == .costMonth))
        if scene == .costZero {
            vm.providers = vm.providers.map { $0.name == "Antigravity" ? .init(name: $0.name, models: [], daily: $0.daily.map { _ in 0 }) : $0 }
        }
        return vm
    }

    @MainActor private static func classicView(_ scene: FixtureScene) -> AnyView {
        let view: AnyView
        switch scene {
        case .musicPlaying, .musicPaused, .musicIdle, .musicOther, .musicLyrics, .musicNoLyrics, .clockDay, .clockDusk, .clockNight:
            T.palette = T.palette.forMusic
            view = AnyView(MusicPage(vm: Fixtures.music(scene), actions: MusicActions(), onSelectPage: { _ in }, coverStyle: Fixtures.coverStyle))
        case .musicTranslation, .musicTranslationLyrics:
            T.palette = T.palette.forMusic
            view = AnyView(MusicPage(vm: Fixtures.music(scene), actions: MusicActions(), onSelectPage: { _ in }, showTranslation: true, coverStyle: Fixtures.coverStyle))
        case .costDesign, .costMonth, .costZero:
            view = AnyView(CostPage(vm: fixtureSpend(scene), style: Fixtures.costStyle, onSelectPage: { _ in }))
        default:
            view = AnyView(QuotaPage(vm: Fixtures.quota(scene), onSelectPage: { _ in }, spend: Fixtures.cost()))
        }
        return view
    }

    @MainActor private static func gridView(_ scene: FixtureScene, page: BoardPage, layout: BoardLayout,
                                           grid: MagneticGrid, canvas: CGSize) -> AnyView {
        if page.hasMusic { T.palette = T.palette.forMusic }
        let playing = Fixtures.music(scene)
        let quota = Fixtures.quota(scene)
        let translation = scene == .musicTranslation || scene == .musicTranslationLyrics
        let data = BoardRenderData(now: playing.now, music: playing, translate: translation, quota: { config in
            guard let config else { return quota }
            var filtered = quota
            let ids = config.quotaIDs(global: quota.cards.map(\.id))
            filtered.cards = ids.compactMap { id in quota.cards.first { $0.id == id } }
            return filtered
        }, cost: { fixtureSpend(scene, period: $0) }, costStyle: Fixtures.costStyle)
        // REVERIE_BAR_PAGES=1|2：收起页面后，栏上只剩几页。
        let count = ProcessInfo.processInfo.environment["REVERIE_BAR_PAGES"].flatMap { Int($0) } ?? layout.pages.count
        let names = scene == .quotaCN ? ["Usage"] : Array(layout.pages.enumerated().map { $0.element.title(at: $0.offset) }.prefix(max(1, count)))
        let shown = page.settled(data: data, canvas: canvas)
        return AnyView(ZStack {
            GridBoardView(page: shown.page, engine: MagneticGridEngine(grid: grid, canvas: canvas), data: data, notice: shown.notice)
            HoverNav(active: layout.index(id: page.id, fallback: page.role), onSelect: { _ in }, names: names, canvasSize: canvas)
        })
    }
}

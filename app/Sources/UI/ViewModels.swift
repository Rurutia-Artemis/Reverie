import SwiftUI
import AppKit

struct LyricLine: Equatable {
    let time: Double
    let text: String
    var translation: String? = nil
}

/// 歌词换句的时间点。副屏按这些时刻重画，不再等每秒一次的刷新，所以不会晚。
enum LyricClock {
    /// 比歌词时间提前这么多开始滚，滚到位时正好唱到。
    static let lead = 0.25

    static func index(in lines: [LyricLine], elapsed: Double) -> Int? {
        guard !lines.isEmpty else { return nil }
        return max(0, (lines.firstIndex { $0.time > elapsed + lead } ?? lines.count) - 1)
    }

    /// 从 `now` 往后每次换句的时刻。
    static func switches(in lines: [LyricLine], elapsed: Double, rate: Double, now: Date) -> [Date] {
        guard rate > 0 else { return [] }
        return lines.compactMap { line in
            let wait = (line.time - lead - elapsed) / rate
            return wait > 0 ? now.addingTimeInterval(wait + 0.005) : nil
        }
    }
}

/// 换歌后上一首的封面还能留多久：从它第一次过期算起，连着换几首也不重新计时。
/// 时刻一律用开机以来的秒数，改系统时间不影响。
struct CoverHold {
    static let limit: TimeInterval = 2.5
    private var since: TimeInterval?
    var isStale: Bool { since != nil }

    /// 又换歌了。返回离最后期限还有几秒。
    mutating func begin(at now: TimeInterval) -> TimeInterval {
        let start = since ?? now
        since = start
        return max(0, Self.limit - (now - start))
    }
    func isOver(at now: TimeInterval) -> Bool { since.map { now - $0 > Self.limit - 0.05 } ?? false }
    mutating func end() { since = nil }
}

/// 从封面取出的颜色：氛围光与进度条渐变。
struct AlbumPalette: Equatable {
    var glow: Color
    var glow2: Color
    var progressStart: Color
    var progressEnd: Color
    var accent2: Color? = nil        // 封面里第二种颜色（色相和主色差得够远才有），律动条渐变的另一头
    static let neutral = AlbumPalette(glow: Color(hex: 0x7A7A86), glow2: Color(hex: 0x33404A),
                                      progressStart: Color(hex: 0xF5F5F7), progressEnd: Color(hex: 0xC7C7CC))
}

struct MusicVM {
    enum Phase: Equatable { case idle, otherApp(name: String), track }
    var phase: Phase = .idle
    var title = ""
    var artist = ""
    var album = ""
    var albumYear: Int? = nil       // 网易云匹配到的发行年份
    var trackNo: Int? = nil         // 专辑里第几首
    var sourceName = ""
    var sourceDot = Color(hex: 0xE83A3A)
    var elapsed: Double = 0
    var duration: Double = 0
    var playing = false
    var artwork: NSImage? = nil
    var coverPending = false        // 刚换歌，画面上还是上一首的封面（或还没有封面），新的在路上
    var palette = AlbumPalette.neutral
    var backdrop: CoverBackdrop? = nil
    var lyrics: [LyricLine] = []
    var lyricsPending = false       // 刚换歌，歌词还在查
    var currentLine: Int? = nil
    var identity: TrackIdentity? = nil   // 界面显示的这首歌；点按钮时用它核对
    var now = Date()
    var progress: Double { duration > 0 ? min(1, max(0, elapsed / duration)) : 0 }
}

/// 音乐页歌名和进度条之间放什么（设置里选）。
enum MusicMiddle: String, CaseIterable, Identifiable {
    case none, lyrics, album, quota, beat
    var id: String { rawValue }
    var label: String {
        switch self {
        case .none: return L("简洁", "Minimal")
        case .lyrics: return L("歌词", "Lyrics")
        case .album: return L("专辑", "Album")
        case .quota: return L("额度", "Usage")
        case .beat: return L("律动", "Beat")
        }
    }
    var detail: String {
        switch self {
        case .none: return L("只留歌名和歌手", "Title and artist only")
        case .lyrics: return L("当前一句和下一句，点一下进歌词模式", "Current and next line; tap for lyrics mode")
        case .album: return L("专辑名、发行年份、第几首", "Album, year and track number")
        case .quota: return L("Claude / Codex 剩得最少的一项", "The lowest Claude / Codex limit")
        case .beat: return L("跟着播放起伏的装饰动画", "Decorative bars that move with the music")
        }
    }
}

struct MusicActions {
    var send: (Controls.Command, TrackIdentity) -> Bool = { _, _ in false }
    var toggleLyrics: () -> Void = {}
}

struct QuotaCard: Identifiable, Equatable {
    enum Value: Equatable {
        case percent(used: Double, windowMinutes: Double?, resetsAt: Date?)
        case balance(amount: Double, unit: String)
        case missing
    }
    let id: String
    let provider: String      // 显示名：Claude / Codex
    let title: String
    let value: Value

    var remaining: Double? {
        if case .percent(let used, _, _) = value, used.isFinite { return max(0, min(100, 100 - used)) }
        return nil
    }
    var used: Double? {
        if case .percent(let used, _, _) = value, used.isFinite { return max(0, min(100, used)) }
        return nil
    }
    var resetsAt: Date? {
        if case .percent(_, _, let r) = value { return QuotaNumbers.reset(r) }
        return nil
    }
    var isRing: Bool {
        if case .percent = value { return true }
        return value == .missing
    }
    /// 按时间应该剩下的比例与是否偏快；窗口与重置时间缺一不算。
    func pace(now: Date) -> (expectedRemaining: Double, fast: Bool)? {
        guard case .percent(let used, let minutes, let date) = value, used.isFinite,
              let w = QuotaNumbers.window(minutes), let r = QuotaNumbers.reset(date) else { return nil }
        let left = r.timeIntervalSince(now) / 60
        guard left.isFinite, left > 0 else { return nil }      // 已过重置时间：旧数值不再代表当前窗口
        let expected = max(0, min(1, left / w)) * 100
        return (expected, (expected - (100 - used)) > 5)
    }
}

struct QuotaVM {
    enum Status: Equatable { case ok, unavailable(String) }
    var status: Status = .ok
    var cards: [QuotaCard] = []
    var updatedMinutes: Int? = nil
    var stale: [String: Int] = [:]      // 过期的来源 → 多少分钟前
    var problems: [String: String] = [:] // 没取到数据的来源 → 原因（短句，写在卡片标题右边）
    var plans: [String: String] = [:]    // 来源 → 订阅档位（Max / Pro …），写在卡片标题旁边的小牌子上
    var notice: NoticeSpec? = nil        // 整页都没有数据时的那一段话
    var cardNotices: [String: NoticeSpec] = [:]     // 装了、但没登录或没取到的来源：卡片还在，里面是一段话
    var order: [String] = []             // 有卡片的来源，按显示顺序
    var missing: Set<QuotaProvider> = [] // 这台电脑上没装：不出卡
    var hiddenPlans: Set<String> = []    // 账号页选了「不显示」的来源：积木里留着的旧铭牌也不画

    /// 积木上的铭牌：账号页选了不显示就不画；否则积木自己留着的旧文字优先，再用档位。
    func badge(_ provider: String, legacy: String?) -> String? {
        guard !hiddenPlans.contains(provider) else { return nil }
        return (legacy ?? plans[provider]).flatMap { $0.isEmpty ? nil : $0 }
    }
    var now = Date()
    var showUsed = false
}

enum TimeText {
    static let tokyo = TimeZone(identifier: "Asia/Tokyo") ?? .current
    /// 默认跟随系统当前时区；离屏固定数据出图可临时覆盖。
    nonisolated(unsafe) static var timeZone: TimeZone = .autoupdatingCurrent
    static func weekday(_ d: Date) -> String {
        var c = Calendar(identifier: .gregorian); c.timeZone = timeZone
        let i = c.component(.weekday, from: d) - 1
        return L(["周日", "周一", "周二", "周三", "周四", "周五", "周六"][i], ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"][i])
    }
    /// 每天柱下面的短标签：中文「六 日 一」，英文「Sa Su Mo」（三个字母时最后两根「Thu Today」会挤在一起）。
    static func weekdayShort(_ d: Date) -> String { Lang.current == .en ? String(weekday(d).prefix(2)) : String(weekday(d).dropFirst()) }
    /// 短标签还原成完整星期（英文 Sa → Sat；中文 六 → 周六），给「最高」那一栏用。
    static func weekdayFull(short: String) -> String {
        if Lang.current == .zh { return L("周", "") + short }
        return ["Su": "Sun", "Mo": "Mon", "Tu": "Tue", "We": "Wed", "Th": "Thu", "Fr": "Fri", "Sa": "Sat"][short] ?? short
    }
    private static func formatter(_ zh: String, _ en: String) -> DateFormatter {
        let f = DateFormatter(); f.timeZone = timeZone
        if Lang.current == .en { f.locale = Locale(identifier: "en_US_POSIX"); f.dateFormat = en } else { f.dateFormat = zh }
        return f
    }
    static func hm(_ d: Date) -> String {
        let f = DateFormatter(); f.timeZone = timeZone; f.dateFormat = "HH:mm"; return f.string(from: d)
    }
    static func clock(_ d: Date) -> String { hm(d) }
    static func monthDay(_ d: Date) -> String {
        formatter("M月d日", "MMM d").string(from: d)
    }
    static func month(_ d: Date) -> String { formatter("M月", "MMMM").string(from: d) }
    static func date(_ d: Date) -> String {
        Lang.current == .en ? weekday(d) + ", " + monthDay(d) : monthDay(d) + " " + weekday(d)
    }
    /// 12 小时内写倒计时「1:42 后重置」（英文 resets in 1:42），更远写「周日 13:00」。short 只留时间，放不下时用。
    static func reset(_ at: Date?, now: Date, short: Bool = false) -> String {
        guard let at = QuotaNumbers.reset(at), let mins = QuotaNumbers.minutes(at.timeIntervalSince(now)) else { return "" }
        if at <= now { return L("已过重置时间", "Reset passed") }
        if mins < 12 * 60 {
            let t = String(format: "%d:%02d", mins / 60, mins % 60)
            return short ? t : L(t + " 后重置", "resets in " + t)
        }
        return weekday(at) + " " + hm(at)
    }
    /// 距离某个时间还有多久：「2 天 5 小时」「3 小时 12 分」「8 分钟」。
    static func left(until at: Date, now: Date) -> String {
        guard let at = QuotaNumbers.reset(at), let mins = QuotaNumbers.minutes(at.timeIntervalSince(now)) else { return "" }
        if mins >= 1440 { return L("\(mins / 1440) 天 \(mins % 1440 / 60) 小时", "\(mins / 1440)d \(mins % 1440 / 60)h") }
        if mins >= 60 { return L("\(mins / 60) 小时 \(mins % 60) 分", "\(mins / 60)h \(mins % 60)m") }
        return L("\(mins) 分钟", "\(mins) min")
    }
    /// 一格宽的积木只写最大的那一档：「2 天」「3 小时」「8 分钟」。
    static func leftBrief(until at: Date, now: Date) -> String {
        guard let at = QuotaNumbers.reset(at), let mins = QuotaNumbers.minutes(at.timeIntervalSince(now)) else { return "" }
        if mins >= 1440 { return L("\(mins / 1440) 天", "\(mins / 1440)d") }
        if mins >= 60 { return L("\(mins / 60) 小时", "\(mins / 60)h") }
        return L("\(mins) 分钟", "\(mins) min")
    }
    static func ago(_ minutes: Int) -> String {
        if minutes < 0 { return L("未知时间", "unknown") }
        if minutes < 1 { return L("刚刚", "just now") }
        if minutes < 60 { return L("\(minutes) 分钟前", "\(minutes)m ago") }
        if minutes < 48 * 60 { return L("\(minutes / 60) 小时前", "\(minutes / 60)h ago") }
        return L("\(minutes / 1440) 天前", "\(minutes / 1440)d ago")
    }
}

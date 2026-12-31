import SwiftUI

/// 不靠音乐、额度和消费数据的积木：电脑状态、重置倒计时、天气、月历、专注计时。
/// 画法照额度卡和消费卡：名字加铭牌的头、带圆点的彩色圆环、渐变大数字、色条图例、压底进度条。
/// 不另起样式；零件都取自 Components.swift。

// MARK: 共用骨架

typealias Hue = (Color, Color)

enum Desk {
    static let blue: Hue = (Color(hex: 0x2F7BFF), Color(hex: 0x64D2FF))
    static let green: Hue = (Color(hex: 0x1FCF94), Color(hex: 0x7CF2C8))
    static let teal: Hue = (Color(hex: 0x14B8C8), Color(hex: 0x7EE8F0))
    static let amber: Hue = (Color(hex: 0xFF9500), Color(hex: 0xFFC862))
    static let orange: Hue = (Color(hex: 0xFF5A36), Color(hex: 0xFF9A6E))
    static let pink: Hue = (Color(hex: 0xFF2D6F), Color(hex: 0xFF7AA2))
    static var purple: Hue { QuotaColors.colors(for: "antigravity.weekly") }

    static func ink(_ c: Hue) -> LinearGradient { LinearGradient(colors: T.numberColors(c.0, c.1), startPoint: .top, endPoint: .bottom) }
}

/// 五块积木共用的尺寸表。每一档里头、正文、压底三段的位置都一样，拼在一起标题和进度条各在一条线上。
/// 大（带鱼屏 5×2）照额度大卡；中（4×1）和小（2×1）照混搭页右边那两种格子。拖成别的大小时归到最近的一档。
struct DeskFit {
    enum Tier { case narrow, small, medium, tall, large }
    let size: CGSize

    var tier: Tier {
        if size.width < 150 { return .narrow }
        if size.height >= 290 { return size.height >= 440 && size.width >= 560 ? .large : .tall }
        return size.width >= 330 ? .medium : .small
    }
    /// 两行高的整列；矮一截的（16:9、4:3 的两行）内边距跟中、小走。
    var full: Bool { size.height >= 440 }
    /// 不到 190 高（16:9、4:3 的一行）放不下三段，去掉标题或压底的字。
    var thin: Bool { size.height < 190 }

    static let head: CGFloat = 40
    var pad: CGFloat { tier == .narrow ? 16 : full && size.width >= 330 ? 28 : 20 }
    var bar: CGFloat { full ? 12 : 7 }
    /// 压底一段的高：字 30、间距、条。
    var foot: CGFloat { full ? 52 : 42 }
    var hero: CGFloat { size.width < 200 ? 50 : 72 }
    var inner: CGSize { CGSize(width: size.width - 2 * pad, height: size.height - 2 * pad) }
    /// 头和压底之间剩给正文的高。
    var body: CGFloat { inner.height - Self.head - foot }
}

/// 头、正文、压底三段；正文在中间那段里上下居中。
struct DeskCard<Head: View, Main: View, Foot: View>: View {
    let fit: DeskFit
    @ViewBuilder var head: Head
    @ViewBuilder var main: Main
    @ViewBuilder var foot: Foot
    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            head
            main.frame(maxWidth: .infinity, maxHeight: .infinity)
            foot
        }
        .padding(fit.pad)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }
}

/// 名字、铭牌，右边可以再放一点东西。
private struct DeskHead<Trailing: View>: View {
    let title: String
    var badge: String?
    let hue: Hue
    @ViewBuilder var trailing: Trailing
    var body: some View {
        // 名字写全最要紧：放不下先缩一号，再收铭牌。
        ViewThatFits(in: .horizontal) {
            line(T.Size.provider, badge: true)
            line(T.Size.name, badge: true)
            line(T.Size.provider, badge: false)
            line(T.Size.provider, badge: false, fixed: false)
        }
        .frame(height: DeskFit.head)
    }

    private func line(_ font: CGFloat, badge show: Bool, fixed: Bool = true) -> some View {
        HStack(alignment: .center, spacing: 12) {
            tx(title, font, weight: .heavy).foregroundStyle(T.text).pageText().lineLimit(1).fixedSize(horizontal: fixed, vertical: false).minimumScaleFactor(0.6)
            if show, let badge, !badge.isEmpty { ColorBadge(text: badge, colors: hue).lineLimit(1).fixedSize() }
            Spacer(minLength: 0)
            trailing
        }
    }
}
extension DeskHead where Trailing == EmptyView {
    init(title: String, badge: String? = nil, hue: Hue) { self.init(title: title, badge: badge, hue: hue) { EmptyView() } }
}

/// 压底的一条：左边名目和百分比，右边还剩多少，下面进度条。
struct DeskFoot: View {
    let label: String
    let short: String
    let value: String
    let trailing: String
    /// 小卡放不下整句时右边的短写；空的就不写右边。
    var brief: String?
    let fraction: Double
    let hue: Hue
    let fit: DeskFit
    var body: some View {
        VStack(alignment: .leading, spacing: fit.full ? 10 : 5) {
            ViewThatFits(in: .horizontal) {
                line(label, trailing)
                line(short, trailing)
                line(short, brief ?? "")
                line(short, "", fixed: false)
            }
            .frame(height: 30)
            GlowBar(fraction: min(1, max(0, fraction)), colors: hue, height: fit.bar)
        }
        .frame(height: fit.foot)
        .accessibilityElement(children: .combine)
    }
    private func line(_ name: String, _ trailing: String, fixed: Bool = true) -> some View {
        HStack(alignment: .firstTextBaseline, spacing: 8) {
            tx(name, T.Size.meta).foregroundStyle(T.text).pageText().lineLimit(1).fixedSize(horizontal: fixed, vertical: false).minimumScaleFactor(0.7)
            if !value.isEmpty { num(value, T.Size.meta, weight: .bold).foregroundStyle(Desk.ink(hue)).pageText().lineLimit(1).fixedSize() }
            Spacer(minLength: trailing.isEmpty ? 0 : 8)
            if !trailing.isEmpty { tx(trailing, T.Size.meta, bold: false).foregroundStyle(T.text2).pageText().lineLimit(1).fixedSize() }
        }
    }
}

/// 图例一行，和额度卡同一画法：竖条、名目、小字。
private struct DeskLegend: View {
    let title: String
    let sub: String
    let hue: Hue
    var body: some View {
        HStack(alignment: .center, spacing: 16) {
            Capsule().fill(LinearGradient(colors: [hue.0, hue.1], startPoint: .top, endPoint: .bottom)).frame(width: 6, height: 64).pagePop()
            VStack(alignment: .leading, spacing: 4) {
                tx(title, T.Size.name).foregroundStyle(T.text).pageText().lineLimit(1)
                tx(sub, T.Size.meta, bold: false).foregroundStyle(T.text2).pageText().lineLimit(1)
            }
            .fixedSize()
        }
        .accessibilityElement(children: .combine)
    }
}

/// 小卡的图例：短竖条、名目、右边彩色数字。
struct DeskRow: View {
    let title: String
    let value: String
    let hue: Hue
    var body: some View {
        HStack(spacing: 8) {
            Capsule().fill(costFill(hue)).frame(width: 4, height: 22).pagePop()
            tx(title, T.Size.meta, bold: false).foregroundStyle(T.text).pageText().lineLimit(1).minimumScaleFactor(0.74)
            Spacer(minLength: 0)
            num(value, T.Size.meta, weight: .bold).foregroundStyle(T.accent(hue.0)).pageText().lineLimit(1).minimumScaleFactor(0.74)
        }
        .accessibilityElement(children: .combine)
    }
}

/// 一圈圆环；没有数据（nil）只画空环。
struct DeskRing: View {
    let value: Double?
    let hue: Hue
    let diameter: CGFloat
    let line: CGFloat
    var body: some View {
        if let value {
            RollingValue(value: value, small: Motion.value) { ArcRing(fraction: $0, colors: hue, diameter: diameter, line: line) }.pagePop()
        } else {
            Circle().stroke(hue.0.opacity(T.palette.isLight ? 0.26 : 0.16), lineWidth: line).frame(width: diameter, height: diameter).pagePop()
        }
    }
}

/// 小圆环一个：中间写数，下面写名目。
struct DeskDial: View {
    let title: String
    let value: Double?          // 0...1；没有数据就空环加「—」，不写成 0
    let hue: Hue
    let diameter: CGFloat
    var body: some View {
        let line = (diameter * 0.13).rounded()
        VStack(spacing: 6) {
            ZStack {
                DeskRing(value: value, hue: hue, diameter: diameter - line, line: line)
                if let value {
                    num("\(Int((value * 100).rounded()))", diameter > 90 ? 34 : T.Size.name, weight: .heavy).foregroundStyle(Desk.ink(hue)).pagePop()
                } else {
                    num("—", T.Size.name, weight: .heavy).foregroundStyle(T.text2).pagePop()
                }
            }
            .frame(width: diameter, height: diameter)
            tx(title, T.Size.meta, bold: false).foregroundStyle(T.text2).pageText().lineLimit(1).minimumScaleFactor(0.7)
        }
        .accessibilityElement(children: .combine)
    }
}

// MARK: 电脑状态

/// 上屏时跟着系统读数刷新；工作台、积木盒和固定图画示例。
struct BoardSystemWidget: View {
    let config: WidgetConfig
    let live: Bool
    let size: CGSize

    var body: some View {
        if live { Live(config: config, size: size) } else { SystemBody(config: config, sample: .example, info: .example, size: size) }
    }

    private struct Live: View {
        @ObservedObject private var monitor = SystemMonitor.shared
        let config: WidgetConfig
        let size: CGSize
        var body: some View {
            SystemBody(config: config, sample: monitor.sample, info: .current, size: size)
                .onAppear { monitor.appear() }
                .onDisappear { monitor.disappear() }
        }
    }
}

private struct SystemBody: View {
    let config: WidgetConfig
    let sample: SystemSample
    let info: SystemInfo
    let size: CGSize

    private var fit: DeskFit { DeskFit(size: size) }
    private var items: [SystemItem] { (config.systemItems ?? SystemItem.standard).filter { sample.has($0) || $0 != .battery } }
    /// 百分比画圆环，磁盘压底，网络只在图例里写。
    private var rings: [SystemItem] { items.filter { [.cpu, .memory, .battery].contains($0) } }
    private var showsDisk: Bool { items.contains(.disk) }
    private var listed: [SystemItem] { items.filter { $0 != .disk || !showsFoot } }
    private var showsFoot: Bool { showsDisk && !(fit.thin && fit.tier == .medium) && fit.tier != .small }

    var body: some View {
        if items.isEmpty {
            tx(L("没有电池", "No battery"), T.Size.meta, bold: false).foregroundStyle(T.text2).pageText()
                .frame(maxWidth: .infinity, maxHeight: .infinity)
        } else if fit.tier == .narrow {
            narrow.padding(fit.pad)
        } else {
            DeskCard(fit: fit) {
                if !(fit.thin && fit.tier == .small) { DeskHead(title: "Mac", badge: info.chip, hue: Desk.blue) }
            } main: {
                main
            } foot: {
                if showsFoot { foot }
            }
        }
    }

    @ViewBuilder private var main: some View {
        switch fit.tier {
        case .large:
            HStack(spacing: 28) {
                if !rings.isEmpty { gauge(diameter: 267) }
                VStack(alignment: .leading, spacing: listed.count > 3 ? 12 : 22) { ForEach(listed) { legend($0) } }
            }
        case .tall where fit.full || size.width < 330:
            VStack(spacing: 18) {
                if !rings.isEmpty { gauge(diameter: max(64, min(232, fit.inner.width, fit.body - CGFloat(listed.count) * 40 - 34))) }
                rows(10)
            }
        case .small:
            pair
        default:
            HStack(spacing: 24) {
                if !rings.isEmpty { gauge(diameter: fit.tier == .tall ? 150 : fit.thin ? 68 : 92) }
                rows(fit.tier == .tall ? 12 : 4, limit: fit.thin ? 2 : 3)
            }
        }
    }

    private func rows(_ spacing: CGFloat, limit: Int = 5) -> some View {
        VStack(alignment: .leading, spacing: spacing) {
            ForEach(listed.prefix(limit)) { DeskRow(title: $0.short, value: value($0), hue: $0.hue) }
        }
    }

    /// 小卡只放两个小圆环，各写一个数；挤不下图例。
    private var pair: some View {
        let two = Array((items.filter { $0 != .network }.isEmpty ? items : items.filter { $0 != .network }).prefix(2))
        let d = min(96, (fit.inner.width - 16) / 2, fit.inner.height - (fit.thin ? 0 : DeskFit.head + 12) - 38)
        return HStack(spacing: 0) {
            ForEach(two) { item in dial(item, d).frame(maxWidth: .infinity) }
        }
        .offset(y: fit.thin ? 0 : 6)
    }

    @ViewBuilder private func dial(_ item: SystemItem, _ d: CGFloat) -> some View {
        if item == .network {
            VStack(spacing: 6) {
                num(value(item), T.Size.name, weight: .heavy).foregroundStyle(Desk.ink(item.hue)).pageText().lineLimit(1).minimumScaleFactor(0.5)
                tx(item.short, T.Size.meta, bold: false).foregroundStyle(T.text2).pageText().lineLimit(1).minimumScaleFactor(0.7)
            }
        } else {
            DeskDial(title: item.short, value: fraction(item), hue: item.hue, diameter: d)
        }
    }

    /// 一格宽：每项一个小圆环，名目写在下面；写不下「1.2 MB/s」，先放百分比的几项。
    private var narrow: some View {
        let short = items.filter { $0 != .network }
        let d = min(86, fit.inner.width)
        return VStack(spacing: fit.full ? 22 : 12) {
            ForEach((short.isEmpty ? items : short).prefix(max(1, Int((fit.inner.height + 22) / (d + 52))))) { dial($0, d) }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }

    /// 同心环，正中写最外圈的数字；和额度卡同一组比例。
    private func gauge(diameter: CGFloat) -> some View {
        let m = QuotaLayout.rings(count: rings.count)
        let k = diameter / CGFloat(m.outer + m.line)
        let main = rings[0]
        return ZStack {
            ForEach(Array(rings.enumerated()), id: \.element) { i, item in
                DeskRing(value: fraction(item), hue: item.hue, diameter: CGFloat(m.outer - Double(i) * m.step) * k, line: CGFloat(m.line) * k)
            }
            if let level = fraction(main) {
                RollingValue(value: level * 100) { v in
                    num("\(Int(v.rounded()))", max(T.Size.min, T.Size.quotaHero * k * (rings.count > 2 ? 0.8 : 1)), weight: .heavy)
                        .foregroundStyle(Desk.ink(main.hue)).pagePop().lineLimit(1).fixedSize()
                }
                .scaleEffect(x: 1.08, y: 1)
            } else {
                num("—", T.Size.name, weight: .heavy).foregroundStyle(T.text2).pagePop()
            }
        }
        .frame(width: diameter, height: diameter)
        .accessibilityHidden(true)
    }

    private func legend(_ item: SystemItem) -> some View {
        switch item {
        case .cpu: DeskLegend(title: item.title, sub: L("\(info.cores) 核", "\(info.cores) cores"), hue: item.hue)
        case .memory:
            DeskLegend(title: item.title + (rings.first == .memory ? "" : " " + value(item)),
                       sub: (fraction(item).map { "\(Int(($0 * Double(info.memoryGB)).rounded()))" } ?? "–") + " / \(info.memoryGB) GB", hue: item.hue)
        case .battery: DeskLegend(title: item.title + (rings.first == .battery ? "" : " " + value(item)),
                                  sub: sample.charging ? L("充电中", "Charging") : L("用电池", "On battery"), hue: item.hue)
        case .network:
            DeskLegend(title: L("网络", "Network"), sub: "↓ " + speed(sample.down) + "  ↑ " + speed(sample.up), hue: item.hue)
        case .disk: DeskLegend(title: item.title, sub: value(item), hue: item.hue)
        }
    }

    private func speed(_ v: Double?) -> String { v.map { SystemMath.bytes($0).replacingOccurrences(of: "\u{00A0}", with: " ") } ?? "–" }

    private var foot: some View {
        let free = sample.diskFree.map { SystemMath.bytes(Double($0)) } ?? "–"
        return DeskFoot(label: L("磁盘已用", "Disk used"), short: L("已用", "Used"), value: fraction(.disk).map { "\(Int(($0 * 100).rounded()))%" } ?? "–",
                        trailing: L("还剩 " + free, free + " free"), brief: free, fraction: fraction(.disk) ?? 0, hue: SystemItem.disk.hue, fit: fit)
    }

    private func value(_ item: SystemItem) -> String {
        func percent(_ v: Double?) -> String { v.map { "\(Int(($0 * 100).rounded()))%" } ?? "–" }
        switch item {
        case .cpu: return percent(sample.cpu)
        case .memory: return percent(sample.memory)
        case .network: return sample.down.map { SystemMath.bytes($0) + "/s" } ?? "–"
        case .disk: return sample.diskFree.map { SystemMath.bytes(Double($0)) } ?? "–"
        case .battery: return percent(sample.battery)
        }
    }

    /// 还没读到就是空，圆环画空的，不写成 0。
    private func fraction(_ item: SystemItem) -> Double? {
        let v: Double? = switch item {
        case .cpu: sample.cpu
        case .memory: sample.memory
        case .disk: sample.diskUsed
        case .battery: sample.battery
        case .network: nil
        }
        return v.map { min(1, max(0, $0)) }
    }
}

extension SystemItem {
    var title: String {
        switch self {
        case .cpu: L("处理器", "CPU")
        case .memory: L("内存", "Memory")
        case .network: L("下载", "Down")
        case .disk: L("磁盘剩余", "Disk free")
        case .battery: L("电池", "Battery")
        }
    }
    /// 设置里的勾选名：网络一项同时有下载和上传。
    var settingsTitle: String { self == .network ? L("网络", "Network") : title }

    fileprivate var short: String { self == .disk ? L("磁盘", "Disk") : title }

    fileprivate var hue: Hue {
        switch self {
        case .cpu, .disk: Desk.blue
        case .memory: Desk.purple
        case .network: Desk.green
        case .battery: Desk.amber
        }
    }
}

// MARK: 重置倒计时

/// 一条还没到的重置。同一家同一时刻的几项合成一条（Claude 每周和 Fable 每周一起重置）。
struct ResetRow: Identifiable, Equatable {
    let id: String
    let provider: String
    let title: String
    let at: Date
    /// 这个周期一共多少分钟；不知道就不画走到哪了。
    var minutes: Double?

    func elapsed(_ now: Date) -> Double? {
        guard let minutes, minutes > 0 else { return nil }
        return min(1, max(0, 1 - at.timeIntervalSince(now) / (minutes * 60)))
    }

    static func rows(_ cards: [QuotaCard], now: Date) -> [ResetRow] {
        var out: [ResetRow] = []
        for card in cards {
            guard let at = card.resetsAt, at > now,
                  !out.contains(where: { $0.provider == card.provider && abs($0.at.timeIntervalSince(at)) < 120 }) else { continue }
            var minutes: Double?
            if case .percent(_, let window, _) = card.value { minutes = window }
            out.append(ResetRow(id: card.id, provider: card.provider, title: card.title, at: at, minutes: minutes))
        }
        return out.enumerated().sorted { ($0.element.at, $0.offset) < ($1.element.at, $1.offset) }.map(\.element)
    }
}

struct BoardResetWidget: View {
    let vm: QuotaVM
    let size: CGSize

    private var fit: DeskFit { DeskFit(size: size) }

    var body: some View {
        let rows = ResetRow.rows(vm.cards, now: vm.now)
        if rows.isEmpty {
            DeskCard(fit: fit) { if fit.tier != .narrow, !fit.thin { head } } main: {
                tx(L("没有等着重置的额度", "No resets coming up"), T.Size.meta, bold: false).foregroundStyle(T.text2).pageText()
                    .lineLimit(3).minimumScaleFactor(0.85).frame(maxWidth: .infinity, alignment: .leading)
            } foot: {}
        } else if fit.tier == .small {
            next(rows[0])
        } else {
            let titled = fit.tier != .narrow && !fit.thin
            let step: CGFloat = fit.full && fit.tier != .narrow ? 80 : fit.tier == .narrow ? 92 : fit.thin ? 50 : 56
            let room = fit.inner.height - (titled ? DeskFit.head : 0)
            DeskCard(fit: fit) { if titled { head } } main: {
                VStack(spacing: 0) {
                    ForEach(rows.prefix(max(1, Int(room / step)))) { row in
                        Spacer(minLength: 0)
                        line(row)
                    }
                }
            } foot: {}
        }
    }

    private var head: some View { DeskHead(title: L("重置倒计时", "Next resets"), hue: Desk.blue) }

    /// 小卡只写最近的一个：大数字，压底是哪一家、走到哪了。
    private func next(_ row: ResetRow) -> some View {
        let hue = QuotaColors.provider(row.provider)
        return DeskCard(fit: fit) { if !fit.thin { head } } main: {
            HStack(alignment: .firstTextBaseline, spacing: 4) {
                ForEach(Array(parts(row.at).enumerated()), id: \.offset) { i, part in
                    num(part.0, fit.hero, weight: .heavy).pageText().padding(.leading, i > 0 ? 6 : 0)
                    tx(part.1, T.Size.name).pageText()
                }
                Spacer(minLength: 0)
            }
            .foregroundStyle(Desk.ink(hue)).lineLimit(1).minimumScaleFactor(0.6)
        } foot: {
            DeskFoot(label: row.provider, short: row.provider, value: "", trailing: row.title, fraction: row.elapsed(vm.now) ?? 0, hue: hue, fit: fit)
        }
    }

    /// 「2 小时 10 分」拆成数字和单位；只留最大的两档。
    private func parts(_ at: Date) -> [(String, String)] {
        let mins = max(0, QuotaNumbers.minutes(at.timeIntervalSince(vm.now)) ?? 0)
        if mins >= 1440 { return [("\(mins / 1440)", L("天", "d")), ("\(mins % 1440 / 60)", L("时", "h"))] }
        if mins >= 60 { return [("\(mins / 60)", L("时", "h")), ("\(mins % 60)", L("分", "m"))] }
        return [("\(mins)", L("分钟", "min"))]
    }

    @ViewBuilder private func line(_ row: ResetRow) -> some View {
        let hue = QuotaColors.provider(row.provider)
        VStack(alignment: .leading, spacing: fit.full ? 10 : 5) {
            if fit.tier == .narrow {
                tx(row.provider, T.Size.meta, bold: false).foregroundStyle(T.text2).pageText().lineLimit(1).minimumScaleFactor(0.6)
                time(row, T.Size.name, brief: true, hue)
            } else {
                ViewThatFits(in: .horizontal) {
                    text(row, title: true, brief: false, hue)
                    text(row, title: true, brief: true, hue)
                    text(row, title: false, brief: true, hue)
                }
            }
            GlowBar(fraction: row.elapsed(vm.now) ?? 0, colors: hue, height: fit.bar)
        }
        .accessibilityElement(children: .combine)
    }

    private func text(_ row: ResetRow, title: Bool, brief: Bool, _ hue: Hue) -> some View {
        let name = fit.full ? T.Size.name : T.Size.meta
        return HStack(alignment: .firstTextBaseline, spacing: 10) {
            tx(row.provider, name).foregroundStyle(T.text).pageText().lineLimit(1).fixedSize()
            if title { tx(row.title, T.Size.meta, bold: false).foregroundStyle(T.text2).pageText().lineLimit(1).fixedSize() }
            Spacer(minLength: 8)
            time(row, fit.tier == .large ? T.Size.railValue2 : name, brief: brief, hue).fixedSize()
        }
        .frame(height: fit.tier == .large ? 38 : 30)
    }

    private func time(_ row: ResetRow, _ font: CGFloat, brief: Bool, _ hue: Hue) -> some View {
        tx(brief ? TimeText.leftBrief(until: row.at, now: vm.now) : TimeText.left(until: row.at, now: vm.now), font, weight: .heavy)
            .foregroundStyle(Desk.ink(hue)).pageText().lineLimit(1).minimumScaleFactor(0.7)
    }
}

// MARK: 天气

struct BoardWeatherWidget: View {
    let live: Bool
    let now: Date
    let size: CGSize

    var body: some View {
        if live { Live(now: now, size: size) } else { WeatherBody(report: .example, placed: true, late: false, now: now, size: size) }
    }

    private struct Live: View {
        @ObservedObject private var store = WeatherStore.shared
        let now: Date
        let size: CGSize
        var body: some View {
            let late = store.report.map { now.timeIntervalSince($0.fetchedAt) > WeatherStore.stale } ?? false
            WeatherBody(report: store.report, placed: store.place != nil, late: late, now: now, size: size)
                .onAppear { store.appear() }
                .onDisappear { store.disappear() }
        }
    }
}

private struct WeatherBody: View {
    let report: WeatherReport?
    let placed: Bool
    let late: Bool
    let now: Date
    let size: CGSize

    private var fit: DeskFit { DeskFit(size: size) }
    private let hue = Desk.teal

    var body: some View {
        if let report {
            let days = report.upcoming(now), key = report.today(now)
            let today = days.first { $0.date == key }      // 今天那格缺数据就空着，不拿明天顶
            switch fit.tier {
            case .narrow: narrow(report, today: today).padding(fit.pad)
            case .large: large(report, days, today: today, key: key)
            case .small: small(report, today: today)
            case .medium where fit.thin: small(report, today: today)
            default:
                DeskCard(fit: fit) { head(report) } main: {
                    VStack(spacing: 0) {
                        if fit.full { readings(report, today: today, key: key).padding(.top, 18) }
                        chart(some(days), today: key).padding(.top, fit.full ? 18 : 8)
                    }
                } foot: {}
            }
        } else {
            DeskCard(fit: fit) { if fit.tier != .narrow { DeskHead(title: L("天气", "Weather"), hue: hue) } } main: {
                tx(placed ? L("正在取天气", "Getting weather") : L("在版式工作台里选城市", "Pick a city in Layout Studio"), T.Size.meta, bold: false)
                    .foregroundStyle(T.text2).pageText().lineLimit(fit.tier == .narrow ? 5 : 2).minimumScaleFactor(0.8).frame(maxWidth: .infinity, alignment: .leading)
            } foot: {}
        }
    }

    private func some(_ days: [WeatherReport.Day]) -> [WeatherReport.Day] { Array(days.prefix(min(5, max(3, Int(fit.inner.width / 53))))) }

    /// 大卡：左边大数字和三行读数，右边五天的柱子，两边底对齐。
    private func large(_ r: WeatherReport, _ days: [WeatherReport.Day], today: WeatherReport.Day?, key: String?) -> some View {
        DeskCard(fit: fit) { title(r) } main: {
            HStack(spacing: size.width < 640 ? 24 : 36) {
                VStack(alignment: .leading, spacing: 0) {
                    HStack(spacing: 8) {
                        num(WeatherText.degrees(r.temperature), 108, weight: .heavy).foregroundStyle(Desk.ink(hue)).pageText().lineLimit(1).minimumScaleFactor(0.6)
                        Spacer(minLength: 0)
                        sky(r.sky, day: r.isDay, size: 84)
                    }
                    .frame(maxHeight: .infinity)
                    readings(r, today: today, key: key)
                }
                .frame(width: size.width < 640 ? 232 : 262)
                chart(Array(days.prefix(5)), today: key)
            }
            .padding(.top, 18)
        } foot: {}
    }

    private func title(_ r: WeatherReport) -> some View {
        DeskHead(title: r.place.name, badge: late ? nil : r.sky.title, hue: hue) {
            if late { tx(L("没更新", "Stale"), T.Size.meta).foregroundStyle(T.warn).pageText().lineLimit(1).fixedSize() }
        }
    }

    /// 和消费卡一家的头同一排法：左边名字，右边渐变大数字。
    private func head(_ r: WeatherReport) -> some View {
        ViewThatFits(in: .horizontal) {
            headLine(r, badge: true, icon: true)
            headLine(r, badge: true, icon: false)
            headLine(r, badge: false, icon: true)
            headLine(r, badge: false, icon: true, shrink: true)
        }
        .frame(height: DeskFit.head)      // 和别的卡标题同一条线，大数字上下各伸出一点
    }

    /// 城市名写全最要紧：放不下先收图标，再收铭牌，最后才缩字。
    private func headLine(_ r: WeatherReport, badge: Bool, icon: Bool, shrink: Bool = false) -> some View {
        let number: CGFloat = fit.full ? T.Size.bigNumber : T.Size.railClock
        return HStack(spacing: 12) {
            tx(r.place.name, T.Size.provider, weight: .heavy).foregroundStyle(T.text).pageText().lineLimit(1).minimumScaleFactor(0.6)
                .fixedSize(horizontal: !shrink, vertical: false)
            if late { tx(L("没更新", "Stale"), T.Size.meta).foregroundStyle(T.warn).pageText().lineLimit(1).fixedSize() }
            else if badge { ColorBadge(text: r.sky.title, colors: hue).lineLimit(1).fixedSize() }
            Spacer(minLength: 8)
            if icon { sky(r.sky, day: r.isDay, size: number * 0.92) }
            num(WeatherText.degrees(r.temperature), number, weight: .heavy).foregroundStyle(Desk.ink(hue)).pageText().lineLimit(1).fixedSize()
        }
    }

    /// 和模型明细同一种行。
    private func readings(_ r: WeatherReport, today: WeatherReport.Day?, key: String?) -> some View {
        var rows: [(String, String)] = []
        if let v = r.feels { rows.append((L("体感", "Feels like"), WeatherText.degrees(v))) }
        if let v = r.humidity { rows.append((L("湿度", "Humidity"), "\(v)%")) }
        if let v = r.rainChance, r.days.first?.date == key { rows.append((L("降水概率", "Rain chance"), "\(v)%")) }
        if rows.isEmpty, let today {
            rows = [(L("最高", "High"), WeatherText.degrees(today.high)), (L("最低", "Low"), WeatherText.degrees(today.low))]
        }
        return VStack(spacing: 0) {
            ForEach(Array(rows.enumerated()), id: \.offset) { i, row in
                HStack(spacing: 0) {
                    Capsule().fill(costFill(hue)).frame(width: 8, height: 26).opacity(costShades[min(i, 3)]).pagePop().padding(.trailing, 14)
                    tx(row.0, T.Size.costRow, bold: false).foregroundStyle(T.text2).pageText().lineLimit(1)
                    Spacer(minLength: 12)
                    num(row.1, T.Size.costRow, weight: .semibold).foregroundStyle(T.text).pageText().fixedSize()
                }
                .frame(height: 40)
                .accessibilityElement(children: .combine)
            }
        }
    }

    /// 每天一根，从最低画到最高：柱子和消费的每天柱同一种，今天满色带光，往后几天淡一半。
    private func chart(_ days: [WeatherReport.Day], today: String?) -> some View {
        let top = days.map(\.high).max() ?? 1, bottom = days.map(\.low).min() ?? 0
        let span = max(1, top - bottom), lows = size.height >= 290
        return HStack(spacing: 0) {
            ForEach(days, id: \.date) { day in
                let now = day.date == today
                VStack(spacing: 8) {
                    GeometryReader { g in
                        let room = max(10, g.size.height - (lows ? 64 : 32))
                        let height = max(18, room * (day.high - day.low) / span)
                        VStack(spacing: 2) {
                            num(WeatherText.degrees(day.high), T.Size.meta, weight: now ? .heavy : .semibold).foregroundStyle(now ? T.text : T.text2).pageText().frame(height: 30)
                            RoundedRectangle(cornerRadius: 10, style: .continuous).fill(costFill(hue))
                                .frame(width: 30, height: max(10, height))
                                .opacity(now ? 1 : 0.5)
                                .shadow(color: now ? hue.0.opacity(0.5) : .clear, radius: 9)
                                .frame(height: height, alignment: .bottom)
                                .pageRise()
                            if lows { num(WeatherText.degrees(day.low), T.Size.meta, weight: .medium).foregroundStyle(T.text3).pageText().frame(height: 30) }
                        }
                        .fixedSize()
                        .offset(y: min(room - height, room * (top - day.high) / span))
                        .frame(width: g.size.width, height: g.size.height, alignment: .top)
                    }
                    tx(day.label(today: today), T.Size.meta, bold: now).foregroundStyle(now ? T.text : T.text3).pageText().lineLimit(1).fixedSize().frame(height: 30)
                }
                .frame(maxWidth: .infinity)
                .accessibilityElement(children: .combine)
            }
        }
        .frame(maxHeight: .infinity)
    }

    /// 小卡：大数字，压底一条今天的温度范围，圆点是现在。
    private func small(_ r: WeatherReport, today: WeatherReport.Day?) -> some View {
        DeskCard(fit: fit) { if !fit.thin { title(r) } } main: {
            HStack(spacing: 14) {
                num(WeatherText.degrees(r.temperature), fit.hero, weight: .heavy).foregroundStyle(Desk.ink(hue)).pageText().lineLimit(1).minimumScaleFactor(0.6).layoutPriority(1)
                Spacer(minLength: 0)
                if late, fit.thin { stale } else { sky(r.sky, day: r.isDay, size: fit.hero * 0.88) }
            }
        } foot: {
            if let today { range(today, now: r.temperature) }
        }
    }

    private func range(_ day: WeatherReport.Day, now: Double) -> some View {
        let part = min(1, max(0, (now - day.low) / max(1, day.high - day.low)))
        return HStack(spacing: 10) {
            num(WeatherText.degrees(day.low), T.Size.meta, weight: .medium).foregroundStyle(T.text2).pageText().fixedSize()
            GeometryReader { g in
                ZStack(alignment: .leading) {
                    GlowBar(fraction: part, colors: hue, height: 7)
                    Circle().fill(hue.1).frame(width: 15, height: 15).shadow(color: T.shadow(0.5), radius: 4, y: 1).pagePop()
                        .offset(x: (g.size.width - 15) * part)
                }
                .frame(height: g.size.height)
            }
            .frame(height: 15)
            num(WeatherText.degrees(day.high), T.Size.meta, weight: .bold).foregroundStyle(T.text).pageText().fixedSize()
        }
        .frame(height: 30)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(L("最低 \(WeatherText.degrees(day.low))，最高 \(WeatherText.degrees(day.high))",
                              "Low \(WeatherText.degrees(day.low)), high \(WeatherText.degrees(day.high))"))
    }

    /// 矮卡没有标题那行，过期的提醒占图标的位置。
    private var stale: some View {
        tx(L("没更新", "Stale"), T.Size.meta).foregroundStyle(T.warn).pageText().lineLimit(1).fixedSize()
    }

    private func narrow(_ r: WeatherReport, today: WeatherReport.Day?) -> some View {
        VStack(spacing: fit.full ? 14 : 8) {
            if late, fit.thin { stale.frame(height: 40) } else { sky(r.sky, day: r.isDay, size: fit.thin ? 40 : 64) }
            num(WeatherText.degrees(r.temperature), T.Size.railClock, weight: .heavy).foregroundStyle(Desk.ink(hue)).pageText().lineLimit(1).minimumScaleFactor(0.6)
            if !fit.thin {
                tx(late ? L("没更新", "Stale") : r.place.name, T.Size.meta, bold: false)
                    .foregroundStyle(late ? T.warn : T.text2).pageText().lineLimit(1).minimumScaleFactor(0.7)
            }
            if fit.full, let today { chart([today], today: today.date).frame(height: 190).padding(.top, 12) }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }

    /// 云跟文字色走，太阳、月亮用暖黄，雨雪用蓝；四个主题和封面底上都看得清。
    private func sky(_ sky: WeatherSky, day: Bool, size: CGFloat) -> some View {
        let warm = T.palette.isLight ? Color(hex: 0xF08C00) : Color(hex: 0xFFC24B)
        let cool = T.palette.isLight ? Color(hex: 0x2F7BFF) : Color(hex: 0x64B8FF)
        let cloud = T.text.opacity(T.palette.isLight ? 0.55 : 0.88)
        let colors: (Color, Color) = switch sky {
        case .clear: (warm, warm)
        case .partly: (cloud, warm)
        case .cloudy, .fog: (cloud, cloud.opacity(0.6))
        case .drizzle, .rain, .snow, .storm: (cloud, cool)
        }
        return Image(systemName: sky.symbol(day: day)).symbolRenderingMode(.palette)
            .resizable().scaledToFit()
            .foregroundStyle(colors.0, colors.1)
            .frame(width: size, height: size).pagePop()
            .accessibilityLabel(sky.title)
    }
}

// MARK: 月历

/// 一个月的格子：按系统设置的每周第一天排。
struct MonthGrid: Equatable {
    let weekdays: [Int]         // 1 = 周日
    let weeks: [[Int?]]
    let today: Int

    init(now: Date, firstWeekday: Int = Calendar.current.firstWeekday, timeZone: TimeZone = TimeText.timeZone) {
        var c = Calendar(identifier: .gregorian)
        c.timeZone = timeZone
        let first = (1...7).contains(firstWeekday) ? firstWeekday : 1
        weekdays = (0..<7).map { (first - 1 + $0) % 7 + 1 }
        today = c.component(.day, from: now)
        let count = c.range(of: .day, in: .month, for: now)?.count ?? 30
        let start = c.date(from: c.dateComponents([.year, .month], from: now)) ?? now
        let lead = (c.component(.weekday, from: start) - first + 7) % 7
        let cells: [Int?] = Array(repeating: nil, count: lead) + (1...count).map { $0 }
        weeks = stride(from: 0, to: cells.count, by: 7).map { i in
            let row = Array(cells[i..<min(i + 7, cells.count)])
            return row + Array(repeating: nil, count: 7 - row.count)
        }
    }
}

struct BoardCalendarWidget: View {
    let now: Date
    let size: CGSize

    private var fit: DeskFit { DeskFit(size: size) }
    private let hue = Desk.orange

    var body: some View {
        let grid = MonthGrid(now: now)
        if fit.tier == .narrow {
            day(grid).padding(fit.pad)
        } else {
            DeskCard(fit: fit) {
                if !(fit.thin && fit.tier == .small) { DeskHead(title: TimeText.month(now), badge: TimeText.weekday(now), hue: hue) }
            } main: {
                switch fit.tier {
                case .large:
                    HStack(spacing: 44) {
                        VStack(spacing: 0) {
                            num("\(grid.today)", 150, weight: .heavy).foregroundStyle(Desk.ink(hue)).lineLimit(1).fixedSize().frame(height: 150).pageText()
                            tx(week, T.Size.railLabel, bold: false).foregroundStyle(T.text2).pageText().lineLimit(1)
                        }
                        .frame(width: 200)
                        month(grid)
                    }
                    .padding(.vertical, 12)
                case .tall where size.width >= 290: month(grid).padding(.vertical, fit.full ? 12 : 0).padding(.top, fit.full ? 0 : 8)
                case .medium: strip(grid)
                default:
                    VStack(alignment: .leading, spacing: 0) {
                        if fit.thin { tx(TimeText.month(now) + " " + TimeText.weekday(now), T.Size.meta).foregroundStyle(T.text).pageText().lineLimit(1).minimumScaleFactor(0.7) }
                        num("\(grid.today)", fit.hero, weight: .heavy).foregroundStyle(Desk.ink(hue)).lineLimit(1).frame(height: fit.hero).pageText()
                    }
                    .frame(maxWidth: .infinity, alignment: .leading)
                }
            } foot: {
                if fit.full || !fit.thin && size.height < 290 { foot(grid) }
            }
        }
    }

    private var week: String {
        var c = Calendar.current; c.timeZone = TimeText.timeZone
        let n = c.component(.weekOfYear, from: now)
        return L("第 \(n) 周", "Week \(n)")
    }

    private func foot(_ grid: MonthGrid) -> some View {
        let days = grid.weeks.joined().compactMap { $0 }.count, left = days - grid.today
        var c = Calendar(identifier: .gregorian); c.timeZone = TimeText.timeZone
        let part = (Double(grid.today - 1) + now.timeIntervalSince(c.startOfDay(for: now)) / 86_400) / Double(max(days, 1))
        return DeskFoot(label: L("本月已过", "Month elapsed"), short: L("已过", "Past"), value: "\(Int((part * 100).rounded()))%",
                        trailing: left == 0 ? L("最后一天", "Last day") : L("还剩 \(left) 天", "\(left)d left"), brief: L("剩 \(left) 天", "\(left)d"), fraction: part, hue: hue, fit: fit)
    }

    private func mark(_ weekday: Int) -> String {
        L(["日", "一", "二", "三", "四", "五", "六"][weekday - 1], ["S", "M", "T", "W", "T", "F", "S"][weekday - 1])
    }

    private func cell(_ day: Int?, today: Int, font: CGFloat, box: CGFloat) -> some View {
        ZStack {
            if day == today {
                Circle().fill(LinearGradient(colors: [hue.1, hue.0], startPoint: .topLeading, endPoint: .bottomTrailing))
                    .frame(width: box, height: box).shadow(color: hue.0.opacity(0.45), radius: 9).pagePop()
            }
            if let day {
                num("\(day)", font, weight: day == today ? .heavy : .semibold)
                    .foregroundStyle(day == today ? T.readable(on: hue.1) : day < today ? T.text3 : T.text).pageText()
            }
        }
        .frame(maxWidth: .infinity).frame(height: box)
        .accessibilityHidden(day == nil)
    }

    private func names(_ grid: MonthGrid) -> some View {
        HStack(spacing: 0) {
            ForEach(grid.weekdays, id: \.self) { d in
                let on = grid.weekdays.firstIndex(of: d) == grid.weeks.first { $0.contains(grid.today) }?.firstIndex(of: grid.today)
                tx(mark(d), T.Size.meta, bold: on).foregroundStyle(on ? T.text : T.text3).pageText().frame(maxWidth: .infinity)
            }
        }
        .frame(height: 30)
        .accessibilityHidden(true)
    }

    private func month(_ grid: MonthGrid) -> some View {
        VStack(spacing: 0) {
            names(grid)
            GeometryReader { g in
                let pitch = g.size.height / CGFloat(max(grid.weeks.count, 1))
                let box = min(pitch, g.size.width / 7, 50)
                VStack(spacing: 0) {
                    ForEach(Array(grid.weeks.enumerated()), id: \.offset) { _, week in
                        HStack(spacing: 0) {
                            ForEach(0..<7, id: \.self) { cell(week[$0], today: grid.today, font: min(28, max(T.Size.min, box * 0.58)), box: box) }
                        }
                        .frame(height: pitch)
                    }
                }
            }
        }
    }

    /// 一行高放不下整月：只排这一周。
    private func strip(_ grid: MonthGrid) -> some View {
        let row = grid.weeks.first { $0.contains(grid.today) } ?? []
        return VStack(spacing: 2) {
            names(grid)
            HStack(spacing: 0) {
                ForEach(0..<7, id: \.self) { i in cell(row.indices.contains(i) ? row[i] : nil, today: grid.today, font: T.Size.name, box: 46) }
            }
        }
    }

    private func day(_ grid: MonthGrid) -> some View {
        VStack(spacing: fit.full ? 12 : 4) {
            tx(TimeText.weekday(now), T.Size.name).foregroundStyle(T.text).pageText().lineLimit(1)
            num("\(grid.today)", 68, weight: .heavy).foregroundStyle(Desk.ink(hue)).pageText().lineLimit(1).minimumScaleFactor(0.6).frame(height: 66)
            tx(TimeText.month(now), T.Size.meta, bold: false).foregroundStyle(T.text2).pageText().lineLimit(1).minimumScaleFactor(0.6)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .accessibilityElement(children: .combine)
    }
}

// MARK: 专注计时

struct BoardTimerWidget: View {
    let id: String
    let config: WidgetConfig
    let live: Bool
    let now: Date
    let size: CGSize

    var body: some View {
        if live {
            Live(id: id, config: config, size: size)
        } else {
            TimerBody(state: FocusClock(minutes: config.timerMinutes), now: now, size: size, press: {}, reset: {}, pick: { _ in })
        }
    }

    private struct Live: View {
        @ObservedObject private var timers = FocusTimers.shared
        let id: String
        let config: WidgetConfig
        let size: CGSize
        var body: some View {
            let state = timers.state(id, minutes: config.timerMinutes)
            // 走着的时候每秒重画，按结束时刻对齐，不会跳秒；停着时半分钟更新一次「几点结束」。
            TimelineView(.periodic(from: state.endsAt ?? .now, by: state.phase(Date()) == .running ? 1 : 30)) { ctx in
                TimerBody(state: state, now: max(ctx.date, Date()), size: size,
                          press: { timers.press(id, minutes: config.timerMinutes, sound: config.timerSound) },
                          reset: { timers.reset(id, minutes: config.timerMinutes) },
                          pick: { timers.pick(id, $0, minutes: config.timerMinutes) })
            }
            .id(state.endsAt)
        }
    }
}

private struct TimerBody: View {
    let state: FocusClock
    let now: Date
    let size: CGSize
    let press: () -> Void
    let reset: () -> Void
    let pick: (Int) -> Void

    private var fit: DeskFit { DeskFit(size: size) }
    private var phase: FocusClock.Phase { state.phase(now) }
    private let hue = Desk.pink
    private var minutes: String { L("\(Int(state.total / 60)) 分钟", "\(Int(state.total / 60)) min") }

    var body: some View {
        if fit.tier == .narrow {
            VStack(spacing: fit.full ? 24 : 12) {
                ring(min(86, fit.inner.width), line: 11, font: T.Size.min)
                play(T.Size.hit)
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .padding(fit.pad)
        } else {
            DeskCard(fit: fit) { if !fit.thin { head } } main: { main } foot: {
                if fit.tier == .large { choices }
                else if fit.tier != .tall {
                    if fit.thin { GlowBar(fraction: state.fraction(now), colors: hue, height: fit.bar).accessibilityHidden(true) }
                    else { DeskFoot(label: fit.tier == .small && (phase == .running || phase == .ready) ? ends : caption, short: phase == .running || phase == .ready ? ends : caption, value: "", trailing: fit.tier == .small ? "" : ends, fraction: state.fraction(now), hue: hue, fit: fit) }
                }
            }
        }
    }

    @ViewBuilder private var main: some View {
        switch fit.tier {
        case .large:
            HStack(spacing: 48) {
                ring(267, line: 31, font: T.Size.bigNumber)
                VStack(alignment: .leading, spacing: 30) {
                    DeskLegend(title: caption, sub: ends, hue: hue)
                    HStack(spacing: 14) { play(96); again(76) }
                }
            }
        case .tall where fit.full || size.width < 330:
            VStack(spacing: 18) {
                ring(min(fit.inner.width, fit.inner.height - DeskFit.head - 18 - 84 - 20), line: 31, font: min(60, fit.inner.width * 0.24))
                // 播放键正对圆环中心，重来放在它右边。
                play(84).overlay { again(T.Size.hit).offset(x: 84) }
            }
            .padding(.top, 12)
        case .tall:
            HStack(spacing: 28) {
                ring(min(fit.inner.height - 56, size.width * 0.5), line: 26, font: 48)
                VStack(spacing: 8) { play(84); again(T.Size.hit) }
            }
            .padding(.top, 8)
        default:
            HStack(spacing: 8) {
                clock(size.width < 200 ? 34 : fit.tier == .small ? 56 : T.Size.quotaHero)
                Spacer(minLength: 0)
                if fit.tier == .medium { again(T.Size.hit) }
                play(size.width < 200 ? 60 : T.Size.hit)
            }
        }
    }

    private var head: some View {
        DeskHead(title: L("专注", "Focus"), badge: minutes, hue: hue) {
            if fit.tier == .tall, size.width >= 330, phase != .ready {
                tx(phase == .running ? ends : caption, T.Size.meta, bold: phase == .done).foregroundStyle(phase == .done ? T.accent(hue.0) : T.text2).pageText()
                    .lineLimit(1).minimumScaleFactor(0.7)
            }
        }
    }

    /// 压底一排常用时长，占的高度和别的卡的进度条一样；走着的时候变淡，不能误点。
    private var choices: some View {
        let open = phase == .ready || phase == .done
        return HStack(spacing: 4) {
            ForEach([15, 25, 45, 60], id: \.self) { m in
                let on = Int(state.total / 60) == m
                Button { pick(m) } label: {
                    tx(L("\(m) 分钟", "\(m) min"), T.Size.meta, bold: on).foregroundStyle(on ? T.text : T.text2).pageText().lineLimit(1)
                        .frame(maxWidth: .infinity, maxHeight: .infinity)
                        .background(Capsule().fill(on ? T.ink(0.14) : .clear))
                        .contentShape(Rectangle().inset(by: -12))
                }
                .buttonStyle(PressStyle())
            }
        }
        .padding(4)
        .frame(height: fit.foot)
        .background(CapsulePanel())
        .opacity(open ? 1 : 0.45)
        .disabled(!open)
        .pagePop()
    }

    /// 走着写几点结束；没开始写现在开始的话几点结束。
    private var ends: String {
        switch phase {
        case .running, .ready:
            let at = TimeText.hm(state.endsAt ?? now.addingTimeInterval(state.total))
            return L(at + " 结束", "ends " + at)
        case .paused, .done: return minutes
        }
    }

    private func ring(_ side: CGFloat, line: CGFloat, font: CGFloat) -> some View {
        ZStack {
            ArcRing(fraction: state.fraction(now), colors: hue, diameter: side - line, line: line).pagePop()
            // 圆环里的数跟着圆环一起变大，不比圆环先到。
            time(font).pagePop().frame(width: side - line * 2 - 14)
        }
        .frame(width: side, height: side)
    }

    private func clock(_ font: CGFloat) -> some View { time(font).pageText() }
    private func time(_ font: CGFloat) -> some View {
        num(FocusClock.text(state.remaining(now)), font, weight: .heavy)
            .foregroundStyle(Desk.ink(hue)).lineLimit(1).minimumScaleFactor(0.5)
    }

    private var caption: String {
        switch phase {
        case .ready: L("现在开始", "Start now")
        case .running: L("进行中", "Running")
        case .paused: L("已暂停", "Paused")
        case .done: L("时间到", "Time’s up")
        }
    }

    private func play(_ side: CGFloat) -> some View {
        PlayButton(size: side, playing: phase == .running, accent: hue.0, enabled: true, action: press).pagePop()
            .accessibilityLabel(phase == .running ? L("暂停计时", "Pause timer") : L("开始计时", "Start timer"))
    }

    private func again(_ side: CGFloat) -> some View {
        IconButton(symbol: "arrow.counterclockwise", size: side, icon: side * 0.38, enabled: phase != .ready, action: reset).pagePop()
            .accessibilityLabel(L("重新计时", "Reset timer"))
    }
}

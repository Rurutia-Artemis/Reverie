import SwiftUI
import AppKit

/// 消费页的数据：按 API 价格把本机 Claude Code / Codex 记录里的 token 折成美元。
struct CostVM {
    struct Model: Identifiable {
        let id: String
        let name: String
        let usd: Double
        let tokens: Int
        let colors: (Color, Color)
    }
    struct Provider: Identifiable {
        var id: String { name }
        let name: String
        let models: [Model]          // 按金额从大到小，最多 4 项，其余并成「其他」
        let days: [Spend]            // 周期内每天，从早到今天
        /// 已经算出来的金额，只用来排序和画长短；写数字用 `known`、`knownDay`。
        var daily: [Double] { days.map(\.usd) }
        var total: Double { models.reduce(0) { $0 + $1.usd } }
    }
    var providers: [Provider] = []
    var period: CostPeriod = .week
    var dayLabels: [String] = []     // 与 daily 一一对应；空字符串不写字
    var updatedMinutes: Int? = nil
    var weekChange: Double? = nil    // 左栏：最近 7 天比前 7 天
    var scanning = false             // 还没有数完的结果：只写「正在统计」
    var unread = false               // 有记录没读到
    var now = Date()

    /// 积木只看选中的几家；nil 是全部。
    func only(_ sources: [CostProvider]?) -> CostVM {
        guard let sources else { return self }
        var vm = self
        vm.providers = providers.filter { provider in sources.contains { $0.displayName == provider.name } }
        if !providers.isEmpty { vm.unread = vm.providers.contains(where: \.spend.unread) }
        return vm
    }

    /// 界面和手机的消费数据只从这里来：没有数完的结果就是「正在统计」，一个金额也不带；
    /// 一条记录也没有时 `providers` 留空，由页面写明。模型按金额取前 4，多的并成「其他」；颜色按名次分配。
    static func make(_ result: SpendResult?, period: CostPeriod, now: Date) -> CostVM {
        var vm = CostVM()
        vm.now = now
        vm.period = period
        guard let result else { vm.scanning = true; return vm }
        vm.updatedMinutes = max(0, Int(now.timeIntervalSince(result.finishedAt) / 60))
        vm.unread = !result.unread.isEmpty
        guard result.hasRecords else { return vm }
        vm.weekChange = result.totals.weekChange
        let data = result.period(period), s = data.summary
        vm.dayLabels = labels(for: s.days, period: s.period)
        for p in s.providers {
            let palette = p.provider == .claude ? warm : p.provider == .antigravity ? violet : cool
            var models: [Model] = []
            let top = p.models.prefix(p.models.count > 4 ? 3 : 4)
            for (i, m) in top.enumerated() {
                models.append(Model(id: m.model, name: Pricing.displayName(m.model), usd: m.usd, tokens: m.tokens, colors: palette[i]))
            }
            if p.models.count > 4 {
                let rest = p.models.dropFirst(3)
                models.append(Model(id: "other", name: L("其他 \(rest.count) 个", "\(rest.count) others"), usd: rest.reduce(0) { $0 + $1.usd },
                                    tokens: rest.reduce(0) { $0 + $1.tokens }, colors: palette[3]))
            }
            vm.providers.append(Provider(name: p.provider.displayName, models: models, days: data.days[p.provider] ?? []))
        }
        return vm
    }

    static let warm: [(Color, Color)] = [
        (Color(hex: 0xFF5A36), Color(hex: 0xFF9A6E)), (Color(hex: 0xFF9500), Color(hex: 0xFFC862)),
        (Color(hex: 0xFF2D6F), Color(hex: 0xFF7AA2)), (Color(hex: 0xE0785A), Color(hex: 0xF4B299)),
    ]
    /// Antigravity：和额度页一样的紫色系。
    static let violet: [(Color, Color)] = [
        (Color(hex: 0x7B5CFF), Color(hex: 0xB59CFF)), (Color(hex: 0xC15CF0), Color(hex: 0xE6A6FF)),
        (Color(hex: 0x5E7BFF), Color(hex: 0x9FB2FF)), (Color(hex: 0xA77BD8), Color(hex: 0xD6C0F0)),
    ]
    static let cool: [(Color, Color)] = [
        (Color(hex: 0x2F7BFF), Color(hex: 0x64D2FF)), (Color(hex: 0x5E5CE6), Color(hex: 0xA5A3FF)),
        (Color(hex: 0x1FCF94), Color(hex: 0x7CF2C8)), (Color(hex: 0x14B8C8), Color(hex: 0x7EE8F0)),
    ]

    static func labels(for days: [Int], period: CostPeriod) -> [String] {
        days.enumerated().map { i, d in
            let last = i == days.count - 1
            if last { return L("今天", "Today") }
            let day = d % 100
            switch period {
            case .week:
                var c = Calendar(identifier: .gregorian); c.timeZone = CostParse.timeZone
                let date = c.date(from: DateComponents(year: d / 10000, month: d / 100 % 100, day: day)) ?? Date()
                return TimeText.weekdayShort(date)     // 七个标签挤，只写「六 日 一」/「Sat Sun Mon」
            case .month:
                // 1、5、10、15、20…；离「今天」太近的不写，免得两个字叠在一起。
                return (day == 1 || day % 5 == 0) && days.count - 1 - i >= 3 ? "\(day)" : ""
            }
        }
    }
}

enum Money {
    /// $412 / $96.3 / $4.20：大数取整，小数保留一到两位。
    static func text(_ v: Double) -> String { "$" + bare(v) }
    /// 不带 $ 的写法（圆环中间用）。
    /// `goal`：数字滚动时的终值。中途按终值的小数位写，不会从 0.00 跳成 291。
    static func bare(_ v: Double, goal: Double = 0) -> String {
        let scale = max(v, goal)
        if scale >= 100 { return String(Int(v.rounded())) }
        if scale >= 10 { return String(format: "%.1f", v) }
        return String(format: "%.2f", v)
    }
    static func tokens(_ n: Int) -> String {
        if n >= 1_000_000_000 { return String(format: "%.2fB", Double(n) / 1_000_000_000) }
        if n >= 1_000_000 { return String(format: "%.1fM", Double(n) / 1_000_000) }
        if n >= 1_000 { return String(format: "%.0fK", Double(n) / 1_000) }
        return "\(n)"
    }
}

extension CostVM {
    var total: Double { providers.reduce(0) { $0 + $1.total } }
    /// 每天三家合计，与 dayLabels 一一对应。只用来画长短；写数字用 `knownDay`。
    var dayTotals: [Double] {
        (0..<dayLabels.count).map { i in providers.reduce(0) { $0 + ($1.daily.indices.contains(i) ? $1.daily[i] : 0) } }
    }
    /// 几家合计，连同漏算的东西；还没数完时没有。
    var spend: Spend? {
        guard !scanning else { return nil }
        return providers.reduce(Spend(unread: providers.isEmpty && unread)) { $0 + $1.spend }
    }
    /// 能写出来的合计；nil 写「—」。
    var knownTotal: Double? { spend?.known }
    /// 第几天的合计，规矩同 `knownTotal`；没有这一天的数据也是 nil。
    func knownDay(_ i: Int) -> Double? {
        guard !providers.isEmpty, dayLabels.indices.contains(i) else { return nil }
        return providers.reduce(Spend()) { $0 + ($1.days.indices.contains(i) ? $1.days[i] : Spend(unread: true)) }.known
    }
    /// 几家之间、几天之间能不能比：哪一笔漏算了都不行，占比和「哪天最高」就写「—」。
    var comparable: Bool { spend?.complete == true }
    /// 左栏和额度页的「今天」：没数完、没有记录、有记录没读到，都没有这个数，那一行也不出。
    var today: Double? { unread ? nil : knownDay(dayLabels.count - 1) }
    /// 圆环里放不下两段字，没读全时只写标记，时段看旁边的切换。
    var ringName: String { unread ? L("部分未读取", "Some unread") : periodName }
    /// 总额旁边的周期名；有记录没读到时在这里注明。
    var periodName: String {
        if unread { return period == .week ? L("近 7 天 · 部分未读取", "7 days · some unread") : L("本月 · 部分未读取", "Month · some unread") }
        return period == .week ? L("近 7 天", "Last 7 days") : L("本月", "This month")
    }
    /// 没有金额可写时，积木里的那句话。
    var emptyNote: String {
        scanning ? L("正在统计", "Calculating") : unread ? L("部分记录未读取", "Some records unavailable") : L("暂无消费明细", "No spend data")
    }
    /// 本月 25 根柱子算「多」：柱子变细、只在今天那根上写金额。
    var many: Bool { dayLabels.count > 10 }
}

extension CostVM.Provider {
    /// 来源主色，和额度页一致：Claude 橙、Codex 蓝、Antigravity 紫。
    var colors: (Color, Color) { QuotaColors.provider(name) }
    /// 示例用：每天都没漏算；`unread` 是整家没读到。
    init(name: String, models: [CostVM.Model], daily: [Double], unread: Bool = false) {
        self.init(name: name, models: models, days: daily.map { Spend(usd: $0, unread: unread) })
    }
    var isZero: Bool { total <= 0 }
    /// 合计，连同漏算的东西。
    var spend: Spend { Spend(usd: total, unpriced: days.reduce(0) { $0 + $1.unpriced }, unread: days.contains(where: \.unread)) }
    /// 能写出来的合计；nil 写「—」。
    var known: Double? { spend.known }
    /// 合计为 0 时代替模型明细的那句话。
    var zeroNote: String {
        let s = spend
        if s.unread { return L("部分记录未读取", "Some records unavailable") }
        return s.unpriced > 0 ? L("\(s.unpriced) 条缺价未计", "\(s.unpriced) unpriced") : L("这段时间没用", "No use in this period")
    }
}

extension Figure {
    /// 花费的写法同 `init(money:)`；不知道是多少（nil）时写「—」，不写 0。给 `dollarColor` 时同 `init(amount:)`。
    init(spend v: Double?, _ size: CGFloat, dollar: CGFloat = 0.6, dollarColor: Color? = nil, ink: Ink) {
        guard let v else { self.init("—", size, weight: .heavy, ink: ink); return }
        if let dollarColor { self.init(amount: v, size, dollar: dollar, dollarColor: dollarColor, ink: ink) }
        else { self.init(money: v, size, dollar: dollar, ink: ink) }
    }
}

/// 同一家里各模型的深浅：第一名满色，往后越来越淡。
let costShades: [Double] = [1, 0.58, 0.32, 0.18]

/// 「$1536」：$ 小一号、细一点，数字本身粗。
func costMoney(_ v: Double, _ size: CGFloat, goal: Double = 0) -> Text {
    num("$", (size * 0.6).rounded(), weight: .semibold) + num(v <= 0 ? "0" : Money.bare(v, goal: goal), size, weight: .heavy)
}
/// 来源金额的颜色，给会滚的数字用。
func costProviderInk(_ p: CostVM.Provider) -> Figure.Ink { p.isZero ? .flat(T.text3) : .fade(T.numberColors(p.colors.0, p.colors.1)) }
/// 来源金额：上浅下深的来源色；这段时间没用时灰掉。
func costProviderStyle(_ p: CostVM.Provider) -> AnyShapeStyle {
    p.isZero ? AnyShapeStyle(T.text3)
             : AnyShapeStyle(LinearGradient(colors: T.numberColors(p.colors.0, p.colors.1), startPoint: .top, endPoint: .bottom))
}
/// 总额的颜色，同 `costLeadStyle`。
func costLeadInk(_ vm: CostVM) -> Figure.Ink { costLeadProvider(vm).map { .fade(T.numberColors($0.colors.0, $0.colors.1)) } ?? .flat(T.text) }
/// 柱子、圆环、色点的来源渐变（上浅下深）。
func costFill(_ c: (Color, Color)) -> LinearGradient { LinearGradient(colors: [c.1, c.0], startPoint: .top, endPoint: .bottom) }

/// 消费页（2304×528）：左栏切换周期、今天、本周比上周；右边按「消费样式」画总环 / 排行 / 趋势。
struct CostPage: View {
    let vm: CostVM
    var style: CostStyle = .ring
    let onSelectPage: (Int) -> Void
    var onPeriod: (CostPeriod) -> Void = { _ in }

    var body: some View {
        ZStack(alignment: .topLeading) {
            PageBackdrop(kind: .cost).pageBack()
            SideRail(now: vm.now) { railTop }
            content.environment(\.spendPeriod, vm.period)
            HoverNav(active: 2, onSelect: onSelectPage)
        }
        .frame(width: Stage.canvas.width, height: Stage.canvas.height)
    }

    @ViewBuilder private var railTop: some View {
        tx("Spend", T.Size.pageTitle).foregroundStyle(T.text).pageText()
        PeriodSwitch(active: vm.period, onSelect: onPeriod).pagePop().padding(.top, 10)
        RailDivider()
        if let today = vm.today {
            SpendToday(value: today)
        }
        if let change = vm.weekChange {
            tx(L("本周比上周", "vs last week"), T.Size.railLabel, bold: false).foregroundStyle(T.text2).pageText().padding(.top, 18)
            let pct = Int((change * 100).rounded())
            num((pct > 0 ? "+" : "") + "\(pct)%", T.Size.railValue2, weight: .heavy)
                .foregroundStyle(pct > 0 ? T.warn : T.good).pageText()
        }
    }

    @ViewBuilder private var content: some View {
        if vm.providers.isEmpty {
            VStack(spacing: 18) {
                Image(systemName: vm.scanning ? "hourglass" : "doc.text.magnifyingglass").font(.system(size: 44, weight: .semibold)).foregroundStyle(T.text2)
                tx(vm.scanning ? L("正在统计本机的使用记录，第一次要几十秒…", "Counting local usage records — the first run takes a few seconds…") : vm.unread ? vm.emptyNote : L("本机没有找到 Claude Code、Codex 或 Antigravity 的使用记录", "No Claude Code, Codex or Antigravity usage records found on this Mac"),
                   T.Size.railLabel, bold: false).foregroundStyle(T.text.opacity(0.85)).multilineTextAlignment(.center).lineSpacing(10)
            }
            .frame(width: Stage.cardsRight - Stage.cardsX, height: Stage.canvas.height)
            .padding(.leading, Stage.cardsX)
        } else {
            Group {
                switch style {
                case .ring: CostRingLayout(vm: vm)
                case .rank: CostRankLayout(vm: vm)
                case .trend: CostTrendLayout(vm: vm)
                }
            }
            .frame(width: Stage.cardsRight - Stage.cardsX, height: Stage.cardHeight, alignment: .topLeading)
            .padding(.leading, Stage.cardsX).padding(.top, Stage.cardTop)
        }
    }
}

/// 左栏的「今天」和金额，额度页也有，翻页时走过去。
struct SpendToday: View {
    let value: Double
    var body: some View {
        let label = tx(L("今天", "Today"), T.Size.railLabel, bold: false).foregroundStyle(T.text2), figure = Figure(money: value, T.Size.railValue, ink: .flat(T.text))
        label.flowSpot(.todayLabel, .text(label))
        RollFigure(figure: figure) { $0.lineLimit(1).minimumScaleFactor(0.7) }.flowSpot(.today, .figure(figure, .leading))
    }
}

/// 「7 天 / 本月」切换，和右上角页面切换同一种胶囊。
struct PeriodSwitch: View {
    let active: CostPeriod
    let onSelect: (CostPeriod) -> Void
    var body: some View {
        HStack(spacing: 4) {
            ForEach(CostPeriod.allCases) { p in
                Button {
                    guard p != active else { return }
                    MotionGate.periodTapped(p)
                    onSelect(p)
                } label: {
                    tx(p.title, T.Size.meta, bold: p == active)
                        .foregroundStyle(p == active ? T.text : T.text2)
                        // 英文「7 days / Month」比中文宽，内边距收一点，整条不伸出左栏、不碰到卡片。
                        .padding(.horizontal, Lang.current == .en ? 9 : 18).padding(.vertical, 6)
                        .background(Capsule().fill(p == active ? T.ink(0.14) : .clear))
                        .contentShape(Rectangle().inset(by: -16))
                }
                .buttonStyle(PressStyle())
            }
        }
        .padding(4)
        .background(CapsulePanel())
        .fixedSize()
    }
}

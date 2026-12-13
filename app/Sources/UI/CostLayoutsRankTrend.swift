import SwiftUI

// 消费页「排行」「趋势」两种样式。左边面板与总环同位同宽（464），右边面板 1528 宽。

/// 左边面板宽度：三种样式一样，切样式时左边不跳。
let costHeroWidth: CGFloat = 464

/// 花得最多的那家（同额按 Claude、Codex、Antigravity 的顺序）；没有花费时为 nil。
private func leadProvider(_ vm: CostVM) -> CostVM.Provider? {
    vm.providers.enumerated().filter { !$0.element.isZero }
        .max { ($0.element.total, -$0.offset) < ($1.element.total, -$1.offset) }?.element
}

/// 周期总额的颜色：花得最多的那家的颜色（Claude 橙、Codex 蓝、Antigravity 紫），深色主题上浅下深；没有花费时主文字色。
func costLeadStyle(_ vm: CostVM) -> AnyShapeStyle {
    guard let p = leadProvider(vm) else { return AnyShapeStyle(T.text) }
    return AnyShapeStyle(LinearGradient(colors: T.numberColors(p.colors.0, p.colors.1), startPoint: .top, endPoint: .bottom))
}

/// 「$1536」：$ 用次要文字色、小一号，数字用给定颜色。
private func costAmount(_ v: Double, _ size: CGFloat, dollar: CGFloat = 0.6, dollarColor: Color = T.text2, style: AnyShapeStyle = AnyShapeStyle(T.text)) -> Text {
    num("$", (size * dollar).rounded(), weight: .semibold).foregroundStyle(dollarColor)
        + num(v <= 0 ? "0" : Money.bare(v), size, weight: .heavy).foregroundStyle(style)
}

/// 左边面板上半部：周期名 + 大总额。
private struct CostHeroTotal: View {
    let vm: CostVM
    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            tx(vm.periodName, T.Size.railLabel, bold: false).foregroundStyle(T.text2).frame(height: 32, alignment: .leading)
            costAmount(vm.total, T.Size.costHeroTotal, dollar: 0.5, style: costLeadStyle(vm))
                .lineLimit(1).minimumScaleFactor(0.6).frame(height: 124, alignment: .leading).padding(.top, 6)
        }
    }
}

private let pastOpacity = 0.6
/// 彩色光晕强度：浅色主题减半，免得发脏。
private var costGlow: Double { T.palette.isLight ? 0.5 : 1 }

// MARK: - 排行

struct CostRankLayout: View {
    let vm: CostVM

    var body: some View {
        HStack(spacing: Stage.gap) {
            CostRankHero(vm: vm).frame(width: costHeroWidth, height: Stage.cardHeight).background(Panel())
            CostRankLanes(vm: vm).frame(maxWidth: .infinity, maxHeight: .infinity).background(Panel())
        }
    }
}

/// 排行左边：总额 + 占比条 + 日均 / 最高一天。
struct CostRankHero: View {
    let vm: CostVM

    var body: some View {
        let totals = vm.dayTotals
        let peak = totals.max() ?? 0
        let peakIdx = totals.firstIndex(of: peak) ?? 0
        let isToday = peakIdx == totals.count - 1
        let dayLabel = vm.dayLabels.indices.contains(peakIdx) ? vm.dayLabels[peakIdx] : ""
        let peakName = isToday ? L("今天", "today") : vm.period == .month ? L("\(peakIdx + 1) 日", "day \(peakIdx + 1)") : TimeText.weekdayFull(short: dayLabel)
        return VStack(alignment: .leading, spacing: 0) {
            CostHeroTotal(vm: vm)
            CostShareBar(providers: vm.providers).frame(height: 44).padding(.top, 44)
            Spacer(minLength: 0)
            HStack(spacing: 0) {
                stat(L("日均", "Daily avg"), vm.total / Double(max(totals.count, 1)))
                stat(L("\(peakName)最高", "Peak · \(peakName)"), peak)
            }
        }
        .padding(.vertical, 32).padding(.horizontal, 40)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
    }

    private func stat(_ label: String, _ v: Double) -> some View {
        VStack(alignment: .leading, spacing: 2) {
            tx(label, T.Size.railLabel, bold: false).foregroundStyle(T.text2).lineLimit(1)
            costAmount(v, T.Size.costStat).lineLimit(1).fixedSize()
        }
        .frame(maxWidth: .infinity, alignment: .leading)
    }
}

/// 排行右边：三家按金额排的三条通栏，每条高 160。trackWidth 是横条满长（原版 860，网格积木按宽度收窄）。
struct CostRankLanes: View {
    let vm: CostVM
    var trackWidth: CGFloat = 860

    var body: some View {
        // 按金额从高到低，同额保持 Claude、Codex、Antigravity 的顺序。
        let ranked = vm.providers.prefix(3).enumerated().sorted { ($0.element.total, -$0.offset) > ($1.element.total, -$1.offset) }.map(\.element)
        // 只在为 0 时特殊处理；金额再小也按真实比例算，不拿 0.0001 当分母。
        let lead = ranked.first?.total ?? 0
        let sum = vm.total
        return VStack(spacing: 0) {
            ForEach(Array(ranked.enumerated()), id: \.offset) { r, p in
                CostRankLane(rank: r + 1, provider: p, ofLead: lead > 0 ? p.total / lead : 0, ofTotal: sum > 0 ? p.total / sum : 0, trackW: trackWidth)
                    .frame(height: 160)
                    .overlay(alignment: .top) { if r > 0 { Rectangle().fill(T.ink(0.07)).frame(height: 1).padding(.horizontal, 40) } }
            }
        }
        .frame(maxHeight: .infinity, alignment: .top)
    }
}

/// 三家占比：一条分段胶囊，每段至少 44 宽。
private struct CostShareBar: View {
    let providers: [CostVM.Provider]
    var body: some View {
        GeometryReader { g in
            let act = providers.filter { !$0.isZero }
            let room = g.size.width - 6 * CGFloat(max(act.count - 1, 0))
            let total = act.reduce(0) { $0 + $1.total }
            let raw = act.map { total > 0 ? room * CGFloat($0.total / total) : 0 }
            // 不到 44 的抬到 44，多出来的从够宽的段里按比例扣。
            let lift = raw.reduce(0) { $0 + max(0, 44 - $1) }
            let wide = raw.filter { $0 > 44 }.reduce(0, +)
            let widths = raw.map { $0 <= 44 ? 44 : $0 - lift * $0 / max(wide, 1) }
            HStack(spacing: 6) {
                ForEach(Array(act.enumerated()), id: \.offset) { i, p in
                    Capsule().fill(LinearGradient(colors: [p.colors.0, p.colors.1], startPoint: .leading, endPoint: .trailing))
                        .frame(width: max(44, widths[i]))
                }
            }
        }
    }
}

/// 排行一条：名次 | 名字和占比 | 横条（按最多那家的比例，条里按模型分段）| 金额；横条下面是模型明细。
private struct CostRankLane: View {
    let rank: Int
    let provider: CostVM.Provider
    let ofLead: Double
    let ofTotal: Double
    static let trackX: CGFloat = 372
    var trackW: CGFloat = 860
    static let trackH: CGFloat = 60

    var body: some View {
        let p = provider
        ZStack(alignment: .topLeading) {
            num("\(rank)", T.Size.costRankNo, weight: .heavy).foregroundStyle(T.text3).offset(x: 40, y: 24)
            num(p.name, T.Size.costRankName, weight: .heavy).foregroundStyle(p.isZero ? T.text2 : T.text)
                .lineLimit(1).minimumScaleFactor(0.8).frame(width: 250, alignment: .leading).offset(x: 108, y: 24)
            num(percent, T.Size.railLabel, weight: .regular).foregroundStyle(T.text2).offset(x: 108, y: 70)
            track.offset(x: Self.trackX, y: 30)
            models.offset(x: Self.trackX, y: 106)
            costAmount(p.total, T.Size.costRankAmount, style: AnyShapeStyle(p.isZero ? T.text3 : T.text))
                .lineLimit(1).minimumScaleFactor(0.6)       // 横条右端到面板右边只有 256 宽，五位数时缩小而不压到横条
                .frame(width: 240, alignment: .trailing)
                .frame(maxWidth: .infinity, alignment: .trailing).padding(.trailing, 40).offset(y: 18)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
    }

    private var percent: String {
        if provider.isZero { return "0%" }
        let v = ofTotal * 100
        return v < 1 ? "<1%" : "\(Int(v.rounded()))%"
    }

    private var track: some View {
        let p = provider
        let w = max(Self.trackH, trackW * CGFloat(ofLead))
        return ZStack(alignment: .leading) {
            Capsule().fill(T.ink(0.06))
            if !p.isZero {
                let segs = segments(width: w)
                let room = w - 4 * CGFloat(max(segs.count - 1, 0))
                HStack(spacing: 4) {
                    ForEach(Array(segs.enumerated()), id: \.offset) { _, s in
                        Rectangle().fill(LinearGradient(colors: [p.colors.0, p.colors.1], startPoint: .leading, endPoint: .trailing))
                            .opacity(s.shade).frame(width: max(0, room * CGFloat(s.share)))
                    }
                }
                .frame(width: w, alignment: .leading)
                .clipShape(Capsule())
                .shadow(color: p.colors.0.opacity(0.42 * costGlow), radius: 11)
            }
        }
        .frame(width: trackW, height: Self.trackH)
    }

    /// 条够长才按模型分段：不到 28 宽的尾段并成一段，并完还不到 8 宽就归进前一段，免得出现碎片。
    private func segments(width w: CGFloat) -> [(share: Double, shade: Double)] {
        let p = provider
        let total = p.total
        guard w >= 140, total > 0 else { return [(1, 1)] }
        var parts: [(Double, Double)] = []
        var tail = 0.0, tailShade: Double? = nil
        for (i, m) in p.models.prefix(4).enumerated() {
            let shade = costShades[min(i, 3)]
            if CGFloat(m.usd / total) * w >= 28 && tail == 0 { parts.append((m.usd, shade)) }
            else { tail += m.usd; tailShade = tailShade ?? shade }
        }
        if CGFloat(tail / total) * w >= 8 { parts.append((tail, tailShade ?? 1)) }
        else if !parts.isEmpty { parts[parts.count - 1].0 += tail }
        let sum = parts.reduce(0) { $0 + $1.0 }
        guard sum > 0 else { return [(1, 1)] }
        return parts.map { ($0.0 / sum, $0.1) }
    }

    private var models: some View {
        let p = provider
        return HStack(spacing: 34) {
            if p.isZero {
                tx(L("这段时间没用", "No use in this period"), T.Size.meta, bold: false).foregroundStyle(T.text3)
            } else {
                ForEach(Array(p.models.prefix(4).enumerated()), id: \.offset) { i, m in
                    HStack(spacing: 0) {
                        Circle().fill(p.colors.0).frame(width: 14, height: 14).opacity(costShades[min(i, 3)]).padding(.trailing, 10)
                        tx(m.name, T.Size.meta, bold: false).foregroundStyle(T.text2).lineLimit(1)
                        num(Money.text(m.usd), T.Size.meta, weight: .semibold).foregroundStyle(T.text).padding(.leading, 10)
                    }
                    .fixedSize()
                }
            }
        }
        .frame(height: 30)
    }
}

// MARK: - 趋势

struct CostTrendLayout: View {
    let vm: CostVM

    var body: some View {
        HStack(spacing: Stage.gap) {
            CostTrendHero(vm: vm).frame(width: costHeroWidth, height: Stage.cardHeight).background(Panel())
            CostTrendChart(vm: vm).frame(maxWidth: .infinity, maxHeight: .infinity).background(Panel())
        }
    }
}

/// 趋势左边：总额 + 三家金额。
struct CostTrendHero: View {
    let vm: CostVM

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            CostHeroTotal(vm: vm)
            Spacer(minLength: 0)
            ForEach(Array(vm.providers.prefix(3).enumerated()), id: \.offset) { i, p in
                HStack(spacing: 0) {
                    Circle().fill(p.isZero ? AnyShapeStyle(T.ink(0.16)) : AnyShapeStyle(LinearGradient(colors: [p.colors.1, p.colors.0], startPoint: .top, endPoint: .bottom)))
                        .frame(width: 18, height: 18).padding(.trailing, 14)
                    num(p.name, T.Size.costSourceName, weight: .heavy).foregroundStyle(p.isZero ? T.text2 : T.text).lineLimit(1)
                    Spacer(minLength: 12)
                    costAmount(p.total, T.Size.costStat, dollarColor: p.isZero ? T.text3 : T.text2,
                               style: AnyShapeStyle(p.isZero ? T.text3 : T.text)).lineLimit(1).fixedSize()
                }
                .frame(height: 68)
                .overlay(alignment: .top) { if i > 0 { Rectangle().fill(T.ink(0.07)).frame(height: 1) } }
            }
        }
        .padding(.vertical, 32).padding(.horizontal, 40)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
    }
}

/// 趋势右边：每天一列。7 天每天三家并排三根、柱上写当天合计；本月每天一根三家叠起来、不写金额。今天那列垫一块浅底。
struct CostTrendChart: View {
    let vm: CostVM

    var body: some View {
        let many = vm.period == .month     // 本月从 1 日起就画叠柱：月初只有几天时三根并排也放不下
        let totals = vm.dayTotals
        let n = totals.count
        let rawPeak = many ? (totals.max() ?? 0) : (vm.providers.flatMap(\.daily).max() ?? 0)
        let peak = rawPeak > 0 ? rawPeak : 1
        HStack(spacing: 0) {
            ForEach(0..<n, id: \.self) { i in
                let today = i == n - 1
                VStack(spacing: 0) {
                    if !many {
                        costAmount(totals[i], today ? T.Size.costDayToday : T.Size.costDay, dollar: 0.7,
                                   style: AnyShapeStyle(today ? T.text : T.text2))
                            .lineLimit(1).fixedSize().frame(height: 40)
                    }
                    Group {
                        if many { stack(day: i, peak: peak, today: today) } else { triple(day: i, peak: peak, today: today) }
                    }
                    .frame(maxHeight: .infinity, alignment: .bottom).padding(.top, many ? 4 : 10)
                    tx(vm.dayLabels.indices.contains(i) ? vm.dayLabels[i] : "", many ? T.Size.meta : T.Size.railLabel, bold: today)
                        .foregroundStyle(today ? T.text : T.text3).lineLimit(1).fixedSize()
                        .frame(height: 32).padding(.top, 10)
                }
                .padding(.top, 10).padding(.bottom, 8)
                .frame(maxWidth: .infinity, maxHeight: .infinity)
                .background(RoundedRectangle(cornerRadius: many ? 22 : 32, style: .continuous).fill(today ? T.ink(0.055) : .clear))
            }
        }
        .padding(.top, 20).padding(.bottom, 18).padding(.horizontal, many ? 28 : 32)
    }

    /// 7 天：三家并排，各自按最高的一根定高；没用的那家画一个灰圆。
    private func triple(day i: Int, peak: Double, today: Bool) -> some View {
        HStack(alignment: .bottom, spacing: 10) {
            ForEach(Array(vm.providers.prefix(3).enumerated()), id: \.offset) { _, p in
                let v = p.daily.indices.contains(i) ? p.daily[i] : 0
                if v <= 0 {
                    Capsule().fill(T.ink(0.10)).frame(width: 52, height: 52)
                } else {
                    Capsule().fill(LinearGradient(colors: [p.colors.1, p.colors.0], startPoint: .top, endPoint: .bottom))
                        .frame(width: 52, height: max(52, 318 * CGFloat(v / peak)))
                        .opacity(today ? 1 : pastOpacity)
                        .shadow(color: today ? p.colors.0.opacity(0.55 * costGlow) : .clear, radius: 8)
                }
            }
        }
    }

    /// 本月：一根叠三家（第一家在最下面），段间留 3 的缝。
    private func stack(day i: Int, peak: Double, today: Bool) -> some View {
        let parts = vm.providers.prefix(3).compactMap { p -> (Double, (Color, Color))? in
            let v = p.daily.indices.contains(i) ? p.daily[i] : 0
            return v > 0 ? (v, p.colors) : nil
        }
        let sum = parts.reduce(0) { $0 + $1.0 }
        let h = max(34, 366 * CGFloat(sum / peak)) - 3 * CGFloat(max(parts.count - 1, 0))
        return VStack(spacing: 3) {
            ForEach(Array(parts.enumerated().reversed()), id: \.offset) { _, part in
                Rectangle().fill(LinearGradient(colors: [part.1.1, part.1.0], startPoint: .top, endPoint: .bottom))
                    .frame(width: 34, height: max(6, h * CGFloat(part.0 / sum)))
            }
        }
        .clipShape(RoundedRectangle(cornerRadius: 17, style: .continuous))
        .opacity(today ? 1 : pastOpacity)
    }
}

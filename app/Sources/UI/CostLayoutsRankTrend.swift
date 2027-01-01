import SwiftUI

// 消费页「排行」「趋势」两种样式。左边面板与总环同位同宽（432），右边面板 1448 宽。

/// 左边面板宽度：三种样式一样，切样式时左边不跳。
let costHeroWidth: CGFloat = 432

/// 花得最多的那家（同额按 Claude、Codex、Antigravity 的顺序）；没有花费时为 nil。
func costLeadProvider(_ vm: CostVM) -> CostVM.Provider? {
    vm.providers.enumerated().filter { !$0.element.isZero }
        .max { ($0.element.total, -$0.offset) < ($1.element.total, -$1.offset) }?.element
}

/// 周期总额的颜色：花得最多的那家的颜色（Claude 橙、Codex 蓝、Antigravity 紫），深色主题上浅下深；没有花费时主文字色。
func costLeadStyle(_ vm: CostVM) -> AnyShapeStyle {
    guard let p = costLeadProvider(vm) else { return AnyShapeStyle(T.text) }
    return AnyShapeStyle(LinearGradient(colors: T.numberColors(p.colors.0, p.colors.1), startPoint: .top, endPoint: .bottom))
}

/// 左边面板上半部：大总额，下面是周期切换；切换放在别处时上面写周期名。
private struct CostHeroTotal: View {
    let vm: CostVM
    var onPeriod: ((CostPeriod) -> Void)? = nil
    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            if onPeriod == nil {
                RollLine(line: vm.periodName) { tx($0, T.Size.railLabel, bold: false).foregroundStyle(T.text2).frame(height: 32, alignment: .leading) }.pageText().padding(.bottom, 6)
            }
            let figure = SpendFigure.make(vm.knownTotal, T.Size.costHeroTotal, dollar: 0.5, dollarColor: T.text2, ink: costLeadInk(vm))
            RollFigure(figure: figure) { $0.lineLimit(1).minimumScaleFactor(0.5).frame(height: 124, alignment: .leading) }
                .flowSpot(.total, .figure(figure, .leading))
            if let onPeriod {
                HStack(spacing: 14) {
                    PeriodSwitch(active: vm.period, onSelect: onPeriod).pagePop()
                    if vm.unread { tx(CostVM.unreadMark, T.Size.meta, bold: false).foregroundStyle(T.text2).lineLimit(1).fixedSize().pageText() }
                }
                .padding(.top, 10)
            }
        }
    }
}

private let pastOpacity = 0.6
/// 彩色光晕强度：浅色主题减半，免得发脏。
private var costGlow: Double { T.palette.isLight ? 0.5 : 1 }

// MARK: - 排行

struct CostRankLayout: View {
    let vm: CostVM
    var onPeriod: (CostPeriod) -> Void = { _ in }

    var body: some View {
        HStack(spacing: Stage.gap) {
            CostRankHero(vm: vm, onPeriod: onPeriod).frame(width: costHeroWidth, height: Stage.cardHeight).background(Panel().flowSpot(.panel(0), .panel(32)))
            CostRankLanes(vm: vm).frame(maxWidth: .infinity, maxHeight: .infinity).background(Panel().flowSpot(.panel(1), .panel(32)))
        }
    }
}

/// 排行左边：总额 + 占比条 + 日均 / 最高一天。
struct CostRankHero: View {
    let vm: CostVM
    var onPeriod: ((CostPeriod) -> Void)? = nil

    var body: some View {
        let totals = vm.dayTotals
        let peak = totals.max() ?? 0
        let peakIdx = totals.firstIndex(of: peak) ?? 0
        let isToday = peakIdx == totals.count - 1
        let dayLabel = vm.dayLabels.indices.contains(peakIdx) ? vm.dayLabels[peakIdx] : ""
        // 哪天漏算了就不知道哪天最高，不点名。
        let peakName = isToday ? L("今天", "today") : vm.period == .month ? L("\(peakIdx + 1) 日", "day \(peakIdx + 1)") : TimeText.weekdayFull(short: dayLabel)
        return VStack(alignment: .leading, spacing: 0) {
            CostHeroTotal(vm: vm, onPeriod: onPeriod)
            CostShareBar(providers: vm.providers).pageBar().frame(height: 44).padding(.top, onPeriod == nil ? 44 : 30)
            Spacer(minLength: 0)
            HStack(spacing: 0) {
                stat(L("日均", "Daily avg"), vm.knownTotal.map { $0 / Double(max(totals.count, 1)) })
                if vm.comparable { stat(L("\(peakName)最高", "Peak · \(peakName)"), peak) } else { stat(L("最高", "Peak"), nil) }
            }
        }
        .padding(.vertical, 32).padding(.horizontal, 40)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
    }

    private func stat(_ label: String, _ v: Double?) -> some View {
        VStack(alignment: .leading, spacing: 2) {
            RollLine(line: label) { tx($0, T.Size.railLabel, bold: false).foregroundStyle(T.text2).lineLimit(1) }
            RollFigure(figure: SpendFigure.make(v, T.Size.costStat, dollarColor: T.text2, ink: .flat(T.text))) { $0.lineLimit(1).fixedSize() }
        }
        .pageText()
        .frame(maxWidth: .infinity, alignment: .leading)
    }
}

/// 排行右边：三家按金额排的三条通栏，每条高 160。trackWidth 是横条满长（原版 780，网格积木按宽度收窄）。
struct CostRankLanes: View {
    let vm: CostVM
    var trackWidth: CGFloat = 780

    var body: some View {
        // 按金额从高到低，同额保持 Claude、Codex、Antigravity 的顺序。
        let ranked = vm.providers.prefix(3).enumerated().sorted { ($0.element.total, -$0.offset) > ($1.element.total, -$1.offset) }.map(\.element)
        // 只在为 0 时特殊处理；金额再小也按真实比例算，不拿 0.0001 当分母。
        let lead = ranked.first?.total ?? 0
        let sum = vm.total
        return VStack(spacing: 0) {
            ForEach(Array(ranked.enumerated()), id: \.offset) { r, p in
                CostRankLane(rank: r + 1, provider: p, ofLead: lead > 0 ? p.total / lead : 0, ofTotal: !vm.comparable ? nil : sum > 0 ? p.total / sum : 0, trackW: trackWidth)
                    .frame(height: 160)
                    .overlay(alignment: .top) { if r > 0 { Rectangle().fill(T.ink(0.07)).frame(height: 1).pageBar().padding(.horizontal, 40) } }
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
    let ofTotal: Double?         // 占几家合计的多少；有漏算时不知道
    static let trackX: CGFloat = 372
    var trackW: CGFloat = 780
    static let trackH: CGFloat = 60

    var body: some View {
        let p = provider
        ZStack(alignment: .topLeading) {
            num("\(rank)", T.Size.costRankNo, weight: .heavy).foregroundStyle(T.text3).pageText().offset(x: 40, y: 24)
            RollLine(line: p.name) { num($0, T.Size.costRankName, weight: .heavy).foregroundStyle(p.isZero ? T.text2 : T.text).lineLimit(1).minimumScaleFactor(0.8) }
                .flowSpot(.name(p.name), .text(num(p.name, T.Size.costRankName, weight: .heavy).foregroundStyle(p.isZero ? T.text2 : T.text)))
                .frame(width: 250, alignment: .leading).offset(x: 108, y: 24)
            num(percent, T.Size.railLabel, weight: .regular).foregroundStyle(T.text2).pageText().offset(x: 108, y: 70)
            track.pageBar().offset(x: Self.trackX, y: 30)
            models.pageText().offset(x: Self.trackX, y: 106)
            RollFigure(figure: SpendFigure.make(p.known, T.Size.costRankAmount, dollarColor: T.text2, ink: .flat(p.isZero ? T.text3 : T.text)), align: .trailing) {
                $0.lineLimit(1).minimumScaleFactor(0.6)       // 横条右端到面板右边只有 256 宽，五位数时缩小而不压到横条
                    .frame(width: 240, alignment: .trailing)
            }
                .pageText().frame(maxWidth: .infinity, alignment: .trailing).padding(.trailing, 40).offset(y: 18)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
    }

    private var percent: String {
        guard let ofTotal else { return "—" }
        if provider.isZero { return "0%" }
        let v = ofTotal * 100
        return v < 1 ? "<1%" : "\(Int(v.rounded()))%"
    }

    private var track: some View {
        RollingValue(value: ofLead) { track($0) }
    }

    private func track(_ share: Double) -> some View {
        let p = provider
        let w = max(Self.trackH, trackW * CGFloat(share))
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
                tx(p.zeroNote, T.Size.meta, bold: false).foregroundStyle(T.text3)
            } else {
                ForEach(Array(p.models.prefix(4).enumerated()), id: \.offset) { i, m in
                    HStack(spacing: 0) {
                        Circle().fill(p.colors.0).frame(width: 14, height: 14).opacity(costShades[min(i, 3)]).padding(.trailing, 10)
                        tx(m.name, T.Size.meta, bold: false).foregroundStyle(T.text2).lineLimit(1)
                        RollFigure(figure: Figure(SpendFigure.text(m.usd), T.Size.meta, weight: .semibold, ink: .flat(T.text))) { $0 }.padding(.leading, 10)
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
    var onPeriod: (CostPeriod) -> Void = { _ in }

    var body: some View {
        HStack(spacing: Stage.gap) {
            CostTrendHero(vm: vm, onPeriod: onPeriod).frame(width: costHeroWidth, height: Stage.cardHeight).background(Panel().flowSpot(.panel(0), .panel(32)))
            CostTrendChart(vm: vm).frame(maxWidth: .infinity, maxHeight: .infinity).background(Panel().flowSpot(.panel(1), .panel(32)))
        }
    }
}

/// 趋势左边：总额 + 三家金额。
struct CostTrendHero: View {
    let vm: CostVM
    var onPeriod: ((CostPeriod) -> Void)? = nil

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            CostHeroTotal(vm: vm, onPeriod: onPeriod)
            Spacer(minLength: 0)
            ForEach(Array(vm.providers.prefix(3).enumerated()), id: \.offset) { i, p in
                HStack(spacing: 0) {
                    Circle().fill(p.isZero ? AnyShapeStyle(T.ink(0.16)) : AnyShapeStyle(LinearGradient(colors: [p.colors.1, p.colors.0], startPoint: .top, endPoint: .bottom)))
                        .frame(width: 18, height: 18).pagePop().padding(.trailing, 14)
                    num(p.name, T.Size.costSourceName, weight: .heavy).foregroundStyle(p.isZero ? T.text2 : T.text).lineLimit(1)
                        .flowSpot(.name(p.name), .text(num(p.name, T.Size.costSourceName, weight: .heavy).foregroundStyle(p.isZero ? T.text2 : T.text)))
                    Spacer(minLength: 12)
                    RollFigure(figure: SpendFigure.make(p.known, T.Size.costStat, dollarColor: p.isZero ? T.text3 : T.text2, ink: .flat(p.isZero ? T.text3 : T.text)), align: .trailing) { $0.lineLimit(1).fixedSize() }.pageText()
                }
                .frame(height: 68)
                .overlay(alignment: .top) { if i > 0 { Rectangle().fill(T.ink(0.07)).frame(height: 1).pageBar() } }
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
        GeometryReader { g in
            Rolled(value: face(g.size), big: { $0.labels.count != $1.labels.count || $0.many != $1.many }, same: { $0.size != $1.size }) { a, b, p in
                ZStack {
                    chart.opacity(p < 1 ? 0 : 1)
                    if p < 1 { TrendMorph(a: a, b: b, p: p).transition(.identity) }
                }
            }
        }
    }

    /// 一种周期的整张图：柱子、每天合计、日期、今天那块浅底各在哪。
    fileprivate struct Face: Equatable { var size: CGSize, many: Bool, pieces: [BarPiece], amounts: [Figure], labels: [String] }

    private func face(_ size: CGSize) -> Face {
        let many = vm.period == .month, totals = vm.dayTotals, n = totals.count
        let raw = many ? (totals.max() ?? 0) : (vm.providers.flatMap(\.daily).max() ?? 0), peak = raw > 0 ? raw : 1
        let edge: CGFloat = many ? 28 : 32, slot = (size.width - 2 * edge) / CGFloat(max(n, 1)), floor = size.height - 18 - 8 - 32 - 10
        var pieces: [BarPiece] = []
        for i in 0..<n {
            let x = edge + slot * (CGFloat(i) + 0.5), today = i == n - 1, list = Array(vm.providers.prefix(3))
            if many {
                let parts = list.compactMap { p in p.daily.indices.contains(i) && p.daily[i] > 0 ? (p, p.daily[i]) : nil }, sum = parts.reduce(0) { $0 + $1.1 }
                let h = max(34, 366 * CGFloat(sum / peak)) - 3 * CGFloat(max(parts.count - 1, 0))
                let heights = parts.map { max(6, h * CGFloat($0.1 / sum)) }, whole = heights.reduce(0, +) + 3 * CGFloat(max(parts.count - 1, 0))
                let column = CGRect(x: x - 17, y: floor - whole, width: 34, height: whole)
                var y = floor
                for (j, part) in parts.enumerated() {
                    pieces.append(BarPiece(day: i, source: part.0.name, rect: CGRect(x: x - 17, y: y - heights[j], width: 34, height: heights[j]), column: column, radius: 17,
                                           colors: .init(part.0.colors), opacity: today ? 1 : pastOpacity))
                    y -= heights[j] + 3
                }
            } else {
                let wide = CGFloat(list.count) * 52 + CGFloat(max(0, list.count - 1)) * 10
                for (j, p) in list.enumerated() {
                    let v = p.daily.indices.contains(i) ? p.daily[i] : 0, h = v <= 0 ? 52 : max(52, 318 * CGFloat(v / peak))
                    let r = CGRect(x: x - wide / 2 + CGFloat(j) * 62, y: floor - h, width: 52, height: h)
                    pieces.append(BarPiece(day: i, source: p.name, rect: r, column: r, radius: 26, colors: .init(v <= 0 ? (T.ink(0.10), T.ink(0.10)) : p.colors),
                                           opacity: today || v <= 0 ? 1 : pastOpacity, glow: today && v > 0 ? 0.55 * costGlow : 0, glowRadius: 8))
                }
            }
        }
        return Face(size: size, many: many, pieces: pieces, amounts: many ? [] : totals.indices.map { amount($0, count: n) }, labels: vm.dayLabels)
    }

    private func amount(_ i: Int, count: Int) -> Figure {
        let today = i == count - 1
        return SpendFigure.make(vm.knownDay(i), today ? T.Size.costDayToday : T.Size.costDay, dollar: 0.7, dollarColor: T.text2, ink: .flat(today ? T.text : T.text2))
    }

    private var chart: some View {
        let many = vm.period == .month     // 本月从 1 日起就画叠柱：月初只有几天时三根并排也放不下
        let totals = vm.dayTotals
        let n = totals.count
        let rawPeak = many ? (totals.max() ?? 0) : (vm.providers.flatMap(\.daily).max() ?? 0)
        let peak = rawPeak > 0 ? rawPeak : 1
        return HStack(spacing: 0) {
            ForEach(0..<n, id: \.self) { i in
                let today = i == n - 1
                VStack(spacing: 0) {
                    if !many {
                        let figure = amount(i, count: n)
                        figure.text.foregroundStyle(figure.style).lineLimit(1).fixedSize().frame(height: 40).pageText()
                    }
                    Group {
                        if many { stack(day: i, peak: peak, today: today) } else { triple(day: i, peak: peak, today: today) }
                    }
                    .frame(maxHeight: .infinity, alignment: .bottom).pageRise().padding(.top, many ? 4 : 10)
                    tx(vm.dayLabels.indices.contains(i) ? vm.dayLabels[i] : "", many ? T.Size.meta : T.Size.railLabel, bold: today)
                        .foregroundStyle(today ? T.text : T.text3).lineLimit(1).fixedSize()
                        .frame(height: 32).pageText().padding(.top, 10)
                }
                .padding(.top, 10).padding(.bottom, 8)
                .frame(maxWidth: .infinity, maxHeight: .infinity)
                .background(RoundedRectangle(cornerRadius: many ? 22 : 32, style: .continuous).fill(today ? T.ink(0.055) : .clear).pageRise())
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

/// 趋势图从一种周期走到另一种：柱子裂开或并拢，今天那块浅底滑过去，每天合计翻走、翻进来。
private struct TrendMorph: View {
    let a: CostTrendChart.Face, b: CostTrendChart.Face, p: Double

    var body: some View {
        ZStack(alignment: .topLeading) {
            let x = today(a), y = today(b), r = CGRect(x: blend(x.minX, y.minX, p), y: x.minY, width: blend(x.width, y.width, p), height: x.height)
            RoundedRectangle(cornerRadius: blend(a.many ? 22 : 32, b.many ? 22 : 32, p), style: .continuous).fill(T.ink(0.055)).frame(width: r.width, height: r.height).offset(x: r.minX, y: r.minY)
            BarMorph(from: a.pieces, to: b.pieces, p: p)
            Canvas { ctx, _ in
                if a.many == b.many, a.amounts.count == b.amounts.count {
                    for i in b.amounts.indices { RollGlyphs.draw(ctx, a.amounts[i], b.amounts[i], p, in: spot(b, i), align: .center) }
                } else {
                    for i in a.amounts.indices { PageTravel.write(ctx, .figure(a.amounts[i], .center), .figure(a.amounts[i], .center), 1, in: spot(a, i), show: 1 - unit(p / 0.4)) }
                    for i in b.amounts.indices { PageTravel.write(ctx, .figure(b.amounts[i], .center), .figure(b.amounts[i], .center), 1, in: spot(b, i), show: unit((p - 0.55) / 0.4)) }
                }
            }
            if a.many == b.many { labels(b) } else {
                labels(a).modifier(Flip(show: 1 - unit(p / 0.4), up: true))
                labels(b).modifier(Flip(show: unit((p - 0.55) / 0.4), up: false))
            }
        }
        .frame(width: b.size.width, height: b.size.height, alignment: .topLeading)
    }

    private func edge(_ f: CostTrendChart.Face) -> CGFloat { f.many ? 28 : 32 }
    private func slot(_ f: CostTrendChart.Face) -> CGFloat { (f.size.width - 2 * edge(f)) / CGFloat(max(1, f.labels.count)) }
    private func today(_ f: CostTrendChart.Face) -> CGRect { CGRect(x: f.size.width - edge(f) - slot(f), y: 20, width: slot(f), height: f.size.height - 38) }
    private func spot(_ f: CostTrendChart.Face, _ i: Int) -> CGRect { CGRect(x: edge(f) + slot(f) * CGFloat(i), y: 30, width: slot(f), height: 40) }
    private func labels(_ f: CostTrendChart.Face) -> some View {
        ZStack {
            ForEach(Array(f.labels.enumerated()), id: \.offset) { i, s in
                let now = i == f.labels.count - 1
                tx(s, f.many ? T.Size.meta : T.Size.railLabel, bold: now).foregroundStyle(now ? T.text : T.text3).lineLimit(1).fixedSize()
                    .position(x: edge(f) + slot(f) * (CGFloat(i) + 0.5), y: 16)
            }
        }
        .frame(width: f.size.width, height: 32).offset(y: f.size.height - 58)
    }
}

import SwiftUI

// 消费页的三种样式（设置「额度与消费」里切换）。都画在 x=384…2280、高 480 的区域里，时间卡在 CostPage。
// 三种都是左边一块 432 宽的面板（周期总额，颜色跟花得最多的那家；下面是周期切换）+ 右边 1448 宽的面板：
// 总环：左边三家合成一个环，右边三家并排（金额、模型明细、每天柱）。
// 排行：左边总额 + 占比条 + 日均 / 最高一天，右边三家按金额排的三条通栏。
// 趋势：左边总额 + 三家金额，右边每天的柱（7 天三家并排、本月三家叠起来）。

/// 等分成 count 格，每格放一样东西（柱子、日期）。
private struct Slots<Cell: View>: View {
    let count: Int
    var alignment: Alignment = .bottom
    @ViewBuilder let cell: (Int) -> Cell
    var body: some View {
        GeometryReader { g in
            let w = g.size.width / CGFloat(max(count, 1))
            HStack(spacing: 0) {
                ForEach(0..<count, id: \.self) { i in
                    cell(i).frame(width: w, height: g.size.height, alignment: alignment)
                }
            }
        }
    }
}

/// 柱子下面的日期：7 天写星期，本月只写 1/5/10/15/20 和「今天」。
private struct DayLabels: View {
    let labels: [String]
    var body: some View {
        Slots(count: labels.count, alignment: .center) { i in
            let today = i == labels.count - 1
            tx(labels[i], T.Size.meta, bold: today).foregroundStyle(today ? T.text : T.text3).lineLimit(1).fixedSize()
        }
    }
}

// MARK: - 总环

struct CostRingLayout: View {
    let vm: CostVM
    var onPeriod: (CostPeriod) -> Void = { _ in }

    var body: some View {
        HStack(spacing: Stage.gap) {
            CostRingHero(vm: vm, scale: 0.9, onPeriod: onPeriod)
                .frame(width: costHeroWidth, height: Stage.cardHeight)
                .background(Panel().flowSpot(.panel(0), .panel(32)))
            CostRingColumns(vm: vm)
                .frame(maxWidth: .infinity, maxHeight: .infinity)
                .background(Panel().flowSpot(.panel(1), .panel(32)))
        }
    }
}

/// 总环左边：三家合成的环 + 正中大总额和周期名。scale 1 是原版（半径 160、线宽 44）；网格积木按尺寸缩放。
struct CostRingHero: View {
    let vm: CostVM
    var scale: CGFloat = 1
    /// 给了就把周期切换放在环下面，环里不再另写「近 7 天」。
    var onPeriod: ((CostPeriod) -> Void)? = nil

    var body: some View {
        if let onPeriod {
            VStack(spacing: 0) {
                Spacer(minLength: 0)
                ring.frame(height: 364 * scale)
                Spacer(minLength: 0)
                PeriodSwitch(active: vm.period, onSelect: onPeriod).pagePop()
            }
            .padding(.top, 20).padding(.bottom, 26).frame(maxWidth: .infinity)
        } else { ring }
    }

    private var ring: some View {
        ZStack {
            CostTotalRing(providers: vm.providers, radius: 160 * scale, line: 44 * scale)
            VStack(spacing: 2 * scale) {
                let figure = SpendFigure.ring(vm.knownTotal, T.Size.costTotal * max(1, scale), ink: costLeadInk(vm))
                RollFigure(figure: figure, align: .center) { $0.lineLimit(1).minimumScaleFactor(0.5).frame(width: 250 * scale) }
                    .flowSpot(.total, .figure(figure, .center))
                // 周期切换在环下面时不另写周期，只在有记录没读到时注明。
                if onPeriod == nil || vm.unread {
                    RollLine(line: vm.ringName) { tx($0, max(24, T.Size.railLabel * scale), bold: false).foregroundStyle(T.text2) }.pagePop()
                }
            }
        }
    }
}

/// 总环右边：三家并排，中间细分隔线。
struct CostRingColumns: View {
    let vm: CostVM

    var body: some View {
        HStack(spacing: 0) {
            ForEach(Array(vm.providers.prefix(3).enumerated()), id: \.offset) { i, p in
                CostColumn(provider: p, labels: vm.dayLabels, many: vm.many)
                    .overlay(alignment: .leading) { if i > 0 { Rectangle().fill(T.ink(0.07)).frame(width: 1).pageRise() } }
            }
        }
    }
}

/// 三家合成一个环：从 12 点顺时针 Claude → Codex → Antigravity，圆头、段间留缝；只有一家时画满一圈。
struct CostTotalRing: View {
    let providers: [CostVM.Provider]
    let radius: CGFloat
    let line: CGFloat

    /// 每家从哪开始、多长。
    struct Arcs: Equatable { var names: [String], starts: [Double], lengths: [Double] }

    static func arcs(_ providers: [CostVM.Provider], radius: CGFloat, line: CGFloat) -> Arcs {
        let act = providers.filter { !$0.isZero }
        guard act.count != 1 else { return Arcs(names: [act[0].name], starts: [0], lengths: [1]) }
        let total = max(act.reduce(0) { $0 + $1.total }, 0.0001)
        let gapF = Double((line + 10) / (2 * .pi * radius))     // 圆头会各伸出半个线宽，留 line+10 看上去缝是 10
        let usable = 1 - gapF * Double(act.count)
        let raw = act.map { max(0.001, usable * $0.total / total) }
        let k = usable / max(raw.reduce(0, +), 0.0001)
        let lens = raw.map { $0 * k }
        return Arcs(names: act.map(\.name), starts: lens.indices.map { i in gapF / 2 + lens[..<i].reduce(0, +) + gapF * Double(i) }, lengths: lens)
    }

    var body: some View {
        let arcs = Self.arcs(providers, radius: radius, line: line)
        let colors = Dictionary(providers.map { ($0.name, $0.colors) }, uniquingKeysWith: { a, _ in a })
        ZStack {
            Circle().stroke(T.ink(0.06), lineWidth: line)
            // 占比变了各段滑到新的占比。
            Rolled(value: arcs) { a, b, p in
                Group {
                    if b.names.count == 1, p >= 1 {
                        Circle().stroke(costFill(colors[b.names[0]]!), lineWidth: line).shadow(color: colors[b.names[0]]!.0.opacity(0.4), radius: 9)
                    } else {
                        ForEach(Array(b.names.enumerated()), id: \.element) { i, name in
                            let c = colors[name] ?? (.clear, .clear), j = a.names.firstIndex(of: name)
                            let start = blend(j.map { a.starts[$0] } ?? b.starts[i], b.starts[i], p), length = blend(j.map { a.lengths[$0] } ?? 0, b.lengths[i], p)
                            Circle().trim(from: start, to: max(start, min(start + length, 1)))
                                .stroke(costFill(c), style: StrokeStyle(lineWidth: line, lineCap: .round))
                                .rotationEffect(.degrees(-90))
                                .shadow(color: c.0.opacity(0.4), radius: 9)
                        }
                    }
                }
            }
        }
        .frame(width: radius * 2, height: radius * 2)
        .flowSpot(.segments, .segments(arcs.names.indices.map { FlowSpot.Segment(name: arcs.names[$0], start: arcs.starts[$0], length: arcs.lengths[$0], colors: colors[arcs.names[$0]]!) }, line: line))
    }
}

/// 总环右边的一家：名字和金额、最多 4 行模型、每天柱。
private struct CostColumn: View {
    let provider: CostVM.Provider
    let labels: [String]
    let many: Bool

    var body: some View {
        let p = provider
        VStack(alignment: .leading, spacing: 0) {
            HStack(alignment: .firstTextBaseline) {
                let name = num(p.name, T.Size.provider, weight: .heavy).foregroundStyle(p.isZero ? T.text2 : T.text)
                name.lineLimit(1).flowSpot(.name(p.name), .text(name))
                Spacer(minLength: 8)
                RollFigure(figure: SpendFigure.make(p.known, T.Size.bigNumber, ink: costProviderInk(p)), align: .trailing) { $0.fixedSize() }.pageText()
            }
            .frame(height: 68)
            VStack(spacing: 0) {
                if p.isZero {
                    tx(p.zeroNote, T.Size.costRow, bold: false).foregroundStyle(T.text3).frame(maxWidth: .infinity, minHeight: 40, alignment: .leading)
                } else {
                    ForEach(Array(p.models.prefix(4).enumerated()), id: \.offset) { i, m in
                        HStack(spacing: 0) {
                            Capsule().fill(costFill(p.colors)).frame(width: 8, height: 26).opacity(costShades[min(i, 3)]).pagePop().padding(.trailing, 14)
                            RollLine(line: m.name) { tx($0, T.Size.costRow, bold: false).foregroundStyle(T.text2).lineLimit(1).minimumScaleFactor(0.7) }
                            Spacer(minLength: 12)
                            RollFigure(figure: Figure(SpendFigure.text(m.usd), T.Size.costRow, weight: .semibold, ink: .flat(T.text)), align: .trailing) { $0.fixedSize() }
                        }
                        .frame(height: 40).pageText()
                    }
                }
            }
            .padding(.top, 14)
            BarRow(pieces: pieces, count: p.daily.count) { bars }
                .frame(maxHeight: .infinity).pageRise()
            DayRow(labels: labels, size: T.Size.meta) { DayLabels(labels: labels) }.frame(height: 30).pageText().padding(.top, 8)
        }
        .padding(.top, 26).padding(.horizontal, 36).padding(.bottom, 26)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
    }

    private var peak: Double { max(provider.daily.max() ?? 0, 0.0001) }
    private var width: CGFloat { many ? 9 : 30 }
    private func height(_ v: Double) -> CGFloat { provider.isZero ? 10 : max(many ? 9 : 10, 120 * CGFloat(v / peak)) }

    /// 停着的样子。
    private var bars: some View {
        let p = provider
        return Slots(count: p.daily.count) { i in
            let today = i == p.daily.count - 1
            if p.isZero {
                RoundedRectangle(cornerRadius: many ? 4.5 : 5, style: .continuous).fill(T.ink(0.12)).frame(width: width, height: 10)
            } else {
                RoundedRectangle(cornerRadius: many ? 4.5 : 10, style: .continuous).fill(costFill(p.colors))
                    .frame(width: width, height: height(p.daily[i]))
                    .opacity(today ? 1 : 0.5)
                    .shadow(color: today ? p.colors.0.opacity(0.5) : .clear, radius: 9)
            }
        }
    }
    private func pieces(_ size: CGSize) -> [BarPiece] {
        let p = provider, slot = size.width / CGFloat(max(1, p.daily.count))
        return p.daily.enumerated().map { i, v in
            let r = CGRect(x: slot * (CGFloat(i) + 0.5) - width / 2, y: size.height - height(v), width: width, height: height(v)), today = i == p.daily.count - 1
            return BarPiece(day: i, source: p.name, rect: r, column: r, radius: many ? 4.5 : p.isZero ? 5 : 10, colors: .init(p.isZero ? (T.ink(0.12), T.ink(0.12)) : p.colors),
                            opacity: p.isZero || today ? 1 : 0.5, glow: today && !p.isZero ? 0.5 : 0)
        }
    }
}


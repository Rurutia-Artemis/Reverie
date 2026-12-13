import SwiftUI

// 消费页的三种样式（设置「额度与消费」里切换）。都画在 x=272…2280、高 480 的区域里，左栏在 CostPage。
// 三种都是左边一块 464 宽的面板（周期总额，颜色跟花得最多的那家）+ 右边 1528 宽的面板：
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

    var body: some View {
        HStack(spacing: Stage.gap) {
            CostRingHero(vm: vm)
                .frame(width: costHeroWidth, height: Stage.cardHeight)
                .background(Panel())
            CostRingColumns(vm: vm)
                .frame(maxWidth: .infinity, maxHeight: .infinity)
                .background(Panel())
        }
    }
}

/// 总环左边：三家合成的环 + 正中大总额和周期名。scale 1 是原版（半径 160、线宽 44）；网格积木按尺寸缩放。
struct CostRingHero: View {
    let vm: CostVM
    var scale: CGFloat = 1

    var body: some View {
        ZStack {
            CostTotalRing(providers: vm.providers, radius: 160 * scale, line: 44 * scale)
            VStack(spacing: 2 * scale) {
                num(Money.bare(vm.total), T.Size.costTotal * scale, weight: .heavy).foregroundStyle(costLeadStyle(vm))
                    .lineLimit(1).minimumScaleFactor(0.6).frame(width: 250 * scale)
                tx(vm.periodName, T.Size.railLabel * scale, bold: false).foregroundStyle(T.text2)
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
                    .overlay(alignment: .leading) { if i > 0 { Rectangle().fill(T.ink(0.07)).frame(width: 1) } }
            }
        }
    }
}

/// 三家合成一个环：从 12 点顺时针 Claude → Codex → Antigravity，圆头、段间留缝；只有一家时画满一圈。
struct CostTotalRing: View {
    let providers: [CostVM.Provider]
    let radius: CGFloat
    let line: CGFloat

    var body: some View {
        let act = providers.filter { !$0.isZero }
        let total = max(act.reduce(0) { $0 + $1.total }, 0.0001)
        let gapF = Double((line + 10) / (2 * .pi * radius))     // 圆头会各伸出半个线宽，留 line+10 看上去缝是 10
        let usable = 1 - gapF * Double(act.count)
        let raw = act.map { max(0.001, usable * $0.total / total) }
        let k = usable / max(raw.reduce(0, +), 0.0001)
        let lens = raw.map { $0 * k }
        let starts = lens.indices.map { i in gapF / 2 + lens[..<i].reduce(0, +) + gapF * Double(i) }
        ZStack {
            Circle().stroke(T.ink(0.06), lineWidth: line)
            if act.count == 1 {
                Circle().stroke(costFill(act[0].colors), lineWidth: line)
                    .shadow(color: act[0].colors.0.opacity(0.4), radius: 9)
            } else {
                ForEach(Array(act.enumerated()), id: \.offset) { i, p in
                    Circle().trim(from: starts[i], to: starts[i] + lens[i])
                        .stroke(costFill(p.colors), style: StrokeStyle(lineWidth: line, lineCap: .round))
                        .rotationEffect(.degrees(-90))
                        .shadow(color: p.colors.0.opacity(0.4), radius: 9)
                }
            }
        }
        .frame(width: radius * 2, height: radius * 2)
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
                num(p.name, T.Size.provider, weight: .heavy).foregroundStyle(p.isZero ? T.text2 : T.text).lineLimit(1)
                Spacer(minLength: 12)
                costMoney(p.total, T.Size.bigNumber).foregroundStyle(costProviderStyle(p)).fixedSize()
            }
            .frame(height: 68)
            VStack(spacing: 0) {
                if p.isZero {
                    tx(L("这段时间没用", "No use in this period"), T.Size.costRow, bold: false).foregroundStyle(T.text3).frame(maxWidth: .infinity, minHeight: 40, alignment: .leading)
                } else {
                    ForEach(Array(p.models.prefix(4).enumerated()), id: \.offset) { i, m in
                        HStack(spacing: 0) {
                            Capsule().fill(costFill(p.colors)).frame(width: 8, height: 26).opacity(costShades[min(i, 3)]).padding(.trailing, 14)
                            tx(m.name, T.Size.costRow, bold: false).foregroundStyle(T.text2).lineLimit(1).minimumScaleFactor(0.7)
                            Spacer(minLength: 12)
                            num(Money.text(m.usd), T.Size.costRow, weight: .semibold).foregroundStyle(T.text).fixedSize()
                        }
                        .frame(height: 40)
                    }
                }
            }
            .padding(.top, 14)
            Slots(count: p.daily.count) { i in
                let mx = max(p.daily.max() ?? 0, 0.0001)
                let v = p.daily[i]
                let today = i == p.daily.count - 1
                let h = max(many ? 9 : 10, 120 * CGFloat(v / mx))
                if p.isZero {
                    RoundedRectangle(cornerRadius: many ? 4.5 : 5, style: .continuous).fill(T.ink(0.12)).frame(width: many ? 9 : 30, height: 10)
                } else {
                    RoundedRectangle(cornerRadius: many ? 4.5 : 10, style: .continuous).fill(costFill(p.colors))
                        .frame(width: many ? 9 : 30, height: h)
                        .opacity(today ? 1 : 0.5)
                        .shadow(color: today ? p.colors.0.opacity(0.5) : .clear, radius: 9)
                }
            }
            .frame(maxHeight: .infinity)
            DayLabels(labels: labels).frame(height: 30).padding(.top, 8)
        }
        .padding(.top, 30).padding(.horizontal, 38).padding(.bottom, 26)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
    }
}


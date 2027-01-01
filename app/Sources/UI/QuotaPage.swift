import SwiftUI
import AppKit

/// 额度页（2304×528）：左边时间卡，右边每个来源一张卡片（圆环 + 图例 + 周期条）。每个来源最多 4 项（三个来源最多 12 项）。
struct QuotaPage: View {
    let vm: QuotaVM
    let onSelectPage: (Int) -> Void
    /// 时间卡上的「今天」从这里取。
    /// 「今天」写多少、是不是还在统计；`todayCost` 只有录动效时给。
    var spend = CostVM()
    var todayCost: Double? = nil
    var onLogin: (String) -> Void = { _ in }
    var act: (NoticeAction) -> Void = { _ in }

    var body: some View {
        ZStack(alignment: .topLeading) {
            background
            TimeCard(info: .usage(vm, spend: spend, today: todayCost), onToday: { onSelectPage(Page.cost.rawValue) }, onLogin: onLogin)
                .padding(.leading, Stage.cardTop).padding(.top, Stage.cardTop)
            content
            HoverNav(active: 1, onSelect: onSelectPage)
        }
        .frame(width: Stage.canvas.width, height: Stage.canvas.height)
    }

    private var background: some View {
        PageBackdrop(kind: .quota).pageBack()
    }

    // MARK: 卡片

    @ViewBuilder private var content: some View {
        if let notice = vm.notice {
            Notice(spec: notice, act: act)
                .frame(width: Stage.cardsRight - Stage.cardsX, height: Stage.canvas.height)
                .padding(.leading, Stage.cardsX)
        } else {
            let g = groups
            let widths = QuotaLayout.widths(itemCounts: g.map { max(1, $0.cards.count) },
                                            available: Double(Stage.cardsRight - Stage.cardsX), gap: Double(Stage.gap))
            let inset = QuotaLayout.leadingInset(widths: widths, available: Double(Stage.cardsRight - Stage.cardsX), gap: Double(Stage.gap))
            HStack(alignment: .top, spacing: Stage.gap) {
                ForEach(Array(g.enumerated()), id: \.offset) { i, group in
                    if let notice = vm.cardNotices[group.provider] {
                        NoticeTile(provider: group.provider, spec: notice, width: CGFloat(widths[i]), index: i, act: act)
                    } else {
                        ProviderTile(provider: group.provider, cards: group.cards, vm: vm, width: CGFloat(widths[i]), index: i,
                                     underBar: i < g.count - 1 && Double(Stage.cardsX) + inset + widths[...i].reduce(0, +) + Double(i) * Double(Stage.gap) > 1400)
                    }
                }
            }
            .padding(.leading, Stage.cardsX + CGFloat(inset)).padding(.top, Stage.cardTop)
        }
    }

    private var groups: [(provider: String, cards: [QuotaCard])] {
        var out: [(String, [QuotaCard])] = []
        for c in vm.cards {
            if let i = out.firstIndex(where: { $0.0 == c.provider }) { out[i].1.append(c) } else { out.append((c.provider, [c])) }
        }
        // 没登录、没取到的来源也有自己的卡，按原来的次序插回去。
        if !vm.cardNotices.isEmpty {
            out = vm.order.compactMap { name in out.first { $0.0 == name } ?? (vm.cardNotices[name] == nil ? nil : (name, [])) }
        }
        return out.map { ($0.0, Array($0.1.prefix(4))) }
    }
}

/// 没登录、没取到的来源：还是一张额度卡，里面换成一段话和一个按钮。
struct NoticeTile: View {
    let provider: String
    let spec: NoticeSpec
    let width: CGFloat
    var index = 0
    var act: (NoticeAction) -> Void = { _ in }
    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            let name = num(provider, T.Size.provider, weight: .heavy).foregroundStyle(T.text)
            name.flowSpot(.name(provider), .text(name)).frame(height: 40)
            Notice(spec: spec, compact: true, act: act).padding(.horizontal, 20).frame(maxWidth: .infinity, maxHeight: .infinity)
        }
        .padding(28)
        .frame(width: width, height: Stage.cardHeight, alignment: .topLeading)
        .background { Panel().flowSpot(.panel(index), .panel(32)) }
    }
}

/// 一个来源一张卡片：标题行、圆环与图例、底部周期条。
struct ProviderTile: View {
    let provider: String
    let cards: [QuotaCard]
    let vm: QuotaVM
    let width: CGFloat
    /// 网格积木复用时传积木的高、不自带底板（积木外层已有 Panel）；plan 传 .some(nil) 表示不显示套餐牌。默认值即原版。
    var height: CGFloat = Stage.cardHeight
    var framed: Bool = true
    var index = 0
    /// 角落的栏开着时，左边缘正好落在这张卡的右上角：那行提示先让开，不被切成半截。
    var underBar = false
    var plan: String?? = nil

    private var ringCards: [QuotaCard] { cards.filter(\.isRing) }
    private var staleMinutes: Int? { vm.stale[provider] }
    private var isHero: Bool { cards.count == 1 && ringCards.count == 1 }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            header
            Spacer(minLength: 0)
            bodyContent
            Spacer(minLength: 0)
            CycleBar(provider: provider, cards: cards, now: vm.now)
        }
        .padding(28)
        .frame(width: width, height: height, alignment: .topLeading)
        .background { if framed { Panel().flowSpot(.panel(index), .panel(32)) } }
        .saturation(staleMinutes == nil ? 1 : 0.35)
        .opacity(staleMinutes == nil ? 1 : 0.8)
    }

    private var header: some View {
        HStack(alignment: .center, spacing: 12) {
            let name = num(provider, T.Size.provider, weight: .heavy).foregroundStyle(T.text)
            name.flowSpot(.name(provider), .text(name))
            if let plan = plan ?? vm.plans[provider] { PlanBadge(text: plan, provider: provider) }
            Spacer(minLength: 8)
            if let problem = vm.problems[provider] {
                tx(problem, T.Size.meta, bold: false).foregroundStyle(T.warn).lineLimit(1).pageText().clearOfBar(underBar)
            } else if let m = staleMinutes {
                tx(m < 0 ? L("更新时间未知", "Last update unknown") : L("数据停在 ", "Data from ") + TimeText.ago(m), T.Size.meta, bold: false).foregroundStyle(T.warn).lineLimit(1).pageText().clearOfBar(underBar)
            }
        }
        .frame(height: 40)
    }

    @ViewBuilder private var bodyContent: some View {
        if isHero {
            // 只有一项：大圆环、数字在中间；右边一行写项目名和重置时间（给它留 236，带「偏快」小牌也放得下，卡窄时圆环让位）。
            HStack(alignment: .center, spacing: 28) {
                QuotaHero(card: cards[0], now: vm.now, showUsed: vm.showUsed, diameter: min(262, width - 56 - 28 - 236), line: 56)
                HeroLegend(card: cards[0], now: vm.now)
            }
            .frame(maxWidth: .infinity)
        } else {
            let m = QuotaLayout.rings(count: ringCards.count)
            // 卡片窄时圆环按比例缩小，给图例留够 300：重置时间和「偏快」小牌不被截断；有余额项（Credits 等数字）再多留 60。
            let hasBalance = cards.contains { !$0.isRing }
            let k = CGFloat(min(1, max(0.7, (Double(width) - 56 - 28 - 300 - (hasBalance ? 60 : 0)) / (m.outer + m.line))))
            // 圆环里的数字：平时是最外圈（每周）；别的项剩不到 10% 时和它轮换。图例里圆环项不再写数字。
            let inner = CGFloat(m.outer - Double(ringCards.count - 1) * m.step - m.line) * k
            HStack(alignment: .center, spacing: 28) {
                if !ringCards.isEmpty {
                    ZStack {
                        rings(outer: CGFloat(m.outer) * k, line: CGFloat(m.line) * k, step: CGFloat(m.step) * k)
                        RingCenter(main: ringOrder[0], lows: ringOrder.dropFirst().filter { ($0.remaining ?? 100) < 10 },
                                   showUsed: vm.showUsed, width: inner - 16)
                    }
                    .frame(width: CGFloat(m.outer + m.line) * k, height: CGFloat(m.outer + m.line) * k)
                }
                VStack(alignment: .leading, spacing: cards.count > 2 ? 10 : 30) {
                    ForEach(cards) { LegendRow(card: $0, now: vm.now, showUsed: vm.showUsed, showNumber: !$0.isRing) }
                }
                .fixedSize(horizontal: true, vertical: false)
            }
            .frame(maxWidth: .infinity)   // 圆环和图例整组在卡片里水平居中
        }
    }

    private func rings(outer: CGFloat, line: CGFloat, step: CGFloat) -> some View {
        ZStack {
            ForEach(Array(ringOrder.enumerated()), id: \.element.id) { i, c in
                QuotaRing(card: c, diameter: outer - CGFloat(i) * step, line: line, now: vm.now, showUsed: vm.showUsed, index: i, bump: framed ? 0.03 : 0)
            }
        }
    }

    /// 外圈放窗口最长的（每周），内圈放最短的（5 小时）；按模型的放中间。
    private var ringOrder: [QuotaCard] {
        func rank(_ c: QuotaCard) -> Int {
            if c.id.hasSuffix(".weekly") { return 0 }
            if c.id.hasSuffix(".fiveHour") { return 9 }
            return 5
        }
        return ringCards.enumerated().sorted { (rank($0.element), $0.offset) < (rank($1.element), $1.offset) }.map(\.element)
    }
}

/// 单项卡片圆环右边的说明：项目名 + 重置时间（偏快时带小牌）。
private struct HeroLegend: View {
    let card: QuotaCard
    let now: Date
    var body: some View {
        let (c1, c2) = QuotaColors.colors(for: card.id)
        HStack(spacing: 16) {
            Capsule().fill(LinearGradient(colors: [c1, c2], startPoint: .top, endPoint: .bottom)).frame(width: 6, height: 64).pagePop()
            VStack(alignment: .leading, spacing: 4) {
                tx(card.title, T.Size.name).foregroundStyle(T.text).lineLimit(1).pageText()
                HStack(spacing: 0) {
                    ResetLine(line: card.value == .missing ? L("暂无数据", "No data") : TimeText.reset(card.resetsAt, now: now), at: card.resetsAt) {
                        tx($0, T.Size.meta, bold: false).foregroundStyle(T.text2).lineLimit(1)
                    }
                    FastMark(on: card.pace(now: now)?.fast == true)
                }
                .pageText()
            }
        }
        .fixedSize()
    }
}

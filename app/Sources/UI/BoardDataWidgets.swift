import SwiftUI

struct BoardQuotaWidget: View {
    let vm: QuotaVM
    let config: WidgetConfig
    let size: CGSize
    var act: (NoticeAction) -> Void = { _ in }

    private var provider: String { QuotaStore.providerName(config.provider) }
    private var cards: [QuotaCard] { vm.cards.filter { $0.provider == provider } }
    private var rings: [QuotaCard] {
        cards.filter(\.isRing).sorted {
            window($0) > window($1)
        }
    }
    private func window(_ card: QuotaCard) -> Double {
        if case .percent(_, let minutes, _) = card.value { return minutes ?? 0 }
        return 0
    }
    private var vertical: Bool { size.width < 480 && size.height >= 420 }
    private var compact: Bool { size.height < 300 }
    /// 中卡、小卡和桌面积木同一套尺寸（DeskFit）：边距 20、头 40、压底 42。
    private var fit: DeskFit { DeskFit(size: size) }
    private var desk: Bool { !fit.thin && (fit.tier == .medium || fit.tier == .small) }
    private var padding: CGFloat { desk ? fit.pad : compact ? T.Board.compactInset : T.Board.inset }

    var body: some View {
        // 原版卡片画法：放得下圆环、标题和周期条（约 470 高）才用；带货币单位的余额原版只留一位小数，仍走紧凑画法保住精度。
        let currency = cards.contains { card in
            // 货币余额（单位是 USD、CNY 这类三个大写字母的币种）；Credits、可用次数等不算。
            guard case .balance(_, let unit) = card.value else { return false }
            return unit.count == 3 && unit.allSatisfy { $0.isASCII && $0.isUppercase }
        }
        if let notice {
            VStack(alignment: .leading, spacing: 0) {
                header.frame(height: desk ? DeskFit.head : nil)
                Notice(spec: notice, compact: true, act: act).frame(maxWidth: .infinity, maxHeight: .infinity)
            }
            .padding(padding)
        } else if size.height >= 470, size.width >= 560, !cards.isEmpty, !currency {
            // 大卡和额度页原版一张卡同一画法；底板由积木外层给。
            let plan = config.showPlanBadge ? vm.badge(provider, legacy: config.legacyPlanBadge) : nil
            ProviderTile(provider: provider, cards: Array(cards.prefix(4)), vm: vm, width: size.width, height: size.height,
                         framed: false, plan: .some(plan))
        } else {
            compactBody
        }
    }

    /// 没数据时这块积木说什么；没勾条目、联网来源没连上仍用原来的短句。
    private var notice: NoticeSpec? {
        guard cards.isEmpty else { return nil }
        if let own = vm.cardNotices[provider] { return own }
        if vm.missing.contains(config.provider) { return .absent }
        guard QuotaProvider.cliProviders.contains(config.provider), let whole = vm.notice, whole.action != .choose else { return nil }
        return whole.kind == .wait ? NoticeSpec(kind: .wait, title: whole.title, why: whole.why) : whole
    }

    private var compactBody: some View {
        Group {
            if fit.tier == .small, !fit.thin, rings.count >= 2 {
                pair.pageText()
            } else if size.height < 200, size.width >= 620, let main = rings.first {
                thinUsage(main)
            } else {
                standardBody
            }
        }
        .padding(padding)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .leading)
        .saturation(vm.stale[provider] == nil ? 1 : 0.4)
    }

    /// 小卡：两个小圆环，各写一个数；和「电脑状态」小卡同一排法。
    private var pair: some View {
        VStack(spacing: 0) {
            header.frame(height: DeskFit.head)
            HStack(spacing: 0) {
                ForEach(rings.prefix(2)) { card in
                    DeskDial(title: card.title.replacingOccurrences(of: " " + L("每周", "weekly"), with: ""),
                             value: (vm.showUsed ? card.used : card.remaining).map { $0 / 100 }, hue: QuotaColors.colors(for: card.id), diameter: 96)
                        .frame(maxWidth: .infinity)
                }
            }
            .offset(y: 6)
            .frame(maxHeight: .infinity)
        }
    }

    private var standardBody: some View {
        VStack(alignment: .leading, spacing: desk ? 0 : compact ? 5 : 8) {
            header.frame(height: desk ? DeskFit.head : nil)
            Spacer(minLength: 0)
            if let first = rings.first {
                if vertical { verticalUsage(first) }
                else { horizontalUsage(first) }
            } else if let balance = cards.first(where: { if case .balance = $0.value { true } else { false } }) {
                balanceBody(balance).pageText()
            } else {
                let off = !QuotaProvider.cliProviders.contains(config.provider)
                let message = vm.problems[provider] ?? (cards.isEmpty && config.selectedItems == [] ? L("没有勾选条目", "No items selected") :
                    off ? L("在设置的账号页连接来源", "Connect this provider in Accounts") : L("暂无额度数据", "No usage data"))
                tx(message, T.Size.meta, bold: false).foregroundStyle(T.text2)
                    .lineLimit(3).minimumScaleFactor(0.82).pageText()
            }
            Spacer(minLength: 0)
            if let cycle = CycleBar.longest(rings, now: vm.now) { cycleFooter(cycle) }
        }
    }

    private func thinUsage(_ main: QuotaCard) -> some View {
        HStack(alignment: .center, spacing: T.Board.inset) {
            VStack(alignment: .leading, spacing: 9) {
                tx(provider, T.Size.provider).foregroundStyle(T.text).lineLimit(1).minimumScaleFactor(0.7).flowSpot(.name(provider), .text(tx(provider, T.Size.provider).foregroundStyle(T.text)))
                if config.showPlanBadge, let plan = vm.badge(provider, legacy: config.legacyPlanBadge) {
                    PlanBadge(text: plan, provider: provider).lineLimit(1).minimumScaleFactor(0.72)
                }
            }
            .frame(width: min(225, size.width * 0.25), alignment: .leading)
            ring(main, diameter: min(112, (size.height - padding * 2) * 0.80))
            legend.frame(maxWidth: .infinity)
            if let cycle = CycleBar.longest(rings, now: vm.now) {
                cycleFooter(cycle, words: true).frame(width: min(200, size.width * 0.23))
            }
        }
    }

    private var header: some View {
        let plan = config.showPlanBadge ? vm.badge(provider, legacy: config.legacyPlanBadge) : nil
        return HStack(spacing: 8) {
            tx(provider, size.width < 240 ? T.Size.name : T.Size.provider).foregroundStyle(T.text).lineLimit(1)
                .minimumScaleFactor(0.68).flowSpot(.name(provider), .text(tx(provider, size.width < 240 ? T.Size.name : T.Size.provider).foregroundStyle(T.text))).layoutPriority(1)
            if let plan, !plan.isEmpty {
                PlanBadge(text: plan, provider: provider)
                    .lineLimit(1).minimumScaleFactor(0.72)
                    .frame(maxWidth: max(100, size.width * 0.32), alignment: .leading)     // 不写对齐会居中，和名字之间空一截
            }
            Spacer(minLength: 0)
            if !cards.isEmpty && (vm.stale[provider] != nil || vm.problems[provider] != nil) {
                Image(systemName: "exclamationmark.circle.fill")
                    .foregroundStyle(T.warn)
                    .accessibilityLabel(vm.problems[provider] ?? L("数据已过期", "Stale data"))
                    .help(vm.problems[provider] ?? L("数据已过期", "Stale data"))
            }
        }
    }

    private func verticalUsage(_ main: QuotaCard) -> some View {
        let diameter = min(224, size.width * 0.56, size.height * (cards.count >= 4 ? 0.34 : 0.41))
        return VStack(spacing: 16) {
            ring(main, diameter: diameter)
            legend
        }
        .frame(maxWidth: .infinity)
    }

    private func horizontalUsage(_ main: QuotaCard) -> some View {
        let diameter = max(32, min(240, (size.width - padding * 2) * (size.width < 450 ? 0.29 : 0.42),
                                   desk ? 92 : size.height * (compact ? 0.43 : 0.52)))
        return HStack(spacing: min(24, size.width * 0.045)) {
            if !compact || size.width >= 240 {
                ring(main, diameter: diameter)
            }
            legend
        }
        .frame(maxWidth: .infinity, alignment: .leading)
    }

    private func ring(_ main: QuotaCard, diameter: CGFloat) -> some View {
        let m = QuotaLayout.rings(count: rings.count)
        let scale = diameter / CGFloat(m.outer + m.line)
        let (a, b) = QuotaColors.colors(for: main.id)
        let readoutSize = min(T.Size.quotaHero, max(T.Size.meta, diameter * (rings.count > 2 ? 0.27 : 0.37)))
        let mainValue = vm.showUsed ? main.used : main.remaining
        return ZStack {
            ForEach(Array(rings.enumerated()), id: \.element.id) { i, card in
                QuotaRing(card: card, diameter: CGFloat(m.outer - Double(i) * m.step) * scale,
                          line: CGFloat(m.line) * scale, now: vm.now, showUsed: vm.showUsed, index: i)
            }
            if let mainValue {
                let figure = Figure("\(QuotaNumbers.percent(mainValue))", readoutSize, weight: .heavy, ink: .fade(T.numberColors(a, b)))
                RollFigure(figure: figure, align: .center) { $0 }.flowSpot(.number(provider), .figure(figure, .center))
            }
        }
        .frame(width: diameter, height: diameter)
        .accessibilityHidden(true)
    }

    private var legend: some View {
        VStack(alignment: .leading, spacing: compact ? 4 : 10) {
            ForEach(cards) { card in
                let (a, b) = QuotaColors.colors(for: card.id)
                HStack(spacing: 8) {
                    Capsule().fill(costFill((a, b))).frame(width: 4, height: 22)
                    tx(card.title, T.Size.meta, bold: false).foregroundStyle(T.text)
                        .lineLimit(1).minimumScaleFactor(0.74)
                    Spacer(minLength: 0)
                    if card.pace(now: vm.now)?.fast == true, !compact {
                        Image(systemName: "bolt.fill").foregroundStyle(T.warn)
                            .accessibilityLabel(L("使用偏快", "Running fast"))
                    }
                    RollFigure(figure: Figure(cardValue(card), T.Size.meta, ink: .flat(T.accent(a))), align: .trailing) { $0.lineLimit(1).minimumScaleFactor(0.74) }
                }
                .pageText()
                .accessibilityElement(children: .combine)
            }
        }
    }

    private func cardValue(_ card: QuotaCard) -> String {
        switch card.value {
        case .percent(let used, _, _): "\(QuotaNumbers.percent(vm.showUsed ? used : 100 - used))%"
        case .balance(let amount, _): amount.formatted(.number.precision(.fractionLength(0...2)))
        case .missing: "—"
        }
    }

    private func balanceBody(_ main: QuotaCard) -> some View {
        let (a, b) = QuotaColors.colors(for: main.id)
        let unit: String
        if case let .balance(_, value) = main.value { unit = value } else { unit = "" }
        let symbol = ["CNY": "¥", "JPY": "¥", "USD": "$", "EUR": "€"][unit] ?? ""
        return VStack(alignment: .leading, spacing: 10) {
            HStack(alignment: .firstTextBaseline, spacing: 10) {
                num(symbol + cardValue(main), min(T.Board.balance, max(T.Size.bigNumber, size.height * 0.24)), weight: .heavy)
                    .foregroundStyle(LinearGradient(colors: T.numberColors(a, b), startPoint: .top, endPoint: .bottom))
                    .lineLimit(1).minimumScaleFactor(0.43).layoutPriority(1)
                // 窄卡（竖屏双列）放不下币种小牌：数字前面已经有 ¥ / $，不再挤一块。
                if !unit.isEmpty, symbol.isEmpty || size.width >= 380 {
                    tx(unit, T.Size.meta, bold: false).foregroundStyle(T.text2)
                        .lineLimit(1).minimumScaleFactor(0.8)
                        .padding(.horizontal, 9).padding(.vertical, 4)
                        .background(T.ink(0.10), in: Capsule())
                }
            }
            tx(main.title, T.Size.meta, bold: false).foregroundStyle(T.text2).lineLimit(1)
            ForEach(cards.filter { $0.id != main.id }) { item in
                HStack {
                    tx(item.title, T.Size.meta, bold: false).foregroundStyle(T.text2).lineLimit(1)
                    Spacer(minLength: 4)
                    num(balanceLabel(item), T.Size.meta, weight: .bold).foregroundStyle(T.text).lineLimit(1)
                }
            }
        }
    }

    private func balanceLabel(_ item: QuotaCard) -> String {
        guard case .balance(let amount, let unit) = item.value else { return cardValue(item) }
        return QuotaNumbers.labeledBalance(amount, unit: unit)
    }

    /// 16:9、4:3 的一行放不下标题、条目、字和条四样，压底只留条（`words` 为真的横排版除外）。
    @ViewBuilder private func cycleFooter(_ card: QuotaCard, words: Bool = false) -> some View {
        if desk, case .percent(_, let minutes?, let resets?) = card.value {
            let elapsed = min(1, max(0, 1 - resets.timeIntervalSince(vm.now) / (minutes * 60)))
            DeskFoot(label: (9000...12000).contains(minutes) ? L("本周已过", "Week elapsed") : L("周期已过", "Cycle elapsed"), short: L("已过", "Past"),
                     value: "\(QuotaNumbers.percent(elapsed * 100))%", trailing: TimeText.reset(resets, now: vm.now, short: true),
                     fraction: elapsed, hue: QuotaColors.colors(for: card.id), fit: fit)
        } else if fit.thin, !words, case .percent(_, let minutes?, let resets?) = card.value {
            GlowBar(fraction: min(1, max(0, 1 - resets.timeIntervalSince(vm.now) / (minutes * 60))),
                    colors: QuotaColors.colors(for: card.id), height: fit.bar)
        } else if !compact && !vertical && size.width >= 560 {
            CycleBar(provider: provider, cards: cards, now: vm.now)
        } else if case .percent(_, let minutes?, let resets?) = card.value {
            let elapsed = min(1, max(0, 1 - resets.timeIntervalSince(vm.now) / (minutes * 60)))
            let reset = TimeText.reset(resets, now: vm.now, short: compact)
            let colors = QuotaColors.colors(for: card.id)
            VStack(alignment: .leading, spacing: 5) {
                HStack {
                    if size.width >= 280 {
                        tx(L("周期", "Cycle"), T.Size.meta, bold: false).foregroundStyle(T.text2)
                        RollFigure(figure: Figure("\(QuotaNumbers.percent(elapsed * 100))%", T.Size.meta, ink: .flat(T.text))) { $0 }
                        Spacer(minLength: 4)
                    }
                    ResetLine(line: reset, at: resets, align: .trailing) { tx($0, T.Size.meta, bold: false).foregroundStyle(T.text2).lineLimit(1).minimumScaleFactor(0.75) }
                }
                .pageText()
                GeometryReader { g in
                    Capsule().fill(T.ink(0.10)).overlay(alignment: .leading) {
                        RollingValue(value: elapsed, slack: 0.02) { v in Capsule().fill(costFill(colors)).frame(width: max(4, g.size.width * v)) }
                    }
                }.frame(height: 7).pageBar()
            }
        }
    }
}

struct BoardSpendTotal: View {
    let vm: CostVM
    let showRing: Bool
    let size: CGSize
    /// 全局消费样式：够大（≥400×400）时照原版左边面板画。
    var style: CostStyle = .ring
    /// 给了就把周期切换放在总额下面。
    var onPeriod: ((CostPeriod) -> Void)? = nil
    var act: (NoticeAction) -> Void = { _ in }

    static func large(_ size: CGSize) -> Bool { size.width >= 400 && size.height >= 400 }

    var body: some View {
        let large = Self.large(size)
        if let notice = vm.notice {
            Notice(spec: notice, compact: true, act: act).padding(T.Board.compactInset)
                .frame(maxWidth: .infinity, maxHeight: .infinity)
        } else if large && style == .rank {
            CostRankHero(vm: vm, onPeriod: onPeriod)
        } else if large && style == .trend {
            CostTrendHero(vm: vm, onPeriod: onPeriod)
        } else if large && style == .ring && showRing {
            // 原版 432×480 里环半径 144、线宽 40；按积木尺寸等比缩放。
            CostRingHero(vm: vm, scale: (onPeriod == nil ? 1 : 0.9) * min(1.25, size.width / costHeroWidth, size.height / Stage.cardHeight), onPeriod: onPeriod)
        } else if let onPeriod {
            VStack(spacing: 0) { compactBody.frame(maxHeight: .infinity); PeriodSwitch(active: vm.period, onSelect: onPeriod).pagePop() }.padding(.vertical, 26)
        } else {
            compactBody
        }
    }

    private var compactBody: some View {
        let diameter = min(300, size.width * 0.68, size.height * 0.70), ring = showRing && diameter >= 116
        return ZStack {
            if ring { CostTotalRing(providers: vm.providers, radius: diameter / 2, line: min(36, diameter * 0.13)) }
            VStack(spacing: 5) {
                let figure = SpendFigure.make(vm.knownTotal, min(T.Size.costTotal, max(T.Size.railValue, diameter * 0.30)), ink: costLeadInk(vm))
                RollFigure(figure: figure, align: .center) { $0.lineLimit(1).minimumScaleFactor(0.55) }
                    .flowSpot(.total, .figure(figure, .center))
                RollLine(line: ring ? vm.ringName : vm.periodName) { tx($0, T.Size.meta, bold: false).foregroundStyle(T.text2).lineLimit(1).minimumScaleFactor(0.6) }.pagePop()
            }
            .padding(.horizontal, T.Board.compactInset)
            .frame(width: ring ? diameter * 0.89 : size.width)
        }
    }
}

struct BoardSpendDetail: View {
    let vm: CostVM
    let style: WidgetCostStyle
    let size: CGSize
    var act: (NoticeAction) -> Void = { _ in }

    var body: some View {
        let tall = size.height >= 400
        if let notice = vm.notice {
            Notice(spec: notice, compact: true, act: act).padding(T.Board.compactInset)
                .frame(maxWidth: .infinity, maxHeight: .infinity)
        } else if tall && style == .columns && size.width >= 1100 {
            CostRingColumns(vm: vm)
        } else if tall && style == .ranking && size.width >= 1100 && size.height >= 478 {
            // 原版横条满长 780、右边留 296 放金额；窄一点的积木把横条收短。
            CostRankLanes(vm: vm, trackWidth: min(780, size.width - 372 - 296))
        } else if tall && style == .trend && size.width >= trendWidth {
            CostTrendChart(vm: vm)
        } else {
            compactBody
        }
    }

    /// 趋势原版画法要的宽度：7 天每天三家并排（柱宽 52、间距 10），本月每天一根叠柱；左右内边距 64。
    private var trendWidth: CGFloat {
        let days = CGFloat(max(1, vm.dayTotals.count))
        let k = CGFloat(min(3, max(1, vm.providers.count)))
        return vm.period == .month ? days * 24 + 56 : days * (k * 52 + (k - 1) * 10) + 64
    }

    private var compactBody: some View {
        let compact = style == .bars || size.height < 225
        let stacked = style == .columns && size.height >= size.width * 1.6 && size.height >= 960
        let fit = DeskFit(size: size)
        return VStack(alignment: .leading, spacing: T.Board.spacing) {
            if !compact, size.height < 290, style != .trend {
                lanes
            } else if compact {
                bars(showLabels: size.height >= 130)
            } else {
                switch style {
                case .columns:
                    if stacked {
                        ForEach(vm.providers.prefix(3)) { provider in
                            column(provider, showModels: true, stacked: true)
                                .frame(maxHeight: .infinity, alignment: .topLeading)
                        }
                        bars(showLabels: true, barHeight: 120)
                    } else {
                        let layout = size.width >= 625 ? AnyLayout(HStackLayout(alignment: .top, spacing: 20))
                            : AnyLayout(VStackLayout(alignment: .leading, spacing: 12))
                        layout { ForEach(vm.providers.prefix(3)) { column($0, showModels: size.width >= 625 && size.height >= 360) } }
                        bars(showLabels: size.height >= 320)
                    }
                case .ranking:
                    Spacer(minLength: 0)
                    ForEach(vm.providers.sorted { $0.total > $1.total }) { ranking($0) }
                    Spacer(minLength: 0)
                case .trend:
                    bars(showLabels: true)
                case .bars:
                    bars(showLabels: true)
                }
            }
        }
        .padding(stacked ? fit.pad : size.height < 225 ? T.Board.compactInset : size.height < 290 ? fit.pad : T.Board.inset)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .leading)
    }

    /// 一行高：每家一条，和重置倒计时中卡同一种行；三条均分，最后一条压底。
    private var lanes: some View {
        let list = vm.providers.sorted { $0.total > $1.total }.prefix(3)
        let top = max(0.001, list.first?.total ?? 0)
        return VStack(spacing: 0) {
            ForEach(Array(list.enumerated()), id: \.offset) { i, p in
                if i > 0 { Spacer(minLength: 0) }
                VStack(spacing: 5) {
                    HStack(alignment: .firstTextBaseline) {
                        tx(p.name, T.Size.meta).foregroundStyle(p.isZero ? T.text2 : T.text).lineLimit(1).minimumScaleFactor(0.7)
                        Spacer(minLength: 8)
                        RollFigure(figure: SpendFigure.make(p.known, T.Size.name, ink: costProviderInk(p)), align: .trailing) { $0.fixedSize() }
                    }
                    .frame(height: 32).pageText()
                    RollingValue(value: p.total / top) { GlowBar(fraction: $0, colors: p.colors, height: 7) }
                }
                .accessibilityElement(children: .combine)
            }
        }
        .frame(maxHeight: .infinity)
    }

    private func column(_ provider: CostVM.Provider, showModels: Bool, stacked: Bool = false) -> some View {
        let name = tx(provider.name, stacked ? T.Size.provider : T.Size.name).foregroundStyle(T.text)
        let modelSize = stacked ? T.Size.costRow : T.Size.meta
        return VStack(alignment: .leading, spacing: 8) {
            HStack(alignment: .firstTextBaseline, spacing: 0) {
                name.lineLimit(1).minimumScaleFactor(0.6).flowSpot(.name(provider.name), .text(name))
                Spacer(minLength: 10)
                RollFigure(figure: SpendFigure.make(provider.known, stacked ? T.Size.bigNumber : T.Size.railValue2, ink: costProviderInk(provider)), align: .trailing) { $0.lineLimit(1).fixedSize() }.pageText()
            }
            if showModels {
                ForEach(provider.models.prefix(4)) { model in
                    HStack(spacing: 6) {
                        RollLine(line: model.name) { tx($0, modelSize, bold: false).foregroundStyle(T.text2).lineLimit(1).minimumScaleFactor(0.6) }
                        Spacer(minLength: 2)
                        RollFigure(figure: Figure(SpendFigure.text(model.usd), modelSize, weight: .semibold, ink: .flat(T.text)), align: .trailing) { $0.lineLimit(1).fixedSize(horizontal: true, vertical: false) }
                    }
                    .pageText()
                }
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
    }

    private func ranking(_ provider: CostVM.Provider) -> some View {
        let maxValue = max(0.001, vm.providers.map(\.total).max() ?? 0)
        return VStack(alignment: .leading, spacing: 8) {
            column(provider, showModels: false)
            GeometryReader { g in
                Capsule().fill(T.ink(0.10)).overlay(alignment: .leading) {
                    RollingValue(value: provider.total / maxValue) { v in Capsule().fill(costFill(provider.colors)).frame(width: g.size.width * v) }
                }
            }
            .pageBar()
            .frame(height: min(24, size.height * 0.05))
        }
    }

    /// 每天一根，三家按来源色叠起来（和消费页「本月趋势」同一种画法：第一家在最下面，段间留缝）。
    private func bars(showLabels: Bool, barHeight: CGFloat? = nil) -> some View {
        let count = vm.dayLabels.count
        let gap: CGFloat = vm.many ? 3 : 8
        let totals = vm.dayTotals
        let maximum = max(totals.max() ?? 0, 0.001)
        return VStack(spacing: 5) {
            BarRow(pieces: { pieces($0, gap: gap, maximum: maximum) }, count: count) { GeometryReader { g in
                let style = BoardBarAppearance(period: vm.period)
                let slot = max(0, (g.size.width - CGFloat(max(0, count - 1)) * gap) / CGFloat(max(count, 1)))
                HStack(alignment: .bottom, spacing: gap) {
                    ForEach(0..<count, id: \.self) { i in
                        stack(day: i, height: max(3, g.size.height * totals[i] / maximum), radius: style.cornerRadius)
                        .frame(width: min(slot, style.maximumWidth))
                        .opacity(style.opacity(isToday: i == count - 1))
                        .frame(width: slot)
                    }
                }
                .frame(maxHeight: .infinity, alignment: .bottom)
            } }
            .frame(height: barHeight)
            .pageRise()
            if showLabels, size.width < 240, vm.dayLabels.count > 1, let first = vm.dayLabels.first, let last = vm.dayLabels.last {
                // 一格宽排不下七个名字，只写头尾。
                HStack {
                    tx(first, T.Size.meta, bold: false).foregroundStyle(T.text2)
                    Spacer(minLength: 0)
                    tx(last, T.Size.meta, bold: true).foregroundStyle(T.text2)
                }
                .lineLimit(1).pageText()
            } else if showLabels {
                DayRow(labels: vm.dayLabels, size: T.Size.meta, plain: T.text2, today: T.text2) { HStack(spacing: gap) {
                    ForEach(Array(vm.dayLabels.enumerated()), id: \.offset) { i, label in
                        tx(label, T.Size.meta, bold: i == count - 1).foregroundStyle(T.text2)
                            .lineLimit(1).minimumScaleFactor(0.65)
                            .frame(maxWidth: .infinity)
                    }
                } }
                .pageText()
            }
        }
    }

    /// 和 `stack` 同一套尺寸，给 `BarMorph` 用。
    private func pieces(_ size: CGSize, gap: CGFloat, maximum: Double) -> [BarPiece] {
        let count = vm.dayLabels.count, totals = vm.dayTotals, style = BoardBarAppearance(period: vm.period)
        let slot = max(0, (size.width - CGFloat(max(0, count - 1)) * gap) / CGFloat(max(count, 1))), wide = min(slot, style.maximumWidth)
        return (0..<count).flatMap { i -> [BarPiece] in
            let x = (slot + gap) * CGFloat(i) + (slot - wide) / 2, h = max(3, size.height * totals[i] / maximum), column = CGRect(x: x, y: size.height - h, width: wide, height: h)
            let parts = vm.providers.compactMap { p in p.daily.indices.contains(i) && p.daily[i] > 0 ? (p, p.daily[i]) : nil }, alpha = style.opacity(isToday: i == count - 1)
            if parts.isEmpty {
                let r = CGRect(x: x, y: size.height - 3, width: wide, height: 3)
                return [BarPiece(day: i, source: vm.providers.first?.name ?? "", rect: r, column: r, radius: 1.5, colors: .init((T.ink(0.10), T.ink(0.10))), opacity: alpha)]
            }
            let seam: CGFloat = h >= 40 ? 2 : 0, room = h - seam * CGFloat(parts.count - 1), sum = max(parts.reduce(0) { $0 + $1.1 }, 0.0001)
            var y = size.height
            return parts.map { p, v in
                let one = room * CGFloat(v / sum), r = CGRect(x: x, y: y - one, width: wide, height: one)
                y -= one + seam
                return BarPiece(day: i, source: p.name, rect: r, column: column, radius: min(style.cornerRadius, h / 2), colors: .init(p.colors), opacity: alpha)
            }
        }
    }

    @ViewBuilder private func stack(day i: Int, height: CGFloat, radius: CGFloat) -> some View {
        let parts = vm.providers.compactMap { p -> (Double, (Color, Color))? in
            let v = p.daily.indices.contains(i) ? p.daily[i] : 0
            return v > 0 ? (v, p.colors) : nil
        }
        let sum = max(parts.reduce(0) { $0 + $1.0 }, 0.0001)
        let seam: CGFloat = height >= 40 ? 2 : 0
        let room = height - seam * CGFloat(max(parts.count - 1, 0))
        if parts.isEmpty {
            Capsule().fill(T.ink(0.10)).frame(height: 3)
        } else {
            VStack(spacing: seam) {
                ForEach(Array(parts.enumerated().reversed()), id: \.offset) { _, part in
                    Rectangle().fill(costFill(part.1)).frame(height: room * CGFloat(part.0 / sum))
                }
            }
            .clipShape(RoundedRectangle(cornerRadius: min(radius, height / 2), style: .continuous))
        }
    }
}

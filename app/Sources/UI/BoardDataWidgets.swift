import SwiftUI

struct BoardQuotaWidget: View {
    let vm: QuotaVM
    let config: WidgetConfig
    let size: CGSize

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
    private var padding: CGFloat { compact ? T.Board.compactInset : T.Board.inset }

    var body: some View {
        // 原版卡片画法：放得下圆环、标题和周期条（约 470 高）才用；带货币单位的余额原版只留一位小数，仍走紧凑画法保住精度。
        let currency = cards.contains { card in
            // 货币余额（单位是 USD、CNY 这类三个大写字母的币种）；Credits、可用次数等不算。
            guard case .balance(_, let unit) = card.value else { return false }
            return unit.count == 3 && unit.allSatisfy { $0.isASCII && $0.isUppercase }
        }
        if size.height >= 470, size.width >= 560, !cards.isEmpty, !currency {
            // 大卡和额度页原版一张卡同一画法；底板由积木外层给。
            let plan = config.showPlanBadge ? vm.badge(provider, legacy: config.legacyPlanBadge) : nil
            ProviderTile(provider: provider, cards: Array(cards.prefix(4)), vm: vm, width: size.width, height: size.height,
                         framed: false, plan: .some(plan))
        } else {
            compactBody
        }
    }

    private var compactBody: some View {
        Group {
            if size.height < 200, size.width >= 620, let main = rings.first {
                thinUsage(main)
            } else {
                standardBody
            }
        }
        .padding(padding)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .leading)
        .saturation(vm.stale[provider] == nil ? 1 : 0.4)
    }

    private var standardBody: some View {
        VStack(alignment: .leading, spacing: compact ? 5 : 8) {
            header
            Spacer(minLength: 0)
            if let first = rings.first {
                if vertical { verticalUsage(first) }
                else { horizontalUsage(first) }
            } else if let balance = cards.first(where: { if case .balance = $0.value { true } else { false } }) {
                balanceBody(balance)
            } else {
                let off = !QuotaProvider.cliProviders.contains(config.provider)
                let message = vm.problems[provider] ?? (cards.isEmpty && config.selectedItems == [] ? L("没有勾选条目", "No items selected") :
                    off ? L("在设置的账号页连接来源", "Connect this provider in Accounts") : L("暂无额度数据", "No usage data"))
                tx(message, T.Size.meta, bold: false).foregroundStyle(T.text2)
                    .lineLimit(3).minimumScaleFactor(0.82)
            }
            Spacer(minLength: 0)
            if let cycle = CycleBar.longest(rings, now: vm.now) { cycleFooter(cycle) }
        }
    }

    private func thinUsage(_ main: QuotaCard) -> some View {
        HStack(alignment: .center, spacing: T.Board.inset) {
            VStack(alignment: .leading, spacing: 9) {
                tx(provider, T.Size.provider).foregroundStyle(T.text).lineLimit(1).minimumScaleFactor(0.7)
                if config.showPlanBadge, let plan = vm.badge(provider, legacy: config.legacyPlanBadge) {
                    PlanBadge(text: plan, provider: provider).lineLimit(1).minimumScaleFactor(0.72)
                }
            }
            .frame(width: min(225, size.width * 0.25), alignment: .leading)
            ring(main, diameter: min(112, (size.height - padding * 2) * 0.80))
            legend.frame(maxWidth: .infinity)
            if let cycle = CycleBar.longest(rings, now: vm.now) {
                cycleFooter(cycle).frame(width: min(200, size.width * 0.23))
            }
        }
    }

    private var header: some View {
        let plan = config.showPlanBadge ? vm.badge(provider, legacy: config.legacyPlanBadge) : nil
        return HStack(spacing: 8) {
            tx(provider, T.Size.provider).foregroundStyle(T.text).lineLimit(1)
                .minimumScaleFactor(0.68).layoutPriority(1)
            if let plan, !plan.isEmpty {
                PlanBadge(text: plan, provider: provider)
                    .lineLimit(1).minimumScaleFactor(0.72)
                    .frame(maxWidth: max(75, size.width * 0.32))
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
                                   size.height * (compact ? 0.43 : 0.52)))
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
                          line: CGFloat(m.line) * scale, now: vm.now, showUsed: vm.showUsed)
            }
            if let mainValue {
                num("\(QuotaNumbers.percent(mainValue))", readoutSize, weight: .heavy)
                    .foregroundStyle(LinearGradient(colors: T.numberColors(a, b), startPoint: .top, endPoint: .bottom))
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
                    num(cardValue(card), T.Size.meta, weight: .bold).foregroundStyle(T.accent(a))
                        .lineLimit(1).minimumScaleFactor(0.74)
                }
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
                tx(unit, T.Size.meta, bold: false).foregroundStyle(T.text2)
                    .lineLimit(1).minimumScaleFactor(0.8)
                    .padding(.horizontal, 9).padding(.vertical, 4)
                    .background(T.ink(0.10), in: Capsule())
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

    @ViewBuilder private func cycleFooter(_ card: QuotaCard) -> some View {
        if !compact && !vertical && size.width >= 560 {
            CycleBar(provider: provider, cards: cards, now: vm.now)
        } else if case .percent(_, let minutes?, let resets?) = card.value {
            let elapsed = min(1, max(0, 1 - resets.timeIntervalSince(vm.now) / (minutes * 60)))
            let reset = TimeText.reset(resets, now: vm.now, short: compact)
            let colors = QuotaColors.colors(for: card.id)
            VStack(alignment: .leading, spacing: 5) {
                HStack {
                    if size.width >= 280 {
                        tx(L("周期", "Cycle"), T.Size.meta, bold: false).foregroundStyle(T.text2)
                        num("\(QuotaNumbers.percent(elapsed * 100))%", T.Size.meta, weight: .bold).foregroundStyle(T.text)
                        Spacer(minLength: 4)
                    }
                    tx(reset, T.Size.meta, bold: false).foregroundStyle(T.text2)
                        .lineLimit(1).minimumScaleFactor(0.75)
                }
                GeometryReader { g in
                    Capsule().fill(T.ink(0.10)).overlay(alignment: .leading) {
                        Capsule().fill(costFill(colors)).frame(width: max(4, g.size.width * elapsed))
                    }
                }.frame(height: 7)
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

    var body: some View {
        let large = size.width >= 400 && size.height >= 400 && !vm.providers.isEmpty
        if large && style == .rank {
            CostRankHero(vm: vm)
        } else if large && style == .trend {
            CostTrendHero(vm: vm)
        } else if large && style == .ring && showRing {
            // 原版 464×480 里环半径 160、线宽 44；按积木尺寸等比缩放。
            CostRingHero(vm: vm, scale: min(1.25, size.width / costHeroWidth, size.height / Stage.cardHeight))
        } else {
            compactBody
        }
    }

    @ViewBuilder private var compactBody: some View {
        let diameter = min(300, size.width * 0.68, size.height * 0.70)
        ZStack {
            if showRing && diameter >= 116 && !vm.providers.isEmpty {
                CostTotalRing(providers: vm.providers, radius: diameter / 2, line: min(36, diameter * 0.13))
            }
            VStack(spacing: 5) {
                costMoney(vm.total, min(T.Size.costTotal, max(T.Size.railValue, diameter * 0.30)))
                    .foregroundStyle(costLeadStyle(vm))
                    .lineLimit(1).minimumScaleFactor(0.55)
                tx(vm.periodName, T.Size.meta, bold: false).foregroundStyle(T.text2)
                    .lineLimit(1).minimumScaleFactor(0.75)
            }
            .padding(.horizontal, T.Board.compactInset)
            .frame(width: showRing && diameter >= 116 ? diameter * 0.89 : size.width)
        }
    }
}

struct BoardSpendDetail: View {
    let vm: CostVM
    let style: WidgetCostStyle
    let size: CGSize

    var body: some View {
        let tall = size.height >= 400 && !vm.providers.isEmpty
        if tall && style == .columns && size.width >= 1100 {
            CostRingColumns(vm: vm)
        } else if tall && style == .ranking && size.width >= 1100 && size.height >= 478 {
            // 原版横条满长 860、右边留 296 放金额；窄一点的积木把横条收短。
            CostRankLanes(vm: vm, trackWidth: min(860, size.width - 372 - 296))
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
        return VStack(alignment: .leading, spacing: T.Board.spacing) {
            if vm.providers.isEmpty {
                tx(vm.scanning ? L("正在统计", "Calculating") : L("暂无消费明细", "No spend data"), T.Size.meta, bold: false)
                    .foregroundStyle(T.text2).frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if compact {
                bars(showLabels: size.height >= 130, stacked: false)
            } else {
                switch style {
                case .columns:
                    let layout = size.width >= 625 ? AnyLayout(HStackLayout(alignment: .top, spacing: 20))
                        : AnyLayout(VStackLayout(alignment: .leading, spacing: 12))
                    layout { ForEach(vm.providers.prefix(3)) { column($0, wide: size.width >= 625) } }
                    bars(showLabels: size.height >= 320, stacked: false)
                case .ranking:
                    Spacer(minLength: 0)
                    ForEach(vm.providers.sorted { $0.total > $1.total }) { ranking($0) }
                    Spacer(minLength: 0)
                case .trend:
                    bars(showLabels: true, stacked: true)
                case .bars:
                    bars(showLabels: true, stacked: false)
                }
            }
        }
        .padding(size.height < 225 ? T.Board.compactInset : T.Board.inset)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .leading)
    }

    private func column(_ provider: CostVM.Provider, wide: Bool) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                tx(provider.name, T.Size.name).foregroundStyle(T.text).lineLimit(1).minimumScaleFactor(0.71)
                Spacer(minLength: 2)
                costMoney(provider.total, T.Size.railValue2).foregroundStyle(costProviderStyle(provider))
                    .lineLimit(1).minimumScaleFactor(0.7)
            }
            if wide && size.height >= 360 {
                ForEach(provider.models.prefix(4)) { model in
                    HStack(spacing: 6) {
                        tx(model.name, T.Size.meta, bold: false).foregroundStyle(T.text2)
                            .lineLimit(2).minimumScaleFactor(0.7)
                        Spacer(minLength: 2)
                        num(Money.text(model.usd), T.Size.meta, weight: .semibold)
                            .foregroundStyle(T.text).lineLimit(1).fixedSize(horizontal: true, vertical: false)
                    }
                }
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
    }

    private func ranking(_ provider: CostVM.Provider) -> some View {
        let maxValue = max(0.001, vm.providers.map(\.total).max() ?? 0)
        return VStack(alignment: .leading, spacing: 8) {
            column(provider, wide: false)
            GeometryReader { g in
                Capsule().fill(T.ink(0.10)).overlay(alignment: .leading) {
                    Capsule().fill(costFill(provider.colors)).frame(width: g.size.width * provider.total / maxValue)
                }
            }
            .frame(height: min(24, size.height * 0.05))
        }
    }

    private func bars(showLabels: Bool, stacked: Bool) -> some View {
        let count = vm.dayLabels.count
        let gap: CGFloat = vm.many ? 3 : 8
        let maximum = max(vm.dayTotals.max() ?? 0, 0.001)
        return VStack(spacing: 5) {
            GeometryReader { g in
                let style = BoardBarAppearance(period: vm.period)
                let slot = max(0, (g.size.width - CGFloat(max(0, count - 1)) * gap) / CGFloat(max(count, 1)))
                let shape = RoundedRectangle(cornerRadius: style.cornerRadius, style: .continuous)
                HStack(alignment: .bottom, spacing: gap) {
                    ForEach(0..<count, id: \.self) { i in
                        Group {
                            if stacked {
                                VStack(spacing: 0) {
                                    ForEach(vm.providers) { provider in
                                        let v = provider.daily.indices.contains(i) ? provider.daily[i] : 0
                                        if v > 0 { Rectangle().fill(costFill(provider.colors)).frame(height: g.size.height * v / maximum) }
                                    }
                                }
                                .clipShape(shape)
                            } else {
                                let value = vm.dayTotals[i]
                                let lead = vm.providers.max { a, b in
                                    (a.daily.indices.contains(i) ? a.daily[i] : 0) < (b.daily.indices.contains(i) ? b.daily[i] : 0)
                                }
                                shape.fill(lead.map { AnyShapeStyle(costFill($0.colors)) } ?? AnyShapeStyle(T.ink(0.10)))
                                    .frame(height: max(3, g.size.height * value / maximum))
                            }
                        }
                        .frame(width: min(slot, style.maximumWidth))
                        .opacity(style.opacity(isToday: i == count - 1))
                        .frame(width: slot)
                    }
                }
                .frame(maxHeight: .infinity, alignment: .bottom)
            }
            if showLabels {
                HStack(spacing: gap) {
                    ForEach(Array(vm.dayLabels.enumerated()), id: \.offset) { i, label in
                        tx(label, T.Size.meta, bold: i == count - 1).foregroundStyle(T.text2)
                            .lineLimit(1).minimumScaleFactor(0.65)
                            .frame(maxWidth: .infinity)
                    }
                }
            }
        }
    }
}

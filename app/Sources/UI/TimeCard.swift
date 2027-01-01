import SwiftUI

// 时间卡：额度、消费两页左边那一块（带鱼屏竖着放，16:9、4:3、竖屏排成顶上一条）。
// 时间、日期、今天、提示在两页的位置一模一样，互翻时站着不动，只有最下面那一行字在翻。
// 边框默认不画，字直接落在页面底色上；设置「额度与消费 › 时间卡边框」打开后垫一块和旁边一样的卡片。

private struct TimeCardFrameKey: EnvironmentKey { static let defaultValue = false }
extension EnvironmentValues {
    var timeCardFrame: Bool { get { self[TimeCardFrameKey.self] } set { self[TimeCardFrameKey.self] = newValue } }
}

/// 时间卡上写什么。
struct TimeCardInfo {
    enum Note: Equatable { case updated(String), warn(String), change(Int) }
    var now: Date
    var date: String? = nil
    /// 空 = 没有这个数（没有记录、有记录没读到、只有缺价的用量）：那一行不出，也不写 $0。
    var today: Double? = nil
    /// 还没数完过一次：金额的位置只写「正在统计」。
    var counting = false
    /// 设置里关掉「今天」时为假。
    var wantsToday = true
    var showToday: Bool { wantsToday && (today != nil || counting) }
    var note: Note? = nil
    /// 命令行掉线的来源：「今天」的位置换成重新登录。
    var login: String? = nil

    /// 两页的「今天」是同一个数、同一条规则，只有提示不一样。
    /// `today` 只有录动效时给（`scripts/motion-reel`，金额正在滚），App 里不传。
    static func usage(_ vm: QuotaVM, spend: CostVM, today: Double? = nil) -> TimeCardInfo {
        TimeCardInfo(now: vm.now, date: TimeText.date(vm.now), today: today ?? spend.today, counting: spend.scanning, note: note(vm), login: login(vm))
    }
    static func spend(_ vm: CostVM) -> TimeCardInfo {
        TimeCardInfo(now: vm.now, date: TimeText.date(vm.now), today: vm.today, counting: vm.scanning, note: note(vm))
    }

    /// 卡片上已经有登录按钮的那家，这里不再重复。
    static func login(_ vm: QuotaVM) -> String? { vm.problems.keys.sorted().first { vm.problems[$0] == QuotaStore.shortText(.notLoggedIn) && vm.cardNotices[$0] == nil } }
    /// 提示和更新时间合成一行：先写读不到，再写偏快，都没有才写更新时间。
    static func note(_ vm: QuotaVM, fast showFast: Bool = true, updated: Bool = true) -> Note? {
        if updated, let m = vm.stale.values.max() {
            return .warn(m < 0 ? L("更新时间未知", "Update unknown") : L("停在 \(TimeText.ago(m))", "Stale \(TimeText.ago(m))"))
        }
        let fast = vm.cards.filter { $0.pace(now: vm.now)?.fast == true }.count
        if showFast, fast > 0 { return .warn(L("\(fast) 项偏快", "\(fast) fast")) }
        return updated ? vm.updatedMinutes.map { .updated(L(TimeText.ago($0) + "更新", TimeText.ago($0))) } : nil
    }
    static func note(_ vm: CostVM) -> Note? {
        vm.weekChange.map { .change(Int(($0 * 100).rounded())) }
    }
}

struct TimeCard: View {
    enum Shape: Equatable { case tall, strip, blocks, double }

    let info: TimeCardInfo
    var size = CGSize(width: Stage.cardsX - Stage.gap - Stage.cardTop, height: Stage.cardHeight)
    /// 「7 天 / 本月」写在时间卡里（16:9、4:3、竖屏）；带鱼屏放在总额下面，这里是空。
    var period: CostPeriod? = nil
    var onPeriod: (CostPeriod) -> Void = { _ in }
    var onToday: (() -> Void)? = nil
    var onLogin: (String) -> Void = { _ in }
    /// 排在顶上那条：角落的栏下来时，会被它切到的那几样先淡掉。
    var underBar = false
    @Environment(\.timeCardFrame) private var framed

    static func shape(_ size: CGSize) -> Shape {
        if size.height >= 280, size.height >= size.width * 0.7 { return .tall }
        return size.width >= 1100 ? .strip : size.width >= 720 ? .blocks : .double
    }

    var body: some View {
        Group {
            switch Self.shape(size) {
            case .tall: tall
            case .strip: strip
            case .blocks: blocks
            case .double: double
            }
        }
        .frame(width: size.width, height: size.height, alignment: .topLeading)
        .background { if framed { Panel().flowSpot(.panel(-1), .panel(32)).transition(.identity) } }
    }

    // MARK: 四种排法

    private var tall: some View {
        let k = min(1, size.width / 344, size.height / 400)
        return VStack(alignment: .leading, spacing: 0) {
            clock(112 * k).frame(height: 104 * k)
            day(28 * k).padding(.top, 6 * k)
            if let period { PeriodSwitch(active: period, onSelect: onPeriod).pagePop().padding(.top, 14 * k) }
            Spacer(minLength: 0)
            if let login = info.login {
                signedOut(login, 28 * k)
                Button { onLogin(login) } label: {
                    tx(L("重新登录", "Sign in"), max(24, T.Size.name * k)).foregroundStyle(Self.onAmber)
                        .frame(maxWidth: .infinity).frame(height: 60 * k).background(Capsule().fill(Self.amber)).contentShape(Rectangle().inset(by: -8))
                }
                .buttonStyle(PressStyle()).pagePop().padding(.top, 14 * k).padding(.bottom, 12 * k)
            } else if info.showToday {
                todayButton {
                    VStack(alignment: .leading, spacing: 0) {
                        label(28 * k)
                        amount(76 * k).frame(height: 84 * k, alignment: .leading)
                    }
                }
            }
            note(26 * k).frame(height: 40 * k, alignment: .leading).padding(.top, 8 * k)
        }
        .padding(28 * k)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
    }

    private var strip: some View {
        fitting { words in
            HStack(alignment: .firstTextBaseline, spacing: 20) {
                clock(92).fixedSize()
                day(28)
                Spacer(minLength: 0)
                HStack(alignment: .firstTextBaseline, spacing: 20) {
                    if let period { PeriodSwitch(active: period, onSelect: onPeriod).pagePop().padding(.trailing, 8) }
                    if words != .none { note(26, words).padding(.trailing, 12) }
                    if let login = info.login { signedOut(login, 26); chip(login) }
                    else if info.showToday { todayButton { HStack(alignment: .firstTextBaseline, spacing: 20) { label(26); amount(56) } } }
                }
                .clearOfBar(underBar)
            }
        }
        .padding(.horizontal, 32)
        .frame(maxHeight: .infinity)
    }

    /// 4:3：一行放不下一整条，时间和日期、今天和金额各叠成一块。
    private var blocks: some View {
        fitting { words in
            HStack(spacing: 24) {
                VStack(alignment: .leading, spacing: 2) { clock(84).fixedSize().frame(height: 80); day(26) }
                Spacer(minLength: 0)
                HStack(spacing: 24) {
                    if let period { PeriodSwitch(active: period, onSelect: onPeriod).pagePop() }
                    if words != .none { note(26, words) }
                    if let login = info.login { VStack(alignment: .trailing, spacing: 10) { signedOut(login, 26); chip(login) } }
                    else if info.showToday {
                        todayButton { VStack(alignment: .trailing, spacing: 2) { label(26); amount(60).frame(height: 68) } }
                    }
                }
                .clearOfBar(underBar)
            }
        }
        .padding(.horizontal, 28)
        .frame(maxHeight: .infinity)
    }

    /// 竖屏和混搭页的小格：两行。时间、日期、今天在两页同一处，右上角一页写提示、一页放周期。
    private var double: some View {
        let k = min(1, size.height / 224)
        func row(_ showDay: Bool, _ words: Words) -> some View {
            HStack(alignment: .firstTextBaseline, spacing: 14) {
                if showDay { HStack(alignment: .firstTextBaseline, spacing: 0) { strut(56 * k); day(26 * k) } }
                Spacer(minLength: 0)
                if period != nil, words != .none { note(26 * k, words).padding(.trailing, 6) }
                if let login = info.login { signedOut(login, 26 * k); chip(login) }
                else if info.showToday { todayButton { HStack(alignment: .firstTextBaseline, spacing: 12) { label(26 * k); amount(56 * k) } } }
            }
        }
        return VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 14) {
                clock(96 * k).frame(height: 92 * k)
                Spacer(minLength: 0)
                if let period { PeriodSwitch(active: period, onSelect: onPeriod).pagePop() } else { note(26 * k) }
            }
            .clearOfBar(underBar)
            Spacer(minLength: 0)
            ViewThatFits(in: .horizontal) { row(true, .full); row(true, .short); row(true, .none); row(false, .none) }
        }
        .padding(.horizontal, 28 * k).padding(.vertical, 24 * k)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }

    // MARK: 零件（字最小 24）

    /// 一行排不下时提示先让：「比上周 +12%」收成「+12%」，再不够就不写。
    private enum Words { case full, short, none }
    private func fitting<V: View>(@ViewBuilder _ content: @escaping (Words) -> V) -> some View {
        ViewThatFits(in: .horizontal) { content(.full); content(.short); content(.none) }
    }

    private func clock(_ size: CGFloat) -> some View {
        let text = num(TimeText.clock(info.now), size.rounded(), weight: .heavy).foregroundStyle(T.text)
        return text.lineLimit(1).minimumScaleFactor(0.8).flowSpot(.clock, .text(text))
    }
    @ViewBuilder private func day(_ size: CGFloat) -> some View {
        if let date = info.date {
            let text = tx(date, max(24, size.rounded()), bold: false).foregroundStyle(T.text2)
            text.lineLimit(1).fixedSize().flowSpot(.date, .text(text))
        }
    }
    private func label(_ size: CGFloat) -> some View {
        let text = tx(L("今天", "Today"), max(24, size.rounded()), bold: false).foregroundStyle(T.text2)
        return text.lineLimit(1).fixedSize().flowSpot(.todayLabel, .text(text))
    }
    /// 金额和「正在统计」占一样高、同一条基线，数完换上金额时别的字不动。
    @ViewBuilder private func amount(_ size: CGFloat) -> some View {
        if info.counting {
            let text = Self.tall(size) + tx(Copy.p0_t, max(24, (size * 0.5).rounded())).foregroundStyle(T.text)
            text.lineLimit(1).fixedSize().flowSpot(.today, .text(text))
        } else {
            let figure = SpendFigure.make(info.today, size.rounded(), ink: .flat(T.text))
            RollFigure(figure: figure) { $0.lineLimit(1).minimumScaleFactor(0.6) }.flowSpot(.today, .figure(figure, .leading))
        }
    }
    /// 没有宽度，只有金额那么高。两行排法的第二行用它撑着，没有「今天」时日期也不会上下挪。
    private static func tall(_ size: CGFloat) -> Text { num("\u{200B}", size.rounded(), weight: .heavy) }
    private func strut(_ size: CGFloat) -> some View { Self.tall(size).lineLimit(1).fixedSize().accessibilityHidden(true) }
    @ViewBuilder private func todayButton<V: View>(@ViewBuilder _ content: () -> V) -> some View {
        if let onToday {
            Button(action: onToday) { content().contentShape(Rectangle().inset(by: -12)) }.buttonStyle(PressStyle())
        } else { content() }
    }
    private func signedOut(_ name: String, _ size: CGFloat) -> some View {
        tx(name + L(" 掉线了", " signed out"), max(24, size.rounded())).foregroundStyle(T.text).lineLimit(1).minimumScaleFactor(0.8).pageText()
    }
    private func chip(_ name: String) -> some View {
        Button { onLogin(name) } label: {
            tx(L("重新登录", "Sign in"), T.Size.meta).foregroundStyle(Self.onAmber).fixedSize().padding(.horizontal, 22).padding(.vertical, 8)
                .background(Capsule().fill(Self.amber)).contentShape(Rectangle().inset(by: -14))
        }
        .buttonStyle(PressStyle()).pagePop()
    }
    @ViewBuilder private func note(_ size: CGFloat, _ words: Words = .full) -> some View {
        let size = max(24, size.rounded())
        switch info.note {
        case .updated(let text)?: tx(text, size, bold: false).foregroundStyle(T.text2).lineLimit(1).pageText()
        case .warn(let text)?:
            HStack(alignment: .firstTextBaseline, spacing: 8) {
                Image(systemName: "exclamationmark.triangle.fill").font(.system(size: size - 4, weight: .bold))
                tx(text, size).lineLimit(1)
            }
            .foregroundStyle(T.warn).pageText()
        case .change(let pct)?:
            HStack(alignment: .firstTextBaseline, spacing: 10) {
                if words == .full { tx(L("比上周", "vs last week"), size, bold: false).foregroundStyle(T.text2) }
                num((pct > 0 ? "+" : "") + "\(pct)%", size + 6, weight: .heavy).foregroundStyle(pct > 0 ? T.warn : T.good)
            }
            .lineLimit(1).fixedSize().pageText()
        case nil: Color.clear.frame(width: 0, height: 0)
        }
    }

    static let amber = Color(hex: 0xFFC04D), onAmber = Color(hex: 0x1A1206)
}

/// 金额的写法：不知道写横线，不到半分钱写「<$0.01」，都不冒充 $0。
enum SpendFigure {
    static let tiny = "<$0.01"
    /// 照两位小数写会变成 0.00 的才换写法；0.005 起四舍五入已经是 $0.01。
    static func isTiny(_ v: Double) -> Bool { v > 0 && v < 0.005 }
    /// 模型明细那样的一行小字。
    static func text(_ v: Double) -> String { isTiny(v) ? tiny : Money.text(v) }
    /// 总环中间：平时不带 $。
    static func ring(_ v: Double?, _ size: CGFloat, ink: Figure.Ink) -> Figure { Figure(v.map { isTiny($0) ? tiny : Money.bare($0) } ?? "—", size, weight: .heavy, ink: ink) }
    static func make(_ v: Double?, _ size: CGFloat, dollar: CGFloat = 0.6, dollarColor: Color? = nil, ink: Figure.Ink) -> Figure {
        guard let v else { return Figure("—", size, weight: .heavy, ink: ink) }
        if isTiny(v) { return Figure(tiny, size, weight: .heavy, ink: ink) }
        return dollarColor.map { Figure(amount: v, size, dollar: dollar, dollarColor: $0, ink: ink) } ?? Figure(money: v, size, dollar: dollar, ink: ink)
    }
}

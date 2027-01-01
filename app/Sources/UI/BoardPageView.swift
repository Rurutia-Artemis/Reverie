import SwiftUI

extension BoardPage {
    func title(at index: Int) -> String {
        switch role {
        case .music: "Music"
        case .quota: "Usage"
        case .cost: "Spend"
        case .mixed: id == "mixed" ? L("一屏混搭", "Dashboard") : L("第 \(index + 1) 页", "Page \(index + 1)")
        }
    }
}

extension WidgetKind {
    var title: String {
        switch self {
        case .statusOverview: L("今日速览", "Status overview")
        case .clock: L("时钟", "Clock")
        case .quotaProvider: L("额度卡", "Provider limits")
        case .musicCover: L("专辑封面", "Album cover")
        case .musicControls: L("音乐控制", "Music controls")
        case .musicLyrics: L("歌词与频谱", "Lyrics & spectrum")
        case .costOverview: L("消费总额", "Spend total")
        case .costDetail: L("消费明细", "Spend breakdown")
        case .resetCountdown: L("重置倒计时", "Next resets")
        case .systemStatus: L("电脑状态", "Mac status")
        case .weather: L("天气", "Weather")
        case .monthCalendar: L("月历", "Calendar")
        case .focusTimer: L("专注计时", "Focus timer")
        }
    }

    var symbol: String {
        switch self {
        case .statusOverview: "list.bullet.rectangle"
        case .clock: "clock"
        case .quotaProvider: "chart.donut"
        case .musicCover: "opticaldisc"
        case .musicControls: "playpause.fill"
        case .musicLyrics: "waveform"
        case .costOverview: "circle.dotted"
        case .costDetail: "chart.bar.xaxis"
        case .resetCountdown: "arrow.counterclockwise"
        case .systemStatus: "cpu"
        case .weather: "cloud.sun"
        case .monthCalendar: "calendar"
        case .focusTimer: "timer"
        }
    }
}

struct BoardRenderData {
    let now: Date
    var music = MusicVM()
    var actions = MusicActions()
    /// 换歌途中的新旧两首；平时只有一首，由 `GridBoardView` 填。
    var stage: FlowStageState?
    var deck: SongDeck?
    var spectrum: AudioSpectrum?
    var useBeat = false
    var translate = false
    var quota: (WidgetConfig?) -> QuotaVM
    var cost: (CostPeriod?) -> CostVM
    var costStyle: CostStyle = .ring
    var coverStyle: CoverStyle = .fullBleed
    /// 工作台示例单给一个「今天」；真上屏时不给，都从 `cost` 取。
    var todayCost: Double?
    var showCost: () -> Void = {}
    var setPeriod: (CostPeriod) -> Void = { _ in }
    /// 真上屏时为真：电脑状态、天气、计时读真数据；工作台、积木盒和固定图画示例。
    var live = false
}

struct GridBoardView: View {
    /// 工作台拖动时整页拆成几层分别画：只画背景，或只画一块积木（底透明）。
    enum Layer: Equatable { case all, background, widget(String) }

    let page: BoardPage
    let engine: MagneticGridEngine
    let data: BoardRenderData
    var layer = Layer.all
    @Environment(\.pageFlow) private var flow

    var body: some View {
        if layer == .all, data.stage == nil, page.widgets.contains(where: { $0.kind.isMusic }) {
            // 有音乐积木的页：换歌、开始停止由这一层带着走。只有音乐积木的页没放歌时是整屏时钟。
            MusicFlowStage(live: data.music, size: engine.canvas, center: coverCenter, clockPage: page.onlyMusic, coverAbove: coverAbove) { stage, deck in
                MusicClockScene(stage: stage, now: data.now, hint: idleHint(data.music.phase), size: engine.canvas) {
                    GridBoardView(page: page, engine: engine, data: staged(stage, deck))
                }
            }
            .frame(width: engine.canvas.width, height: engine.canvas.height)
        } else {
            ZStack(alignment: .topLeading) {
                if layer == .all || layer == .background { background }
                if layer != .background, flow.layer != .ground { widgets }
            }
            .frame(width: engine.canvas.width, height: engine.canvas.height)
            .clipped()
        }
    }

    private func staged(_ stage: FlowStageState, _ deck: SongDeck) -> BoardRenderData {
        var d = data
        d.music = stage.vm; d.stage = stage; d.deck = deck
        return d
    }

    /// 带小时间的控制积木整个在封面下面（16:9、竖屏官方版式）：给出封面下边缘，封面从屏幕上沿进来。
    private var coverAbove: CGFloat? {
        guard let cover = page.widgets.first(where: { $0.kind == .musicCover }),
              let player = page.widgets.first(where: { $0.kind == .musicControls && $0.config.showClock }) else { return nil }
        let c = engine.widgetFrame(cover, cover: data.coverStyle), p = engine.widgetFrame(player, cover: data.coverStyle)
        return p.minY >= c.maxY - 1 ? c.maxY : nil
    }

    /// 颜色从封面积木中间散开；没放封面积木就从画布中间。
    private var coverCenter: CGPoint {
        guard let cover = page.widgets.first(where: { $0.kind == .musicCover }) else { return CGPoint(x: engine.canvas.width / 2, y: engine.canvas.height / 2) }
        let r = engine.widgetFrame(cover, cover: data.coverStyle)
        return CGPoint(x: r.midX, y: r.midY)
    }

    /// 积木下方能伸进去的空当：到下一块积木（或画布底）为止；只有同宽、透明底的时钟可以共用，且要给时钟文字留出高度。
    private func roomBelow(_ widget: BoardWidget, _ rect: CGRect) -> CGFloat {
        let clockText: CGFloat = 110
        let limits = page.widgets.filter { $0.id != widget.id }.compactMap { other -> CGFloat? in
            let f = engine.widgetFrame(other, cover: data.coverStyle)
            guard f.minY >= rect.maxY - 1, f.minX < rect.maxX, f.maxX > rect.minX else { return nil }
            let sharedClock = other.kind == .clock && other.surface == .transparent
                && abs(f.minX - rect.minX) < 1 && abs(f.maxX - rect.maxX) < 1
            return sharedClock ? f.maxY - clockText : f.minY
        }
        return max(0, (limits.min() ?? engine.canvas.height) - rect.maxY)
    }

    /// 正上方紧挨着速览积木：两块合起来就是原版左栏，时钟按左栏底部画。
    private func underStatus(_ rect: CGRect) -> Bool {
        page.widgets.contains { other in
            guard other.kind == .statusOverview else { return false }
            let f = engine.widgetFrame(other, cover: data.coverStyle)
            return f.maxY <= rect.minY + 1 && rect.minY - f.maxY < 40 && f.minX < rect.maxX && f.maxX > rect.minX
        }
    }

    private var widgets: some View {
        ForEach(page.widgets.filter { layer == .all || layer == .widget($0.id) }) { widget in
            let rect = engine.widgetFrame(widget, cover: data.coverStyle), index = page.widgets.firstIndex { $0.id == widget.id } ?? 0
            block(widget, in: rect)
                .frame(width: rect.width, height: rect.height)
                .background {
                    if widget.surface == .card {
                        BoardCard(index: index, own: page.role == .music)
                    }
                }
                .modifier(HeldBlock(index: index, rect: rect, frame: engine.frame))
                .flowOrigin(rect.minX + T.Board.inset, rect.midY)
                .modifier(CardRise(on: widget.surface == .card && widget.kind.isMusic, drop: engine.canvas.height - rect.minY + 40))
                .position(x: rect.midX, y: rect.midY)
        }
    }

    @ViewBuilder private var background: some View {
        if page.widgets.contains(where: { $0.kind.isMusic }), data.music.phase == .track {
            let stage = data.stage ?? .rest(data.music, size: engine.canvas)
            FlowBackground(faces: stage.coverFaces, flow: stage.flow, size: engine.canvas, additionalShade: T.Board.coverShade).pageGround()
        } else {
            PageBackdrop(kind: .board).pageBack()
        }
    }

    @ViewBuilder private func block(_ widget: BoardWidget, in rect: CGRect) -> some View {
        let config = widget.config
        let size = rect.size
        switch widget.kind {
        case .statusOverview:
            BoardStatusWidget(config: config, role: page.role, data: data,
                              horizontal: widget.slot.colSpan >= 3 && widget.slot.rowSpan == 1, size: size,
                              room: roomBelow(widget, rect))
        case .clock:
            BoardClockWidget(config: config, now: data.now, size: size, underStatus: underStatus(rect))
        case .quotaProvider:
            BoardQuotaWidget(vm: data.quota(config), config: config, size: size)
        case .musicCover:
            let bleeds = (config.cover ?? data.coverStyle) == .fullBleed && rect.minX == 0 && rect.height == engine.canvas.height
            // 格子比屏幕高度窄（1920×480、1280×400 这类屏）时正方形封面顶不满上下：差一点就裁掉左右补满，差得多就改成留边。
            let fill = CoverFit.of(width: rect.width, height: rect.height, bleeds: bleeds)
            // 取整数点：封面带暂停收缩的变换，边长带小数时右边会糊半个像素。
            let side = (fill == .inset ? min(rect.width - engine.grid.margin, rect.height - 2 * engine.grid.margin) : min(rect.width, rect.height)).rounded()
            let stage = data.stage ?? .rest(data.music, size: engine.canvas)
            FlowCover(faces: stage.coverFaces, flow: stage.flow, path: FlowCover<CoverView>.path(cell: rect, canvas: engine.canvas), right: rect.maxX) { vm, lead in
                CoverView(art: vm.artwork, side: side, height: fill == .crop ? rect.height : nil, squareLeading: fill == .flush || fill == .crop,
                          leadRadius: lead, glow: vm.palette.glow, dimmed: !vm.playing && vm.phase == .track)
            }
                .flowSpot(.cover, .cover(data.music.artwork, radius: 32, square: fill == .flush || fill == .crop, dimmed: !data.music.playing && data.music.phase == .track, glow: data.music.palette.glow))
                .padding(.leading, fill == .inset ? engine.grid.margin : 0)
                .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: fill == .none ? .center : .leading)
        case .musicControls:
            BoardPlayerWidget(config: config, data: data, size: size, compact: widget.slot.rowSpan == 1,
                              protectTitle: engine.canvas.width / engine.canvas.height < 2.6)
        case .musicLyrics:
            BoardLyricsWidget(config: config, data: data, size: size, compact: widget.slot.rowSpan == 1)
        case .costOverview:
            let vm = data.cost(config.periodOverride)
            BoardSpendTotal(vm: vm, showRing: config.showRing, size: size, style: data.costStyle)
                .environment(\.spendPeriod, vm.period)
        case .costDetail:
            let style = config.style ?? (data.costStyle == .ring ? .columns : data.costStyle == .rank ? .ranking : .trend)
            let vm = data.cost(config.periodOverride).only(config.spendSources)
            BoardSpendDetail(vm: vm, style: style, size: size)
                .environment(\.spendPeriod, vm.period)
        case .resetCountdown:
            BoardResetWidget(vm: data.quota(nil), size: size)
        case .systemStatus:
            BoardSystemWidget(config: config, live: data.live, size: size)
        case .weather:
            BoardWeatherWidget(live: data.live, now: data.now, size: size)
        case .monthCalendar:
            BoardCalendarWidget(now: data.now, size: size)
        case .focusTimer:
            BoardTimerWidget(id: widget.id, config: config, live: data.live, now: data.now, size: size)
        }
    }
}

/// 贴边封面在不同宽窄的屏上怎么放。
enum CoverFit: Equatable {
    case none, flush, crop, inset
    static func of(width: CGFloat, height: CGFloat, bleeds: Bool) -> Self {
        guard bleeds, height > 0 else { return .none }
        if width >= height { return .flush }
        return width >= height * 0.88 ? .crop : .inset
    }
}

private struct BoardStatusWidget: View {
    let config: WidgetConfig
    let role: BoardPageRole
    let data: BoardRenderData
    let horizontal: Bool
    let size: CGSize
    var room: CGFloat = 0

    /// 左栏型（窄、一行高，如带鱼屏左上 251×232）：按额度页、消费页原版左栏上半画。
    private var rail: Bool { !horizontal && size.width >= 220 && size.width < 320 && size.height >= 200 && size.height < 300 }

    var body: some View {
        if rail {
            // 放得下（可伸进下方空当）才用原版左栏画法，否则退回紧凑速览。
            ViewThatFits(in: .vertical) {
                railBody
                stackBody.frame(height: size.height)
            }
            .frame(width: size.width, height: size.height + room, alignment: .topLeading)
            .frame(width: size.width, height: size.height, alignment: .top)
        } else {
            stackBody
        }
    }

    /// 原版左栏 x=36、上 26；积木在 x=24、y=24，所以只再让 12、2。
    @ViewBuilder private var railBody: some View {
        let status = data.quota(nil)
        let cost = data.cost(nil)
        let spend = role == .cost
        // 消费页原版左栏写消费数据自己的「今天」；其他页和原版额度页一样用传进来的今天花费。
        let today = spend ? cost.today : data.todayCost ?? cost.today
        let title = config.customTitle.flatMap { $0.isEmpty ? nil : $0 }
            ?? (role == .quota ? "Usage" : spend ? "Spend" : L("今日速览", "Today"))
        let stale = status.stale.values.max()
        VStack(alignment: .leading, spacing: 0) {
            if config.showTitle {
                tx(title, T.Size.pageTitle).foregroundStyle(T.text).lineLimit(1).minimumScaleFactor(0.68).pageText()
            }
            if config.showUpdated {
                if let m = stale {
                    WarnLine(text: L("刷新失败", "Refresh failed")).pageText().padding(.top, 8)
                    tx(m < 0 ? L("更新时间未知", "Last update unknown") : L("已过期 " + TimeText.ago(m).replacingOccurrences(of: "前", with: ""), "Stale · " + TimeText.ago(m)), T.Size.meta, bold: false)
                        .foregroundStyle(T.text2).lineLimit(1).pageText().padding(.top, 2)
                } else if let m = status.updatedMinutes {
                    tx(L("更新于 ", "Updated ") + TimeText.ago(m), T.Size.meta, bold: false)
                        .foregroundStyle(T.text2).lineLimit(1).pageText().padding(.top, 8)
                }
            }
            if config.showFastWarn, stale == nil {
                let fast = status.cards.filter { $0.pace(now: data.now)?.fast == true }.count
                WarnRoom(text: fast > 0 ? L("\(fast) 项偏快", "\(fast) running fast") : nil, top: 10)
            }
            if config.showCostPeriodAndDelta {
                PeriodSwitch(active: cost.period, onSelect: data.setPeriod).pagePop().padding(.top, 10)
            }
            RailDivider()
            if config.showTodayCost, let today {
                if spend {
                    SpendToday(value: today)
                } else {
                    Button(action: data.showCost) {
                        HStack(alignment: .lastTextBaseline, spacing: 10) {
                            let label = tx(L("今天", "Today"), T.Size.railLabel, bold: false).foregroundStyle(T.text2), figure = Figure(Money.text(today), T.Size.railValue2, ink: .flat(T.text))
                            label.flowSpot(.todayLabel, .text(label))
                            RollFigure(figure: figure) { $0 }.flowSpot(.today, .figure(figure, .leading))
                            Image(systemName: "chevron.right").font(.system(size: 20, weight: .bold)).foregroundStyle(T.text3).pagePop()
                        }
                        .frame(height: 48, alignment: .leading)
                        .contentShape(Rectangle().inset(by: -12))
                    }
                    .buttonStyle(PressStyle())
                }
            } else if config.showTodayCost, cost.scanning {
                SpendCounting().frame(maxWidth: 204, alignment: .leading).frame(height: 48)
            }
            if config.showCostPeriodAndDelta, let change = cost.weekChange {
                tx(L("本周比上周", "vs last week"), T.Size.railLabel, bold: false).foregroundStyle(T.text2).pageText().padding(.top, 18)
                let pct = Int((change * 100).rounded())
                num((pct > 0 ? "+" : "") + "\(pct)%", T.Size.railValue2, weight: .heavy)
                    .foregroundStyle(pct > 0 ? T.warn : T.good).pageText()
            }
        }
        // 原版左栏上半比一格高（消费页约 300），按原版字号往下排，不压缩。
        .fixedSize(horizontal: false, vertical: true)
        .padding(.leading, Stage.railX - T.Board.inset).padding(.top, 2)
        .frame(width: size.width, alignment: .leading)
    }

    @ViewBuilder private var stackBody: some View {
        let status = data.quota(nil)
        let cost = data.cost(nil)
        let today = data.todayCost ?? cost.today
        let title = config.customTitle.flatMap { $0.isEmpty ? nil : $0 }
            ?? (role == .quota ? "Usage" : role == .cost ? "Spend" : L("今日速览", "Today"))
        let container = horizontal
            ? AnyLayout(HStackLayout(alignment: .center, spacing: T.Board.inset))
            : AnyLayout(VStackLayout(alignment: .leading, spacing: 8))
        container {
            if config.showTitle {
                tx(title, horizontal ? T.Size.pageTitle : min(T.Size.pageTitle, 36))
                    .foregroundStyle(T.text).lineLimit(1).minimumScaleFactor(0.68).pageText()
            }
            if horizontal { Spacer(minLength: 0) }
            if config.showUpdated {
                if !status.stale.isEmpty {
                    Label(L("刷新失败", "Refresh failed"), systemImage: "exclamationmark.triangle.fill")
                        .foregroundStyle(T.warn).font(.system(size: T.Size.meta)).lineLimit(1).pageText()
                } else if let m = status.updatedMinutes, horizontal || size.width > 210 {
                    tx(L("更新于 ", "Updated ") + TimeText.ago(m), T.Size.meta, bold: false)
                        .foregroundStyle(T.text2).lineLimit(1).minimumScaleFactor(0.85).pageText()
                }
            }
            if config.showFastWarn, status.stale.isEmpty {
                let fast = status.cards.filter { $0.pace(now: data.now)?.fast == true }.count
                if fast > 0 {
                    tx(L("\(fast) 项偏快", "\(fast) running fast"), T.Size.meta)
                        .foregroundStyle(T.warn).lineLimit(1).minimumScaleFactor(0.85).pageText()
                }
            }
            if config.showCostPeriodAndDelta {
                ViewThatFits(in: .horizontal) {
                    PeriodSwitch(active: cost.period, onSelect: data.setPeriod)
                    compactPeriodSwitch(cost.period)
                }
                .pagePop()
                .frame(maxWidth: horizontal ? nil : max(1, size.width - 2 * T.Board.compactInset), alignment: .leading)
                if let delta = cost.weekChange {
                    let percent = Int((delta * 100).rounded())
                    num((percent > 0 ? "+" : "") + "\(percent)%", T.Size.railLabel, weight: .bold)
                        .foregroundStyle(percent > 0 ? T.warn : T.text2).pagePop()
                        .accessibilityLabel(L("与前 7 天相比", "Compared with previous seven days"))
                }
            }
            if config.showTodayCost, let today {
                let scale = horizontal ? 1 : min(1, max(0.62, size.width / 235))
                Button(action: data.showCost) {
                    HStack(alignment: .firstTextBaseline, spacing: 6) {
                        let label = tx(L("今天", "Today"), T.Size.meta * scale, bold: false).foregroundStyle(T.text2), figure = Figure(money: today, T.Size.railValue * scale, ink: .flat(T.text))
                        label.lineLimit(1).minimumScaleFactor(0.75).flowSpot(.todayLabel, .text(label))
                        RollFigure(figure: figure) { $0.lineLimit(1).minimumScaleFactor(0.65) }.flowSpot(.today, .figure(figure, .leading))
                    }
                    .lineLimit(1)
                }
                .buttonStyle(PressStyle())
            } else if config.showTodayCost, cost.scanning {
                SpendCounting(scale: horizontal ? 1 : min(1, max(0.62, size.width / 235)))
            }
        }
        .padding(.horizontal, T.Board.compactInset)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .leading)
    }
    /// 单列速览仍用双选胶囊，避免原版周期按钮撑宽副屏小格。
    private func compactPeriodSwitch(_ active: CostPeriod) -> some View {
        HStack(spacing: 2) {
            ForEach(CostPeriod.allCases) { period in
                Button {
                    guard period != active else { return }
                    MotionGate.periodTapped(period)
                    data.setPeriod(period)
                } label: {
                    tx(period.title, T.Size.meta, bold: active == period)
                        .foregroundStyle(active == period ? T.text : T.text2)
                        .lineLimit(1).minimumScaleFactor(0.65)
                        .padding(.horizontal, 6).padding(.vertical, 5)
                        .frame(maxWidth: .infinity)
                        .background(Capsule().fill(active == period ? T.ink(0.14) : .clear))
                }
                .buttonStyle(PressStyle())
            }
        }
        .padding(3)
        .background(CapsulePanel())
    }

}

private struct BoardClockWidget: View {
    let config: WidgetConfig
    let now: Date
    let size: CGSize
    var underStatus = false

    var body: some View {
        let alignment: HorizontalAlignment = config.align == .center ? .center : config.align == .trailing ? .trailing : .leading
        let frame: Alignment = config.align == .center ? .center : config.align == .trailing ? .trailing : .leading
        let font = size.height < 250 ? T.Size.railClock : min(T.Size.idleClock, max(64, size.height * 0.32))
        let date = [config.showDate ? TimeText.monthDay(now) : nil, config.showWeekday ? TimeText.weekday(now) : nil].compactMap { $0 }
        if underStatus, size.width >= 220, size.width < 320, size.height >= 200, size.height < 300 {
            // 左栏型：和原版左栏底部一样，大时间 + 日期，贴底（原版下留 28、x=36）；左右按对齐设置。
            VStack(alignment: alignment, spacing: 0) {
                clockText(T.Size.railClock).lineLimit(1).flowSpot(.clock, .text(clockText(T.Size.railClock)))
                if !date.isEmpty {
                    let day = tx(date.count == 2 ? TimeText.date(now) : date[0], T.Size.meta, bold: false).foregroundStyle(T.text2)
                    day.lineLimit(1).flowSpot(.date, .text(day)).padding(.top, 2)
                }
            }
            .padding(.leading, config.align == .leading ? Stage.railX - T.Board.inset : 0).padding(.bottom, 4)
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: Alignment(horizontal: alignment, vertical: .bottom))
        } else {
            stack(date: date, alignment: alignment, frame: frame, font: font)
        }
    }

    private func clockText(_ size: CGFloat) -> Text { num(TimeText.clock(now), size, weight: .heavy).foregroundStyle(T.text) }

    private func stack(date: [String], alignment: HorizontalAlignment, frame: Alignment, font: CGFloat) -> some View {
        VStack(alignment: alignment, spacing: 6) {
            clockText(font).lineLimit(1).minimumScaleFactor(0.52).flowSpot(.clock, .text(clockText(font)))
            if !date.isEmpty {
                let day = tx(date.joined(separator: "  "), T.Size.meta, bold: false).foregroundStyle(T.text2)
                day.lineLimit(1).minimumScaleFactor(0.85).flowSpot(.date, .text(day))
            }
        }
        .padding(.horizontal, T.Board.compactInset)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: frame)
    }
}

private struct BoardPlayerWidget: View {
    let config: WidgetConfig
    let data: BoardRenderData
    let size: CGSize
    let compact: Bool
    let protectTitle: Bool

    /// 2 行高、够大时照原版音乐页中间一列画（原版 640×444，上 44、下 40）。
    private var classic: Bool { !compact && data.music.phase == .track && size.width >= 560 && size.height >= 444 }

    var body: some View {
        if classic {
            MusicInfoColumn(vm: data.music, actions: data.actions, showTranslation: data.translate,
                            showClock: config.showClock, showAlbum: config.showAlbum,
                            showTranslationToggle: config.showTranslationToggle,
                            stage: data.stage, deck: data.deck,
                            titleHeadroom: titleHeadroom(spacing: 16))
                .padding(.top, 20).padding(.bottom, 16).padding(.leading, 26)
                .frame(maxWidth: 666, maxHeight: .infinity, alignment: .topLeading)
                .frame(maxWidth: .infinity, alignment: .leading)
        } else {
            compactBody
        }
    }

    private var compactBody: some View {
        MusicTransport(vm: data.music, stage: data.stage, deck: data.deck, actions: data.actions) { send in
            playerColumn(send: send)
        }
    }

    private func playerColumn(send: @escaping (Controls.Command) -> Void) -> some View {
        let vm = data.music
        let active = vm.phase == .track
        let inset = T.Board.compactInset
        let spacing = compact ? 5 : T.Board.spacing
        return VStack(alignment: .leading, spacing: spacing) {
            if config.showClock {
                if compact && size.height < 185 {
                    HStack(alignment: .firstTextBaseline, spacing: 8) {
                        let clock = num(TimeText.clock(data.now), T.Size.meta, weight: .heavy).foregroundStyle(T.text), date = tx(TimeText.date(data.now), T.Size.meta, bold: false).foregroundStyle(T.textOnCover)
                        clock.flowText().smallClock(\.clock).flowSpot(.clock, .text(clock))
                        date.flowText(dx: 80).smallClock(\.date).flowSpot(.date, .text(date))
                    }
                    .modifier(HiddenWhileShrinking())
                    .lineLimit(1).minimumScaleFactor(0.75)
                } else {
                    ClockLabel(now: data.now)
                }
            }
            if active {
                FlowTitles(vm: vm, faces: data.stage?.textFaces ?? [], rise: 10) { vm in VStack(alignment: .leading, spacing: compact ? 5 : T.Board.spacing) {
                tx(vm.title, compact ? (size.height < 185 && config.showClock ? 34 : 40) : min(T.Size.trackTitle, size.width * 0.15), cjkTracking: -1)
                    .foregroundStyle(T.text).lineLimit(1).minimumScaleFactor(0.6)
                    .songTitle(vm.identity, headroom: titleHeadroom(spacing: spacing))
                    .accessibilityAddTraits(.isHeader)
                HStack(spacing: 10) {
                    tx(vm.artist, compact ? T.Size.meta : T.Size.trackArtist, bold: false)
                        .foregroundStyle(T.textOnCover).lineLimit(1).minimumScaleFactor(0.8).flowText()
                    if compact && config.showAlbum && !vm.album.isEmpty {
                        tx("·  " + vm.album, T.Size.meta, bold: false).foregroundStyle(T.textOnCover).lineLimit(1).flowText(dx: 120)
                    }
                }
                if !compact && config.showAlbum && !vm.album.isEmpty {
                    tx(vm.album, T.Size.album, bold: false).foregroundStyle(T.textOnCover).lineLimit(1).flowText()
                }
                } }
            } else {
                tx(L("未在播放", "Nothing playing"), T.Size.name).foregroundStyle(T.text2).pageText()
            }
            if !compact { Spacer(minLength: 4) }
            if active && (!compact || size.height >= 185) { ProgressBar(vm: vm, height: compact ? 5 : 8, from: data.stage?.from) }
            transport(active, send: send)
        }
        .padding(.horizontal, inset)
        .padding(.vertical, compact ? 3 : inset)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .leading)
    }

    private func titleHeadroom(spacing: CGFloat) -> CGFloat? {
        protectTitle && config.showClock ? max(0, spacing - 4) : nil
    }

    private func transport(_ active: Bool, send: @escaping (Controls.Command) -> Void) -> some View {
        let vm = data.music
        let side: CGFloat = compact ? min(size.height < 185 ? 46 : 60, size.height * 0.42) : min(88, (size.width - 56) / 4)
        let hasTranslation = vm.lyrics.contains { $0.translation != nil }
        return HStack(spacing: 4) {
            if config.showTranslationToggle && hasTranslation {
                IconButton(symbol: "text.quote", size: side, icon: side * 0.38, enabled: active,
                           tint: data.translate ? T.onBackground(vm.palette.progressStart) : nil, action: data.actions.toggleLyrics).flowPop()
                    .accessibilityLabel(L("切换歌词翻译", "Toggle lyric translation"))
            }
            Spacer(minLength: 0)
            IconButton(symbol: "backward.fill", size: side, icon: side * 0.38, enabled: active, action: { send(.previous) }).flowPop()
                .accessibilityLabel(L("上一首", "Previous track"))
            PlayButton(size: side, playing: vm.playing, accent: vm.palette.glow, enabled: active, action: { send(.playPause) }).flowPop()
                .accessibilityLabel(vm.playing ? L("暂停", "Pause") : L("播放", "Play"))
            IconButton(symbol: "forward.fill", size: side, icon: side * 0.38, enabled: active, action: { send(.next) }).flowPop()
                .accessibilityLabel(L("下一首", "Next track"))
            Spacer(minLength: 0)
        }
    }
}

private struct BoardLyricsWidget: View {
    @Environment(\.motion) private var motion
    @Environment(\.pageFlow) private var page
    /// 翻页途中碰上换句就直接换：整页每帧都在重算，行的位置滚不起来，旧句会跳到上面去。
    private var rolls: Bool { motion == .full && !page.staged }
    let config: WidgetConfig
    let data: BoardRenderData
    let size: CGSize
    let compact: Bool

    var body: some View {
        let vm = data.music
        let classic = !compact && size.width >= 560 && size.height >= 478
        Group {
            if vm.phase != .track {
                tx(L("播放音乐后显示歌词", "Lyrics appear when music plays"), T.Size.meta, bold: false)
                    .foregroundStyle(T.text2).lineLimit(1).minimumScaleFactor(0.7).pageText()
            } else {
                FlowRight(faces: data.stage?.textFaces ?? [SongFace(id: 0, vm: vm)],
                          beat: config.displayMode == .spectrum || (config.displayMode == .followGlobal && data.useBeat)) { vm, content in
                    switch content {
                    case .waiting:
                        Color.clear
                    case .beat where config.displayMode == .lyrics:
                        tx(L("没有歌词", "No lyrics"), T.Size.meta, bold: false).foregroundStyle(T.text2).flowText()
                    case .beat:
                        let bars = min(44, max(9, Int(size.width / 18)))
                        let height = min(220, size.height * 0.65)
                        Group {
                            if let spectrum = data.spectrum { LiveBeat(vm: vm, spectrum: spectrum, height: height, bars: bars) }
                            else { MiddleBeat(vm: vm, height: height, bars: bars) }
                        }
                        .flowGrow()
                    case .lyrics where classic:
                        // 2 行高、够大时照原版五行大字歌词：最宽 960，右边留 16（带鱼屏正好落在原版 x1304）。
                        MusicLyricColumn(vm: vm, showTranslation: config.showTranslation ?? data.translate)
                            .frame(width: min(960, size.width - T.Board.inset - 16), alignment: .leading)
                            .padding(.trailing, 16 - T.Board.inset)
                            .frame(maxWidth: .infinity, alignment: .trailing)
                    case .lyrics:
                        lyrics(vm)
                    }
                }
            }
        }
        .padding(.horizontal, T.Board.inset)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .leading)
        .opacity(vm.phase == .track && !vm.playing ? 0.65 : 1)
    }

    private func lyrics(_ vm: MusicVM) -> some View {
        let current = vm.currentLine ?? 0
        let offsets = compact ? [0, 1] : [-2, -1, 0, 1, 2]
        let showsTranslation = config.showTranslation ?? data.translate
        let lead = min(T.Size.lyricCurrent, size.height * (compact ? 0.26 : 0.16))
        let other = min(T.Size.lyricOther, max(T.Size.meta, size.height * 0.105))
        let gap = min(14, size.height * 0.03)
        return VStack(alignment: .leading, spacing: gap) {
            // 用歌词序号当身份：换句时每行往上挪一格，唱过的一边上移一边很快淡掉；新的一句从下面一格跟着升上来，不在原处等，免得和还没挪走的那句叠在一起。
            ForEach(offsets.map { current + $0 }, id: \.self) { index in
                let offset = index - current
                let line = vm.lyrics.indices.contains(index) ? vm.lyrics[index] : nil
                // 要用真容器：字自己带着「不过渡」，直接套 Group 会把下面的进出场盖掉，新旧两句就瞬间叠在一起。
                VStack(alignment: .leading, spacing: gap) {
                    tx(line?.text ?? " ", offset == 0 ? lead : other, bold: offset == 0, cjkTracking: -1)
                        .foregroundStyle(T.text.opacity(offset == 0 ? 1 : abs(offset) == 1 ? 0.60 : 0.38))
                        .lineLimit(1).minimumScaleFactor(0.58).flowText(nudge: offset == 0 ? 48 : 32, dy: CGFloat(offset) * lead)
                    if offset == 0, showsTranslation, let translation = line?.translation {
                        tx(translation, T.Size.meta, bold: false).foregroundStyle(T.textOnCover)
                            .lineLimit(1).minimumScaleFactor(0.8).flowText()
                    }
                }
                .transition(rolls ? .asymmetric(
                    insertion: .offset(y: lead).combined(with: .opacity.animation(Motion.title.lag(compact ? 0.24 : 0.12))),
                    removal: .offset(y: -lead).combined(with: .opacity.animation(Motion.leave.speed(1.6)))) : .identity)
            }
        }
        // 只有两行时，下一句要穿过唱完那句的位置：等它淡掉再升，不叠字。
        .animation(rolls ? Motion.lyric.lag(compact ? 0.1 : 0) : nil, value: current)
    }
}

/// 积木的底板。只有音乐积木的页翻去额度、消费时，底板跟着整页的圆一起收；和混搭页互翻时也由外层合成一张画。
private struct BoardCard: View {
    let index: Int, own: Bool
    @Environment(\.pageFlow) private var flow
    var body: some View {
        if own, !flow.split { Panel().transition(.identity) } else { Panel().flowSpot(.panel(index), .panel(32)).transition(.identity) }
    }
}

/// 带底板的音乐积木没有封面颜色可跟：开始播放时整块从屏幕下沿升上来，停止时原路下去。
private struct CardRise: ViewModifier {
    let on: Bool, drop: CGFloat
    @Environment(\.songFlow) private var flow
    func body(content: Content) -> some View { content.offset(y: on && flow.scene < 1 ? drop * (1 - flow.coverPush) : 0) }
}

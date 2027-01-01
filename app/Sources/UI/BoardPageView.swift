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

/// 速览和时钟挨在一起、拼起来正好是个长方形，又都没有单独的底板和标题：合成一张时间卡。
struct TimeMerge {
    let status: BoardWidget, clock: BoardWidget
    let slot: GridSlot
    let rect: CGRect

    /// 只看格子。
    static func pair(_ page: BoardPage) -> (status: BoardWidget, clock: BoardWidget, slot: GridSlot)? {
        for s in page.widgets where s.kind == .statusOverview && s.surface == .transparent && (s.config.customTitle ?? "").isEmpty {
            for c in page.widgets where c.kind == .clock && c.surface == .transparent && c.config.align == .leading {
                let a = s.slot, b = c.slot, x = min(a.col, b.col), y = min(a.row, b.row)
                let hull = GridSlot(col: x, row: y, colSpan: max(a.col + a.colSpan, b.col + b.colSpan) - x, rowSpan: max(a.row + a.rowSpan, b.row + b.rowSpan) - y)
                if hull.colSpan * hull.rowSpan == a.colSpan * a.rowSpan + b.colSpan * b.rowSpan { return (s, c, hull) }
            }
        }
        return nil
    }
    init?(_ page: BoardPage, _ engine: MagneticGridEngine) {
        guard let (s, c, hull) = Self.pair(page) else { return nil }
        let r = engine.fitted(page).frame(hull)
        // 太小的一条排不下时间、今天两样，还按两块各画各的。
        guard r.width >= 300, r.height >= 140 else { return nil }
        status = s; clock = c; slot = hull; rect = r
    }
    /// 工作台里点哪块：时间卡上时间在上（在左），今天和提示在下（在右）。
    func part(_ widget: BoardWidget) -> CGRect? {
        guard widget.id == status.id || widget.id == clock.id else { return nil }
        let first = widget.id == clock.id
        switch TimeCard.shape(rect.size) {
        case .tall, .double:
            let h = (rect.height * (TimeCard.shape(rect.size) == .tall ? 0.4 : 0.5)).rounded()
            return first ? CGRect(x: rect.minX, y: rect.minY, width: rect.width, height: h) : CGRect(x: rect.minX, y: rect.minY + h, width: rect.width, height: rect.height - h)
        case .strip, .blocks:
            let w = (rect.width * 0.38).rounded()
            return first ? CGRect(x: rect.minX, y: rect.minY, width: w, height: rect.height) : CGRect(x: rect.minX + w, y: rect.minY, width: rect.width - w, height: rect.height)
        }
    }
}
extension BoardPage {
    /// 最左两列是一整张时间卡（官方的额度、消费页改成网格以后）。
    var hasTimeRail: Bool { TimeMerge.pair(self)?.slot == GridSlot(col: 0, row: 0, colSpan: 2, rowSpan: 2) }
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
    /// 只有录动效时给（`scripts/motion-reel`，金额正在滚）；App 和固定图不填，「今天」一律从 `cost` 算。
    var todayCost: Double?
    var showCost: () -> Void = {}
    var setPeriod: (CostPeriod) -> Void = { _ in }
    var login: (String) -> Void = { _ in }
    /// 真上屏时为真：电脑状态、天气、计时读真数据；工作台、积木盒和固定图画示例。
    var live = false
    var act: (NoticeAction) -> Void = { _ in }
}

/// 整页都没数据时，数据积木那一整片换成一段话；速览和时钟照旧。
struct BoardNotice {
    let slot: GridSlot
    let spec: NoticeSpec
}

extension BoardPage {
    /// 官方额度页、消费页跟着这台电脑的情况变：没装的工具不占格，剩下的补满；整页没数据就留出一片放提示。
    /// 自己改过的页不动格子，提示写在各自的积木里。
    func settled(data: BoardRenderData, canvas: CGSize) -> (page: BoardPage, notice: BoardNotice?) {
        guard role == .quota || role == .cost else { return (self, nil) }
        let profile = BoardCanvas(screen: canvas).profile
        guard BoardLayout.official(.auto, profile: profile).pages.first(where: { $0.role == role })?.widgets == widgets else { return (self, nil) }
        var page = self
        let kinds: [WidgetKind] = role == .quota ? [.quotaProvider] : [.costOverview, .costDetail]
        let cells = widgets.filter { kinds.contains($0.kind) }.map(\.slot)
        guard let left = cells.map(\.col).min(), let top = cells.map(\.row).min(),
              let right = cells.map({ $0.col + $0.colSpan }).max(), let bottom = cells.map({ $0.row + $0.rowSpan }).max() else { return (self, nil) }
        let area = GridSlot(col: left, row: top, colSpan: right - left, rowSpan: bottom - top)
        func replaced(_ spec: NoticeSpec) -> (BoardPage, BoardNotice?) {
            page.widgets.removeAll { kinds.contains($0.kind) }
            return (page, BoardNotice(slot: area, spec: spec))
        }
        if role == .cost { return data.cost(nil).notice.map(replaced) ?? (self, nil) }
        let vm = data.quota(nil)
        if let spec = vm.notice { return replaced(spec) }
        let keep = widgets.filter { $0.kind == .quotaProvider && !vm.missing.contains($0.config.provider) }
        guard keep.count < cells.count, !keep.isEmpty else { return (self, nil) }
        page.widgets = widgets.filter { $0.kind != .quotaProvider } + zip(keep, area.split(keep.count)).map { old, slot in
            var widget = old; widget.slot = slot; return widget
        }
        return (page, nil)
    }
}

extension GridSlot {
    /// 一片格子平分给几张卡：横着排，窄屏的最后一张吃掉多出来的格子。
    func split(_ n: Int) -> [GridSlot] {
        guard n > 1 else { return [self] }
        let each = colSpan / n
        guard each > 0 else { return Array(repeating: self, count: n) }
        return (0..<n).map { i in
            GridSlot(col: col + i * each, row: row, colSpan: i == n - 1 ? colSpan - i * each : each, rowSpan: rowSpan)
        }
    }
}

struct GridBoardView: View {
    /// 工作台拖动时整页拆成几层分别画：只画背景，或只画一块积木（底透明）。
    /// `split`：手里正搬着速览或时钟，时间卡拆回两块各画各的。
    enum Layer: Equatable { case all, background, widget(String, split: Bool = false) }
    private func draws(_ id: String) -> Bool { if case .widget(let only, _) = layer { only == id } else { layer == .all } }
    private var merged: TimeMerge? { if case .widget(_, true) = layer { nil } else { TimeMerge(page, engine) } }

    let page: BoardPage
    let engine: MagneticGridEngine
    let data: BoardRenderData
    var notice: BoardNotice?
    var layer = Layer.all
    @Environment(\.pageFlow) private var flow

    init(page: BoardPage, engine: MagneticGridEngine, data: BoardRenderData, notice: BoardNotice? = nil, layer: Layer = .all) {
        self.notice = notice; self.page = page; self.engine = engine.fitted(page); self.data = data; self.layer = layer
    }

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
                if layer != .background, flow.layer != .ground { widgets; whole }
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

    @ViewBuilder private var whole: some View {
        if let notice, layer == .all {
            let rect = engine.frame(notice.slot)
            Notice(spec: notice.spec, act: data.act)
            .padding(.horizontal, 24)
            .frame(width: rect.width, height: rect.height).position(x: rect.midX, y: rect.midY)
        }
    }

    private var widgets: some View {
        let time = merged
        return ForEach(page.widgets.filter { draws($0.id) }) { widget in
            if widget.id != time?.clock.id {
                let own = engine.widgetFrame(widget, cover: data.coverStyle), index = page.widgets.firstIndex { $0.id == widget.id } ?? 0
                let rect = widget.id == time?.status.id ? time!.rect : own
                Group { if let time, widget.id == time.status.id { timeCard(time) } else { block(widget, in: rect) } }
                    .frame(width: rect.width, height: rect.height)
                    .background {
                        if widget.surface == .card {
                            BoardCard(index: index, own: page.role == .music)
                        }
                    }
                    .modifier(HeldBlock(index: index, rect: CGRect(origin: own.origin, size: rect.size), frame: engine.frame))
                    .flowOrigin(rect.minX + T.Board.inset, rect.midY)
                    .modifier(CardRise(on: widget.surface == .card && widget.kind.isMusic, drop: engine.canvas.height - rect.minY + 40))
                    .position(x: rect.midX, y: rect.midY)
            }
        }
    }

    /// 合成的时间卡上写什么。
    func timeInfo(_ time: TimeMerge) -> TimeCardInfo {
        let config = time.status.config, limits = data.quota(nil), cost = data.cost(nil), spend = page.role == .cost
        var info = spend ? TimeCardInfo.spend(cost) : .usage(limits, spend: cost, today: data.todayCost)
        info.now = data.now
        let day = time.clock.config
        info.date = day.showDate && day.showWeekday ? TimeText.date(data.now) : day.showDate ? TimeText.monthDay(data.now) : day.showWeekday ? TimeText.weekday(data.now) : nil
        info.note = config.showCostPeriodAndDelta ? TimeCardInfo.note(cost) : TimeCardInfo.note(limits, fast: config.showFastWarn, updated: config.showUpdated)
        if !config.showTodayCost { info.wantsToday = false; info.login = nil }
        return info
    }

    private func timeCard(_ time: TimeMerge) -> some View {
        let config = time.status.config, spend = page.role == .cost
        return TimeCard(info: timeInfo(time), size: time.rect.size, period: config.showCostPeriodAndDelta && !periodUnderTotal ? data.cost(nil).period : nil, onPeriod: data.setPeriod,
                        onToday: spend ? nil : data.showCost, onLogin: data.login, underBar: time.rect.minY < 60)
    }

    /// 时间卡竖着放时，周期切换归总额那张卡。
    private var periodUnderTotal: Bool {
        guard notice == nil, let time = merged, time.status.config.showCostPeriodAndDelta, TimeCard.shape(time.rect.size) == .tall,
              let total = page.widgets.first(where: { $0.kind == .costOverview }), total.config.periodOverride == nil else { return false }
        return BoardSpendTotal.large(engine.frame(total.slot).size)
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
            BoardStatusWidget(config: config, data: data, horizontal: widget.slot.colSpan >= 3 && widget.slot.rowSpan == 1, size: size)
        case .clock:
            BoardClockWidget(config: config, now: data.now, size: size)
        case .quotaProvider:
            BoardQuotaWidget(vm: data.quota(config), config: config, size: size, act: data.act)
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
            BoardSpendTotal(vm: vm, showRing: config.showRing, size: size, style: data.costStyle, onPeriod: periodUnderTotal ? data.setPeriod : nil, act: data.act)
                .environment(\.spendPeriod, vm.period)
        case .costDetail:
            let style = config.style ?? (data.costStyle == .ring ? .columns : data.costStyle == .rank ? .ranking : .trend)
            let vm = data.cost(config.periodOverride).only(config.spendSources)
            BoardSpendDetail(vm: vm, style: style, size: size, act: data.act)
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

/// 没和时钟拼成时间卡的速览：拖动途中、放得不挨着，或自己起了标题时用。
struct BoardStatusWidget: View {
    let config: WidgetConfig
    let data: BoardRenderData
    let horizontal: Bool
    let size: CGSize

    var body: some View {
        let status = data.quota(nil)
        let cost = data.cost(nil), today = data.todayCost ?? cost.today
        let title = config.customTitle.flatMap { $0.isEmpty ? nil : $0 }
        let container = horizontal
            ? AnyLayout(HStackLayout(alignment: .center, spacing: T.Board.inset))
            : AnyLayout(VStackLayout(alignment: .leading, spacing: 8))
        return container {
            if config.showTitle, let title {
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
            if config.showTodayCost, today != nil || cost.scanning {
                let scale = horizontal ? 1 : min(1, max(0.62, size.width / 235))
                Button(action: data.showCost) {
                    HStack(alignment: .firstTextBaseline, spacing: 6) {
                        let label = tx(L("今天", "Today"), T.Size.meta * scale, bold: false).foregroundStyle(T.text2)
                        label.lineLimit(1).minimumScaleFactor(0.75).flowSpot(.todayLabel, .text(label))
                        if let today {
                            let figure = SpendFigure.make(today, T.Size.railValue * scale, ink: .flat(T.text))
                            RollFigure(figure: figure) { $0.lineLimit(1).minimumScaleFactor(0.65) }.flowSpot(.today, .figure(figure, .leading))
                        } else {
                            let text = tx(Copy.p0_t, T.Size.meta * scale).foregroundStyle(T.text)
                            text.lineLimit(1).minimumScaleFactor(0.75).flowSpot(.today, .text(text))
                        }
                    }
                    .lineLimit(1)
                }
                .buttonStyle(PressStyle())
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

    var body: some View {
        let alignment: HorizontalAlignment = config.align == .center ? .center : config.align == .trailing ? .trailing : .leading
        let frame: Alignment = config.align == .center ? .center : config.align == .trailing ? .trailing : .leading
        let font = size.height < 250 ? T.Size.railClock : min(T.Size.idleClock, max(64, size.height * 0.32))
        let date = [config.showDate ? TimeText.monthDay(now) : nil, config.showWeekday ? TimeText.weekday(now) : nil].compactMap { $0 }
        stack(date: date, alignment: alignment, frame: frame, font: font)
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

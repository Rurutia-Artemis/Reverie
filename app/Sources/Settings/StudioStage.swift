import SwiftUI

struct StudioStage: View {
    let page: BoardPage
    let canvas: BoardCanvas
    let grid: MagneticGrid
    let settings: SettingsStore
    let quota: QuotaStore
    let selected: String?
    let select: (String) -> Void
    let move: (BoardWidget, GridSlot) -> Void
    let resize: (BoardWidget, StudioDraftModel.Axis, Bool, Int) -> Void
    let add: (GridSlot?) -> Void
    /// 积木盒当前要放进去的空格，画面上一直亮着。
    var target: GridSlot? = nil
    /// 正从积木盒往画面里拖：`landing` 是松手会放下的位置。
    var bringingIn = false
    var landing: GridSlot? = nil
    @Environment(\.settingsTheme) private var theme
    @Environment(\.displayScale) private var displayScale
    @GestureState private var previewSlots: [GridSlot] = []
    @SwiftUI.State private var draggedWidget: String?
    @SwiftUI.State private var moving: Moving?
    @GestureState private var holding = false
    @Environment(\.accessibilityReduceMotion) private var noMotion
    @SwiftUI.State private var hoveredCell: GridSlot?
    @SwiftUI.State private var hoveredWidget: String?

    /// 正在搬的积木：跟着指针走多远、松手会落在哪、谁要让位。
    private struct Moving: Equatable {
        let id: String
        var translation: CGSize = .zero
        var drop: MagneticGrid.Drop?
        var settling = false

        var slot: GridSlot? {
            switch drop {
            case .place(let slot)?: slot
            case .swap(_, let mine, _)?: mine
            case nil: nil
            }
        }
        /// 要和它对调的那块，和那块的新位置。
        var partner: (id: String, slot: GridSlot)? {
            if case .swap(let id, _, let theirs)? = drop { (id, theirs) } else { nil }
        }
    }

    private var engine: MagneticGridEngine { MagneticGridEngine(grid: grid, canvas: canvas.size).fitted(page) }

    var body: some View {
        GeometryReader { proxy in
            let zoom = max(0.01, min(proxy.size.width / canvas.size.width, proxy.size.height / canvas.size.height))
            let w = canvas.size.width * zoom
            let h = canvas.size.height * zoom
            ZStack(alignment: .topLeading) {
                Group {
                    if let moving { layers(moving, display: CGSize(width: w, height: h), zoom: zoom) }
                    else { image(page, layer: .all, display: CGSize(width: w, height: h)) }
                }
                .allowsHitTesting(false).accessibilityHidden(true)
                .clipShape(RoundedRectangle(cornerRadius: 10, style: .continuous))
                guides(zoom)
                ForEach(page.widgets) { widget in
                    if let drawn = drawnFrame(widget) { hotspot(widget, drawn: drawn, zoom: zoom) }
                }
                if draggedWidget != nil || landing != nil {
                    ForEach(Array((landing.map { [$0] } ?? previewSlots).enumerated()), id: \.offset) { _, slot in
                        let box = scaled(engine.frame(slot), zoom)
                        RoundedRectangle(cornerRadius: 8).fill(theme.accent.opacity(0.20))
                            .overlay(RoundedRectangle(cornerRadius: 8).strokeBorder(theme.accent, lineWidth: 2))
                            .frame(width: box.width, height: box.height)
                            .position(x: box.midX, y: box.midY)
                            .allowsHitTesting(false)
                    }
                }
            }
            .frame(width: w, height: h)
            .background {
                GeometryReader { box in
                    Color.clear.preference(key: StudioCanvasFrame.self, value: box.frame(in: .global))
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
        .onChange(of: holding) { _, down in
            // 拖到一半被系统打断（没有走到松手）：放回原位。
            guard !down else { return }
            DispatchQueue.main.async { if let moving, !moving.settling { settle(moving, to: .zero) {} } }
        }
    }

    private func image(_ page: BoardPage, layer: GridBoardView.Layer, display: CGSize) -> some View {
        StudioPreviewImage(
            appearance: previewPalette, page: page, layer: layer, grid: grid, source: canvas.size,
            display: display, scale: displayScale,
            settingsKey: settings.renderKey, settings: previewOptions,
            picture: { if layer == .all { picture } else {
                GridBoardView(page: page, engine: engine, data: Self.renderData(settings, quota, music: page.hasMusic), layer: layer)
            } }
        )
        .equatable()
    }

    /// 搬积木时整页拆开画：背景、别的积木、落点、手里这块。每层都是真画面缩出来的图，指针移动只挪图，不重新缩绘。
    private func layers(_ moving: Moving, display: CGSize, zoom: CGFloat) -> some View {
        var flat = page
        flat.trackMode = .grid
        let others = flat.widgets.filter { $0.id != moving.id }
        return ZStack(alignment: .topLeading) {
            image(flat, layer: .background, display: display)
            ForEach(others) { widget in
                let shift = moving.partner?.id == widget.id ? offset(of: widget, to: moving.partner?.slot, zoom: zoom) : .zero
                image(flat, layer: .widget(widget.id, split: TimeMerge.pair(flat).map { $0.status.id == moving.id || $0.clock.id == moving.id } ?? false), display: display)
                    .offset(shift)
                    .animation(noMotion ? nil : Motion.snap, value: shift)
            }
            if let slot = moving.slot {
                let box = scaled(engine.frame(slot), zoom)
                RoundedRectangle(cornerRadius: 8).fill(theme.accent.opacity(0.18))
                    .overlay(RoundedRectangle(cornerRadius: 8).strokeBorder(theme.accent.opacity(0.8), lineWidth: 1.5))
                    .frame(width: box.width, height: box.height)
                    .position(x: box.midX, y: box.midY)
                    .animation(noMotion ? nil : Motion.snap, value: slot)
                    .opacity(moving.settling ? 0 : 1)
            }
            if let widget = flat.widgets.first(where: { $0.id == moving.id }) {
                let box = scaled(engine.widgetFrame(widget, cover: settings.coverStyle), zoom)
                image(flat, layer: .widget(widget.id, split: TimeMerge.pair(flat).map { $0.status.id == moving.id || $0.clock.id == moving.id } ?? false), display: display)
                    .scaleEffect(moving.settling || noMotion ? 1 : 1.025,
                                 anchor: UnitPoint(x: box.midX / display.width, y: box.midY / display.height))
                    .shadow(color: .black.opacity(moving.settling ? 0 : 0.35), radius: 10, y: 6)
                    .offset(moving.translation)
            }
        }
        .frame(width: display.width, height: display.height)
    }

    /// 从积木现在的格子到另一个格子，画面上要挪多远。
    private func offset(of widget: BoardWidget, to slot: GridSlot?, zoom: CGFloat) -> CGSize {
        guard let slot else { return .zero }
        let a = engine.frame(widget.slot), b = engine.frame(slot)
        return CGSize(width: (b.minX - a.minX) * zoom, height: (b.minY - a.minY) * zoom)
    }

    /// 松手：滑到落点（或滑回原位），到位后再真正改版式。
    private func settle(_ state: Moving, to end: CGSize, then finish: @escaping () -> Void) {
        let done = { moving = nil; draggedWidget = nil; finish() }
        guard !noMotion else { done(); return }
        moving?.settling = true
        withAnimation(Motion.snap) { moving?.translation = end } completion: { done() }
    }

    private var previewPalette: Palette { Self.palette(settings, music: page.hasMusic) }
    private var previewOptions: StudioPreviewOptions { Self.options(settings, quota) }

    static func palette(_ settings: SettingsStore, music: Bool) -> Palette {
        let base = settings.backdrop.resolved(systemIsDark: settings.systemIsDark)
        return StudioPreviewAppearance.palette(basedOn: music ? base.forMusic : base)
    }

    static func options(_ settings: SettingsStore, _ quota: QuotaStore) -> StudioPreviewOptions {
        StudioPreviewOptions(cover: settings.coverStyle, showsBeat: settings.musicRight == .visualizer,
                             translates: settings.lyricsTranslation, quotaUsed: settings.quotaShowUsed,
                             quotaSelected: settings.quotaSelected, quotaTitles: settings.quotaTitles,
                             knownItems: quota.snapshot?.items ?? [], costPeriod: settings.costPeriod,
                             costStyle: settings.costStyle, timeCardFrame: settings.timeCardFrame, plans: planBadges(settings, quota))
    }

    /// 网格画法用的示例数据；工作台和积木盒缩略图共用。
    @MainActor static func renderData(_ settings: SettingsStore, _ quota: QuotaStore, music: Bool) -> BoardRenderData {
        BoardRenderData(
            now: Fixtures.now, music: music ? Self.music : MusicVM(),
            useBeat: settings.musicRight == .visualizer, translate: settings.lyricsTranslation,
            quota: { StudioQuotaPreview.make(config: $0, selected: settings.quotaSelected, titles: settings.quotaTitles,
                                             known: quota.snapshot?.items ?? [], showUsed: settings.quotaShowUsed,
                                             plans: planBadges(settings, quota)) },
            cost: { Fixtures.cost(month: ($0 ?? settings.costPeriod) == .month) },
            costStyle: settings.costStyle, coverStyle: settings.coverStyle)
    }

    @ViewBuilder private var picture: some View {
        if page.rendersClassic(on: canvas) {
            switch page.role {
            case .music:
                MusicPage(vm: Self.music, actions: MusicActions(), onSelectPage: { _ in },
                          showTranslation: settings.lyricsTranslation, coverStyle: settings.coverStyle,
                          showBeat: settings.musicRight == .visualizer)
            case .quota:
                QuotaPage(vm: sampleQuota(nil), onSelectPage: { _ in }, spend: Fixtures.cost())
            case .cost:
                CostPage(vm: Fixtures.cost(month: settings.costPeriod == .month), style: settings.costStyle, onSelectPage: { _ in })
            case .mixed:
                EmptyView()
            }
        } else {
            GridBoardView(page: page, engine: engine, data: Self.renderData(settings, quota, music: page.hasMusic))
        }
    }

    @MainActor private static let music = Fixtures.music(.musicTranslation)

    private func sampleQuota(_ config: WidgetConfig?) -> QuotaVM {
        StudioQuotaPreview.make(config: config, selected: settings.quotaSelected, titles: settings.quotaTitles,
                                known: quota.snapshot?.items ?? [], showUsed: settings.quotaShowUsed,
                                plans: Self.planBadges(settings, quota))
    }

    /// 平时不画格子；拖动时淡淡显示吸附格，空位鼠标移上去出现「＋」，点了把积木盒的落点设在这里。
    private func guides(_ zoom: CGFloat) -> some View {
        ForEach(0..<grid.rows * grid.columns, id: \.self) { index in
            let slot = GridSlot(col: index % grid.columns, row: index / grid.columns, colSpan: 1, rowSpan: 1)
            let frame = scaled(engine.frame(slot), zoom)
            let vacant = grid.canPlace(slot, in: page.widgets)
            let lit = draggedWidget == nil && !bringingIn && vacant && (hoveredCell == slot || target == slot)
            Button { add(slot) } label: {
                ZStack {
                    if draggedWidget != nil || bringingIn {
                        RoundedRectangle(cornerRadius: 4)
                            .strokeBorder(theme.text.opacity(theme.dark ? 0.18 : 0.16), style: StrokeStyle(lineWidth: 0.8, dash: [3, 4]))
                    } else if lit {
                        RoundedRectangle(cornerRadius: 6).fill(theme.accent.opacity(0.12))
                            .overlay(RoundedRectangle(cornerRadius: 6).strokeBorder(theme.accent.opacity(0.7), style: StrokeStyle(lineWidth: 1.2, dash: [4, 3])))
                        Image(systemName: "plus").font(.system(size: 13, weight: .bold)).foregroundStyle(theme.accent)
                    }
                }
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .frame(width: frame.width, height: frame.height)
            .position(x: frame.midX, y: frame.midY)
            .onHover { inside in
                if inside { hoveredCell = slot } else if hoveredCell == slot { hoveredCell = nil }
            }
            .allowsHitTesting(vacant && draggedWidget == nil).accessibilityHidden(!vacant)
            .accessibilityLabel(L("添加到第 \(slot.col + 1) 列第 \(slot.row + 1) 行", "Add at column \(slot.col + 1), row \(slot.row + 1)"))
        }
    }

    /// 选中框贴着画面上真正画出来的位置：原版页按原版几何，网格页按格子（贴边封面铺满左侧）。
    /// 原版额度页上没画出来的来源（没有选中条目）返回 nil：不给它选中区，免得盖住别的卡；入口放在舞台下方的提示行。
    private func drawnFrame(_ widget: BoardWidget) -> CGRect? {
        guard page.rendersClassic(on: canvas) else { 
            return TimeMerge(page, engine)?.part(widget) ?? engine.widgetFrame(widget, cover: settings.coverStyle)
        }
        return Self.classicFrame(widget, quota: sampleQuota(nil), cover: settings.coverStyle)
    }

    /// 原版额度页上因为没有选中条目而没画出来的积木。
    /// 和副屏一样：命令行识别到的档位，再按账号页的选择覆盖或隐藏。
    static func planBadges(_ settings: SettingsStore, _ quota: QuotaStore) -> PlanBadges {
        var out = PlanBadges()
        for (p, plan) in quota.snapshot?.plans ?? [:] { out.plans[QuotaStore.providerName(p)] = plan }
        for p in QuotaProvider.allCases { QuotaStore.apply(settings.planLabel(for: p), for: p, to: &out.plans, hidden: &out.hidden) }
        return out
    }

    static func hiddenWidgets(_ page: BoardPage, canvas: BoardCanvas, settings: SettingsStore, quota: QuotaStore) -> [BoardWidget] {
        guard page.rendersClassic(on: canvas) else { return [] }
        let vm = StudioQuotaPreview.make(config: nil, selected: settings.quotaSelected, titles: settings.quotaTitles,
                                         known: quota.snapshot?.items ?? [], showUsed: settings.quotaShowUsed)
        return page.widgets.filter { classicFrame($0, quota: vm, cover: settings.coverStyle) == nil }
    }

    /// 原版页上这块积木实际画出来的位置。
    static func classicFrame(_ widget: BoardWidget, quota: QuotaVM, cover: CoverStyle) -> CGRect? {
        // 时间卡：上面时间日期，下面今天和提示。
        let time = CGRect(x: 24, y: Stage.cardTop, width: Stage.cardsX - Stage.gap - 24, height: Stage.cardHeight), clock = CGRect(x: time.minX, y: time.minY, width: time.width, height: 192)
        let cards = CGRect(x: Stage.cardsX, y: Stage.cardTop, width: Stage.cardsRight - Stage.cardsX, height: Stage.cardHeight)
        switch widget.kind {
        case .statusOverview: return CGRect(x: time.minX, y: clock.maxY, width: time.width, height: time.maxY - clock.maxY)
        case .clock: return clock
        case .costOverview: return CGRect(x: cards.minX, y: cards.minY, width: costHeroWidth, height: cards.height)
        case .costDetail: return CGRect(x: cards.minX + costHeroWidth + Stage.gap, y: cards.minY, width: cards.width - costHeroWidth - Stage.gap, height: cards.height)
        case .musicCover:
            return cover == .fullBleed ? CGRect(x: 0, y: 0, width: 528, height: 528) : CGRect(x: 20, y: 20, width: 488, height: 488)
        case .musicControls: return CGRect(x: 584, y: 44, width: 640, height: 444)
        case .musicLyrics: return CGRect(x: 1304, y: 0, width: 960, height: 528)
        case .resetCountdown, .systemStatus, .weather, .monthCalendar, .focusTimer: return nil     // 原版页上没有这几块
        case .quotaProvider:
            var groups: [(String, Int)] = []
            for card in quota.cards {
                if let i = groups.firstIndex(where: { $0.0 == card.provider }) { groups[i].1 += 1 } else { groups.append((card.provider, 1)) }
            }
            let gap = Double(Stage.gap), available = Double(cards.width)
            let widths = QuotaLayout.widths(itemCounts: groups.map { min(4, $0.1) }, available: available, gap: gap)
            guard let index = groups.firstIndex(where: { $0.0 == QuotaStore.providerName(widget.config.provider) }) else {
                return nil
            }
            let x = Double(cards.minX) + QuotaLayout.leadingInset(widths: widths, available: available, gap: gap)
                + widths[..<index].reduce(0) { $0 + $1 + gap }
            return CGRect(x: x, y: Double(cards.minY), width: widths[index], height: Double(cards.height))
        }
    }

    private func hotspot(_ widget: BoardWidget, drawn: CGRect, zoom: CGFloat) -> some View {
        let active = selected == widget.id
        let hovered = hoveredWidget == widget.id && draggedWidget == nil
        // 透明底的积木（文字直接画在背景上）框往外让一点，不压住字。
        let box = scaled(drawn, zoom)
        let frame = widget.surface == .transparent ? box.insetBy(dx: -6, dy: -6) : box
        return RoundedRectangle(cornerRadius: 11)
            .strokeBorder(active ? theme.accent : hovered ? theme.accent.opacity(0.55) : .clear,
                          lineWidth: active ? 2 : 1.5)
            .background {
                if active { RoundedRectangle(cornerRadius: 11).strokeBorder(theme.accent.opacity(0.22), lineWidth: 4).padding(-4) }
            }
            .contentShape(Rectangle())
            .onHover { inside in
                if inside { hoveredWidget = widget.id } else if hoveredWidget == widget.id { hoveredWidget = nil }
            }
            .onTapGesture { select(widget.id) }
            .gesture(moveGesture(widget, zoom: zoom))
            .overlay(alignment: .leading) {
                if active { handle(.horizontal).gesture(resizeGesture(widget, .horizontal, leading: true, zoom: zoom)).offset(x: -12) }
            }
            .overlay(alignment: .trailing) {
                if active { handle(.horizontal).gesture(resizeGesture(widget, .horizontal, leading: false, zoom: zoom)).offset(x: 12) }
            }
            .overlay(alignment: .top) {
                if active { handle(.vertical).gesture(resizeGesture(widget, .vertical, leading: true, zoom: zoom)).offset(y: -12) }
            }
            .overlay(alignment: .bottom) {
                if active { handle(.vertical).gesture(resizeGesture(widget, .vertical, leading: false, zoom: zoom)).offset(y: 12) }
            }
            .frame(width: frame.width, height: frame.height)
            .position(x: frame.midX, y: frame.midY)
            .offset(moving?.id == widget.id ? moving?.translation ?? .zero : .zero)
            .zIndex(active ? 1 : 0)
            .accessibilityLabel("\(widget.studioTitle), \(widget.studioSize)")
            .accessibilityAddTraits(active ? [.isButton, .isSelected] : .isButton)
            .accessibilityAction { select(widget.id) }
    }

    private func handle(_ axis: StudioDraftModel.Axis) -> some View {
        Capsule().fill(theme.knob)
            .frame(width: axis == .horizontal ? 9 : 22, height: axis == .horizontal ? 22 : 9)
            .overlay(Capsule().strokeBorder(theme.accent.opacity(0.5), lineWidth: 1))
            .shadow(color: theme.shadowTint.opacity(0.3), radius: 1.5, y: 1)
            .frame(width: 24, height: 24)
            .contentShape(Rectangle())
            .accessibilityHidden(true)
    }

    private func moveGesture(_ widget: BoardWidget, zoom: CGFloat) -> some Gesture {
        func target(_ delta: CGSize) -> GridSlot {
            let origin = engine.frame(widget.slot).origin
            return engine.snap(origin: CGPoint(x: origin.x + delta.width / zoom, y: origin.y + delta.height / zoom), keeping: widget.slot)
        }
        return DragGesture(minimumDistance: 10, coordinateSpace: .global)
            .updating($holding) { _, down, _ in down = true }
            .onChanged { value in
                if moving == nil { moving = Moving(id: widget.id); draggedWidget = widget.id; select(widget.id) }
                guard moving?.id == widget.id, moving?.settling == false else { return }
                moving?.translation = value.translation
                moving?.drop = grid.drop(widget, at: target(value.translation), in: page.widgets)
            }
            .onEnded { value in
                guard let state = moving, state.id == widget.id, !state.settling else { return }
                let slot = target(value.translation)
                settle(state, to: offset(of: widget, to: state.slot, zoom: zoom)) { move(widget, slot) }
            }
    }

    private func resizeGesture(_ widget: BoardWidget, _ axis: StudioDraftModel.Axis, leading: Bool, zoom: CGFloat) -> some Gesture {
        let unit = engine.frame(GridSlot(col: grid.columns - 1, row: 0, colSpan: 1, rowSpan: 1))
        func span(_ delta: CGSize) -> Int {
            let step = axis == .horizontal ? (unit.width + grid.gap) * zoom : (unit.height + grid.gap) * zoom
            let change = (axis == .horizontal ? delta.width : delta.height) * (leading ? -1 : 1)
            let start = axis == .horizontal ? widget.slot.colSpan : widget.slot.rowSpan
            let limit = axis == .horizontal ? grid.columns : grid.rows
            return max(1, min(limit, start + Int((change / step).rounded())))
        }
        return DragGesture(minimumDistance: 1, coordinateSpace: .global)
            .updating($previewSlots) { value, slots, _ in
                slots = [StudioDraftModel.resizedSlot(widget, to: span(value.translation), axis: axis, fromLeading: leading,
                                                       grid: grid, widgets: page.widgets)]
            }
            .onChanged { _ in draggedWidget = widget.id }
            .onEnded { value in
                draggedWidget = nil
                resize(widget, axis, leading, span(value.translation))
            }
    }

    private func scaled(_ frame: CGRect, _ zoom: CGFloat) -> CGRect {
        CGRect(x: frame.minX * zoom, y: frame.minY * zoom, width: frame.width * zoom, height: frame.height * zoom)
    }
}

/// 画面在窗口里的位置：从积木盒拖进来时用它把指针换算成格子。
struct StudioCanvasFrame: PreferenceKey {
    static let defaultValue = CGRect.zero
    static func reduce(value: inout CGRect, nextValue: () -> CGRect) {
        let next = nextValue()
        if next != .zero { value = next }
    }
}

enum StudioPreviewAppearance {
    static func palette(basedOn original: Palette) -> Palette {
        var preview = original
        if preview.isLight {
            preview.text2 = Color(hex: 0x403236)
            preview.text3 = Color(hex: 0x52434A)
            preview.warn = Color(hex: 0x82330A)
        } else {
            preview.text2 = Color(hex: 0xDED3C9)
            preview.text3 = Color(hex: 0xB9ADB4)
        }
        return preview
    }
}

struct StudioPreviewOptions: Equatable {
    let cover: CoverStyle
    let showsBeat: Bool
    let translates: Bool
    let quotaUsed: Bool
    let quotaSelected: [String]
    let quotaTitles: [String: String]
    let knownItems: [QuotaItem]
    let costPeriod: CostPeriod
    let costStyle: CostStyle
    let timeCardFrame: Bool
    let plans: PlanBadges
}

struct PlanBadges: Equatable {
    var plans: [String: String] = [:]
    var hidden: Set<String> = []
}

/// 使用原页面同步缩绘。选中框和拖拽独立叠加，鼠标移动不触发重新缩绘。
struct StudioPreviewImage<Picture: View>: View, Equatable {
    let appearance: Palette
    let page: BoardPage
    var layer = GridBoardView.Layer.all
    let grid: MagneticGrid
    let source: CGSize
    let display: CGSize
    let scale: CGFloat
    let settingsKey: String
    let settings: StudioPreviewOptions
    @ViewBuilder let picture: @MainActor () -> Picture

    static func == (lhs: Self, rhs: Self) -> Bool {
        lhs.appearance == rhs.appearance && lhs.page == rhs.page && lhs.layer == rhs.layer && lhs.grid == rhs.grid
            && lhs.source == rhs.source && lhs.display == rhs.display && lhs.scale == rhs.scale
            && lhs.settingsKey == rhs.settingsKey && lhs.settings == rhs.settings
    }

    var body: some View {
        T.$previewPalette.withValue(appearance) {
            let renderer = ImageRenderer(content: picture()
                .frame(width: source.width, height: source.height)
                .scaleEffect(display.width / source.width)
                .frame(width: display.width, height: display.height)
                .environment(\.colorScheme, appearance.isLight ? .light : .dark)
                .environment(\.timeCardFrame, settings.timeCardFrame)
                .environment(\.chromeVisible, false))
            renderer.scale = scale
            return renderer.cgImage.map { Image(decorative: $0, scale: scale).resizable() }
        }
        .frame(width: display.width, height: display.height)
    }
}

/// 只借真实条目的名称及单位，示例数字和配色不写入副屏的全局状态。
enum StudioQuotaPreview {
    /// `plans` 给了就换掉示例铭牌，按账号页选的档位和命令行识别结果画。
    static func make(config: WidgetConfig?, selected: [String], titles: [String: String],
                     known: [QuotaItem], showUsed: Bool, plans: PlanBadges? = nil) -> QuotaVM {
        var sample = Fixtures.quota(.quotaFull)
        sample.showUsed = showUsed
        if let plans { sample.plans = plans.plans; sample.hiddenPlans = plans.hidden }
        let supported = sample.cards + Fixtures.quota(.quotaCN).cards
        let ids = config?.quotaIDs(global: selected) ?? selected
        var seen = Set<String>()
        sample.cards = ids.compactMap { id in
            guard let provider = QuotaProvider(rawValue: QuotaSelection.provider(id)), seen.insert(id).inserted else { return nil }
            let sampleCard = supported.first { $0.id == id }
            let knownItem = known.first { $0.id == id }
            let title = knownItem?.title ?? titles[id] ?? sampleCard?.title ?? QuotaStore.fallbackTitle(id)
            let value = sampleCard?.value ?? exampleValue(for: id, knownItem: knownItem)
            return QuotaCard(id: id, provider: QuotaStore.providerName(provider), title: title, value: value)
        }
        return sample
    }

    private static func exampleValue(for id: String, knownItem: QuotaItem?) -> QuotaCard.Value {
        if case .balance(_, let unit)? = knownItem?.value { return .balance(amount: 24, unit: unit) }
        switch id.split(separator: ".").last {
        case "balance", "credits", "resets": return .balance(amount: 24, unit: "")
        default: return .percent(used: 42, windowMinutes: nil, resetsAt: nil)
        }
    }
}

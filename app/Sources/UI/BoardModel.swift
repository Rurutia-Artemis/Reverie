// reverie:logic
import Foundation

/// 三页（带鱼屏未改页走定稿画法，其他比例按网格）或一屏混搭；旧存档里按比例命名的预设都读成三页。
enum BoardPreset: String, Codable, CaseIterable, CodingKeyRepresentable {
    case auto, allInOne

    init(stored: String) { self = Self(rawValue: stored) ?? .auto }

    init(from decoder: Decoder) throws {
        self.init(stored: try decoder.singleValueContainer().decode(String.self))
    }
}

/// 音乐封面：贴满左缘，或四周留边。
enum CoverStyle: String, Codable, CaseIterable, Identifiable {
    case fullBleed, framed
    var id: String { rawValue }
    var title: String { self == .fullBleed ? L("贴边", "Edge to edge") : L("留边", "Inset") }
}

enum BoardProfile: String, Codable, CaseIterable, CodingKeyRepresentable {
    case ultrawide, landscape, square, portrait
}

struct BoardCanvas {
    static let classicSize = CGSize(width: 2304, height: 528)
    let profile: BoardProfile
    let size: CGSize
    var isClassicSize: Bool { size == Self.classicSize }

    init(screen: CGSize) {
        let ratio = screen.width.isFinite && screen.height.isFinite
            ? max(0, screen.width) / max(screen.height, 1) : Self.classicSize.width / Self.classicSize.height
        switch ratio {
        case 2.6...:
            profile = .ultrawide
            size = CGSize(width: (528 * ratio).rounded(), height: 528)
        case 1.55..<2.6:
            profile = .landscape
            size = CGSize(width: (720 * ratio).rounded(), height: 720)
        case 1.15..<1.55:
            profile = .square
            size = CGSize(width: (768 * ratio).rounded(), height: 768)
        default:
            profile = .portrait
            size = CGSize(width: 720, height: (720 / max(ratio, 0.2)).rounded())     // 480×1920 这类长条竖屏也铺满
        }
    }

    static func snapshotSize(_ value: String?) -> CGSize {
        let parts = (value ?? "").split(separator: "x", omittingEmptySubsequences: false)
        guard parts.count == 2, let w = Int(parts[0]), let h = Int(parts[1]),
              (1...7680).contains(w), (1...7680).contains(h) else { return classicSize }
        return CGSize(width: w, height: h)
    }
}

enum WidgetKind: String, Codable, CaseIterable, Identifiable {
    // 顺序就是积木盒里的顺序。
    case statusOverview, clock, quotaProvider, resetCountdown, costOverview, costDetail, musicCover, musicControls, musicLyrics
    case systemStatus, weather, monthCalendar, focusTimer
    var id: Self { self }
    var defaultSurface: WidgetSurface {
        switch self {
        case .quotaProvider, .costOverview, .costDetail, .resetCountdown, .systemStatus, .weather, .monthCalendar, .focusTimer: .card
        default: .transparent
        }
    }
    var isDesk: Bool { [.systemStatus, .weather, .resetCountdown, .monthCalendar, .focusTimer].contains(self) }
    /// 大中小三档各有画法的积木，工作台里可以一键换档。
    var hasTiers: Bool { isDesk || self == .quotaProvider || self == .costDetail }
    var isMusic: Bool { self == .musicCover || self == .musicControls || self == .musicLyrics }
}

enum WidgetSurface: String, Codable, CaseIterable { case card, transparent }
enum WidgetSize: String, CaseIterable { case small = "S", medium = "M", large = "L" }
enum WidgetAlignment: String, Codable, CaseIterable { case leading, center, trailing }
enum WidgetLyricsMode: String, Codable, CaseIterable { case followGlobal, lyrics, spectrum }
enum WidgetCostStyle: String, Codable, CaseIterable { case columns, ranking, trend, bars }

struct BoardBarAppearance {
    let period: CostPeriod
    var maximumWidth: CGFloat { period == .month ? 20 : 42 }
    var cornerRadius: CGFloat { period == .month ? 8 : 12 }
    func opacity(isToday: Bool) -> Double { isToday ? 1 : 0.58 }
}

struct WidgetConfig: Codable, Equatable {
    var showTitle = true
    var customTitle: String?
    var showUpdated = true
    var showFastWarn = true
    var showTodayCost = true
    var showCostPeriodAndDelta = false
    var showDate = true
    var showWeekday = true
    var align: WidgetAlignment = .leading
    var provider: QuotaProvider = .claude
    var selectedItems: [String]?
    var showPlanBadge = true
    /// 旧版额度积木单独填的铭牌文字和它当时属于哪家。升级后第一次启动迁到账号页；和账号页已有文字冲突的
    /// 留在这里，只在同一家时显示，检查器里可一键换过去。
    var planBadge: String?
    var planBadgeProvider: QuotaProvider?
    /// 只在这块还显示着原来那家时生效，换了来源就不沿用。
    var legacyPlanBadge: String? { planBadgeProvider == provider ? planBadge : nil }
    /// 空 = 跟随音乐设置里的封面构图。
    var cover: CoverStyle?
    var showClock = true
    var showAlbum = true
    var showTranslationToggle = true
    var displayMode: WidgetLyricsMode = .followGlobal
    var showTranslation: Bool?
    var showRing = true
    var periodOverride: CostPeriod?
    var style: WidgetCostStyle?
    /// 空 = 三家都显示。
    var spendSources: [CostProvider]?
    /// 空 = 处理器、内存、网络。
    var systemItems: [SystemItem]?
    var timerMinutes = 25
    var timerSound = true

    func quotaIDs(global: [String]) -> [String] {
        var seen = Set<String>()
        return Array((selectedItems ?? global)
            .filter { QuotaSelection.provider($0) == provider.rawValue && seen.insert($0).inserted }
            .prefix(QuotaSelection.perProvider))
    }
}

/// 旧存档缺键、以后新增的键都按默认值读，不因字段变化丢版式。
extension WidgetConfig {
    private enum LegacyKeys: String, CodingKey { case fullBleedLeading }

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        let d = WidgetConfig()
        func v<T: Decodable>(_ key: CodingKeys, _ fallback: T) -> T { (try? c.decodeIfPresent(T.self, forKey: key)) ?? fallback }
        func o<T: Decodable>(_ key: CodingKeys) -> T? { (try? c.decodeIfPresent(T.self, forKey: key)) ?? nil }
        self.init(showTitle: v(.showTitle, d.showTitle), customTitle: o(.customTitle), showUpdated: v(.showUpdated, d.showUpdated),
                  showFastWarn: v(.showFastWarn, d.showFastWarn), showTodayCost: v(.showTodayCost, d.showTodayCost),
                  showCostPeriodAndDelta: v(.showCostPeriodAndDelta, d.showCostPeriodAndDelta),
                  showDate: v(.showDate, d.showDate), showWeekday: v(.showWeekday, d.showWeekday), align: v(.align, d.align),
                  provider: v(.provider, d.provider), selectedItems: o(.selectedItems), showPlanBadge: v(.showPlanBadge, d.showPlanBadge),
                  cover: o(.cover), showClock: v(.showClock, d.showClock), showAlbum: v(.showAlbum, d.showAlbum),
                  showTranslationToggle: v(.showTranslationToggle, d.showTranslationToggle),
                  displayMode: v(.displayMode, d.displayMode), showTranslation: o(.showTranslation), showRing: v(.showRing, d.showRing),
                  periodOverride: o(.periodOverride), style: o(.style), spendSources: o(.spendSources),
                  systemItems: o(.systemItems), timerMinutes: FocusClock.clamp(v(.timerMinutes, d.timerMinutes)), timerSound: v(.timerSound, d.timerSound))
        planBadge = o(.planBadge).flatMap { (text: String) in text.isEmpty ? nil : text }
        planBadgeProvider = planBadge == nil ? nil : (o(.planBadgeProvider) ?? provider)
        // 旧版的「左边贴屏」关掉时，等于这块封面单独选了留边。
        if cover == nil, let legacy = try? decoder.container(keyedBy: LegacyKeys.self),
           (try? legacy.decodeIfPresent(Bool.self, forKey: .fullBleedLeading)) == false {
            cover = .framed
        }
    }
}

struct GridSlot: Codable, Equatable {
    var col: Int
    var row: Int
    var colSpan: Int
    var rowSpan: Int

    func overlaps(_ other: Self) -> Bool {
        col < other.col + other.colSpan && other.col < col + colSpan
            && row < other.row + other.rowSpan && other.row < row + rowSpan
    }
}

struct BoardWidget: Codable, Equatable, Identifiable {
    var id: String = UUID().uuidString
    var kind: WidgetKind
    var surface: WidgetSurface
    var slot: GridSlot
    var config = WidgetConfig()
}

extension BoardWidget {
    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        let kind = try c.decode(WidgetKind.self, forKey: .kind)
        self.init(id: try c.decode(String.self, forKey: .id), kind: kind,
                  surface: (try? c.decodeIfPresent(WidgetSurface.self, forKey: .surface)) ?? kind.defaultSurface,
                  slot: try c.decode(GridSlot.self, forKey: .slot),
                  config: (try? c.decodeIfPresent(WidgetConfig.self, forKey: .config)) ?? WidgetConfig())
    }
}

struct MagneticGrid: Codable, Equatable {
    let columns: Int
    let rows: Int
    let margin: CGFloat
    let gap: CGFloat

    static func standard(_ profile: BoardProfile) -> Self {
        switch profile {
        // 17 列：左栏 2 列、三张卡各 5 列，和原版带鱼页的位置只差十几像素，原版页一改成网格几乎看不出跳动。
        case .ultrawide: .init(columns: 17, rows: 2, margin: 24, gap: 16)
        case .landscape: .init(columns: 6, rows: 4, margin: 32, gap: 20)
        case .square: .init(columns: 4, rows: 4, margin: 32, gap: 20)
        case .portrait: .init(columns: 2, rows: 5, margin: 32, gap: 20)
        }
    }

    func contains(_ slot: GridSlot) -> Bool {
        slot.colSpan > 0 && slot.colSpan <= columns && slot.rowSpan > 0 && slot.rowSpan <= rows
            && (0...(columns - slot.colSpan)).contains(slot.col) && (0...(rows - slot.rowSpan)).contains(slot.row)
    }

    func canPlace(_ slot: GridSlot, in widgets: [BoardWidget], ignoring id: String? = nil) -> Bool {
        contains(slot) && widgets.allSatisfy { $0.id == id || (contains($0.slot) && !slot.overlaps($0.slot)) }
    }

    /// 搜同一尺寸的最近空位，距离相同优先上、再左；没位置不改旧版式。
    func nearest(_ slot: GridSlot, in widgets: [BoardWidget], ignoring id: String? = nil) -> GridSlot? {
        guard (1...columns).contains(slot.colSpan), (1...rows).contains(slot.rowSpan) else { return nil }
        let x = min(columns - slot.colSpan, max(0, slot.col))
        let y = min(rows - slot.rowSpan, max(0, slot.row))
        var best: GridSlot?
        var distance = Int.max
        for row in 0...(rows - slot.rowSpan) {
            for col in 0...(columns - slot.colSpan) {
                let dx = col - x, dy = row - y
                let score = dx * dx + dy * dy
                let candidate = GridSlot(col: col, row: row, colSpan: slot.colSpan, rowSpan: slot.rowSpan)
                if score < distance && canPlace(candidate, in: widgets, ignoring: id) {
                    best = candidate
                    distance = score
                }
            }
        }
        return best
    }

    enum Drop: Equatable {
        case place(GridSlot)
        /// 和占着位置的那块对调：第一个是拖动的积木的新位置，第二个是被换走那块的新位置。
        case swap(String, GridSlot, GridSlot)
    }

    /// 松手处空着就放下；压到同一排（或同一列）等高的一块就整段对调；否则只在两格内找空位，找不到就不动。
    func drop(_ widget: BoardWidget, at slot: GridSlot, in widgets: [BoardWidget]) -> Drop? {
        if canPlace(slot, in: widgets, ignoring: widget.id) { return .place(slot) }
        let hit = widgets.filter { $0.id != widget.id && $0.slot.overlaps(slot) }
        if hit.count == 1, let other = hit.first, let pair = swapped(widget.slot, other.slot) {
            let rest = widgets.filter { $0.id != widget.id && $0.id != other.id }
            if canPlace(pair.0, in: rest), canPlace(pair.1, in: rest), !pair.0.overlaps(pair.1) {
                return .swap(other.id, pair.0, pair.1)
            }
        }
        guard let near = nearest(slot, in: widgets, ignoring: widget.id) else { return nil }
        let dx = near.col - slot.col, dy = near.row - slot.row
        return dx * dx + dy * dy <= 4 ? .place(near) : nil
    }

    private func swapped(_ a: GridSlot, _ b: GridSlot) -> (GridSlot, GridSlot)? {
        if a.colSpan == b.colSpan && a.rowSpan == b.rowSpan {
            return (GridSlot(col: b.col, row: b.row, colSpan: a.colSpan, rowSpan: a.rowSpan),
                    GridSlot(col: a.col, row: a.row, colSpan: b.colSpan, rowSpan: b.rowSpan))
        }
        if a.row == b.row && a.rowSpan == b.rowSpan {
            let start = min(a.col, b.col), end = max(a.col + a.colSpan, b.col + b.colSpan)
            return a.col < b.col
                ? (GridSlot(col: end - a.colSpan, row: a.row, colSpan: a.colSpan, rowSpan: a.rowSpan),
                   GridSlot(col: start, row: b.row, colSpan: b.colSpan, rowSpan: b.rowSpan))
                : (GridSlot(col: start, row: a.row, colSpan: a.colSpan, rowSpan: a.rowSpan),
                   GridSlot(col: end - b.colSpan, row: b.row, colSpan: b.colSpan, rowSpan: b.rowSpan))
        }
        if a.col == b.col && a.colSpan == b.colSpan {
            let start = min(a.row, b.row), end = max(a.row + a.rowSpan, b.row + b.rowSpan)
            return a.row < b.row
                ? (GridSlot(col: a.col, row: end - a.rowSpan, colSpan: a.colSpan, rowSpan: a.rowSpan),
                   GridSlot(col: b.col, row: start, colSpan: b.colSpan, rowSpan: b.rowSpan))
                : (GridSlot(col: a.col, row: start, colSpan: a.colSpan, rowSpan: a.rowSpan),
                   GridSlot(col: b.col, row: end - b.rowSpan, colSpan: b.colSpan, rowSpan: b.rowSpan))
        }
        return nil
    }

    /// 大中小三档的格数，取自混搭页里已有的三种格子：额度大卡、右上中卡、角上小块。
    func tierSpan(_ size: WidgetSize) -> (columns: Int, rows: Int) {
        switch (columns, size) {
        case (12..., .small): (2, 1)
        case (12..., .medium): (4, 1)
        case (12..., .large): (5, 2)
        case (6..., .small): (2, 1)
        case (6..., .medium): (2, 2)
        case (6..., .large): (3, 3)
        case (_, .small): (1, 1)
        case (_, .medium): (2, 1)
        case (_, .large): (2, 2)
        }
    }

    func span(for size: WidgetSize, kind: WidgetKind) -> (columns: Int, rows: Int) {
        if kind.isDesk { return tierSpan(size) }
        return switch size {
        case .small: (kind == .musicCover ? (columns >= 12 ? 2 : 1) : min(columns, columns >= 6 ? 2 : 1), 1)
        case .medium: (min(columns, columns >= 12 ? 4 : columns >= 6 ? 3 : 2), min(rows, 2))
        case .large: (min(columns, columns >= 12 ? 5 : columns >= 6 ? 4 : 3), min(rows, rows == 2 ? 2 : 3))
        }
    }
}

extension MagneticGrid {
    /// 正好是哪一档；拖成别的大小时没有。
    func tier(of slot: GridSlot) -> WidgetSize? {
        WidgetSize.allCases.first { tierSpan($0) == (slot.colSpan, slot.rowSpan) }
    }

    /// 换成某一档：原地放得下就不挪，放不下找最近的空位，整页没位置返回空。
    func retiered(_ widget: BoardWidget, to size: WidgetSize, in widgets: [BoardWidget]) -> GridSlot? {
        let span = tierSpan(size)
        return nearest(GridSlot(col: widget.slot.col, row: widget.slot.row, colSpan: span.columns, rowSpan: span.rows),
                       in: widgets, ignoring: widget.id)
    }
}

struct MagneticGridEngine {
    let grid: MagneticGrid
    let canvas: CGSize
    /// 带鱼屏最左两列合成时间卡时，那两列放宽到原版时间卡的宽度，其余各列平分剩下的地方：原版页改成网格时卡片不跳。
    private(set) var rail = false

    init(grid: MagneticGrid, canvas: CGSize) { self.grid = grid; self.canvas = canvas }

    func fitted(_ page: BoardPage) -> Self {
        var e = self
        e.rail = page.hasTimeRail && grid == .standard(.ultrawide)
        return e
    }
    private static let railColumns = 2
    /// 放宽以后第 `col` 列从哪开始、有多宽。
    private func railColumn(_ col: Int) -> (x: CGFloat, width: CGFloat) {
        let n = Self.railColumns, edge = Stage.cardsX, gap = grid.gap
        if col < n {
            let w = (edge - gap * CGFloat(n) - grid.margin) / CGFloat(n)
            return (grid.margin + CGFloat(col) * (w + gap), w)
        }
        let rest = CGFloat(grid.columns - n), w = (canvas.width - grid.margin - edge - (rest - 1) * gap) / rest
        return (edge + CGFloat(col - n) * (w + gap), w)
    }

    private var cell: CGSize {
        CGSize(width: (canvas.width - 2 * grid.margin - CGFloat(grid.columns - 1) * grid.gap) / CGFloat(grid.columns),
               height: (canvas.height - 2 * grid.margin - CGFloat(grid.rows - 1) * grid.gap) / CGFloat(grid.rows))
    }

    /// 碰到最右、最下一格时边界直接取画布边减边距，格宽除不尽也不留浮点尾差。
    func frame(_ slot: GridSlot) -> CGRect {
        let x = rail ? railColumn(slot.col).x : grid.margin + CGFloat(slot.col) * (cell.width + grid.gap)
        let y = grid.margin + CGFloat(slot.row) * (cell.height + grid.gap)
        let right = slot.col + slot.colSpan >= grid.columns ? canvas.width - grid.margin
            : rail ? railColumn(slot.col + slot.colSpan - 1).x + railColumn(slot.col + slot.colSpan - 1).width
            : x + CGFloat(slot.colSpan) * (cell.width + grid.gap) - grid.gap
        let bottom = slot.row + slot.rowSpan >= grid.rows ? canvas.height - grid.margin
            : y + CGFloat(slot.rowSpan) * (cell.height + grid.gap) - grid.gap
        return CGRect(x: x, y: y, width: right - x, height: bottom - y)
    }

    func snap(origin: CGPoint, keeping slot: GridSlot) -> GridSlot {
        GridSlot(col: rail ? (0..<grid.columns).min { abs(railColumn($0).x - origin.x) < abs(railColumn($1).x - origin.x) } ?? 0
                     : Int(((origin.x - grid.margin) / (cell.width + grid.gap)).rounded()),
                 row: Int(((origin.y - grid.margin) / (cell.height + grid.gap)).rounded()),
                 colSpan: slot.colSpan, rowSpan: slot.rowSpan)
    }

    func widgetFrame(_ widget: BoardWidget, cover global: CoverStyle = .fullBleed) -> CGRect {
        var rect = frame(widget.slot)
        if widget.kind == .musicCover && (widget.config.cover ?? global) == .fullBleed
            && widget.slot.col == 0 && widget.slot.row == 0 && widget.slot.rowSpan == grid.rows {
            rect = CGRect(x: 0, y: 0, width: rect.maxX, height: canvas.height)
        }
        return rect
    }
}

enum BoardPageRole: String, Codable { case music, quota, cost, mixed }
enum BoardTrackMode: String, Codable { case ultrawideClassic, grid }

struct BoardPage: Codable, Equatable, Identifiable {
    var id: String = UUID().uuidString
    var role: BoardPageRole = .mixed
    var trackMode: BoardTrackMode = .grid
    var widgets: [BoardWidget] = []

    init(id: String = UUID().uuidString, role: BoardPageRole = .mixed, trackMode: BoardTrackMode = .grid, widgets: [BoardWidget] = []) {
        self.id = id; self.role = role; self.trackMode = trackMode; self.widgets = widgets
    }

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.init(id: try c.decode(String.self, forKey: .id),
                  role: (try? c.decodeIfPresent(BoardPageRole.self, forKey: .role)) ?? .mixed,
                  trackMode: (try? c.decodeIfPresent(BoardTrackMode.self, forKey: .trackMode)) ?? .grid,
                  widgets: try c.decodeIfPresent([BoardWidget].self, forKey: .widgets) ?? [])
    }

    var hasMusic: Bool { role == .music || widgets.contains { $0.kind.isMusic } }
    var onlyMusic: Bool { !widgets.isEmpty && widgets.allSatisfy { $0.kind.isMusic } }

    func rendersClassic(on canvas: BoardCanvas) -> Bool {
        trackMode == .ultrawideClassic && canvas.isClassicSize
    }
}

struct BoardLayout: Codable, Equatable {
    let grid: MagneticGrid
    var pages: [BoardPage]

    init(grid: MagneticGrid, pages: [BoardPage]) {
        self.grid = grid; self.pages = pages
    }

    private enum CodingKeys: String, CodingKey { case grid, pages }
    /// 2026-12-13 前的带鱼屏网格（12 列）。
    static let legacyUltrawideGrid = MagneticGrid(columns: 12, rows: 2, margin: 24, gap: 16)

    /// 2026-12-13 前 12 列时的带鱼原版页：和新原版页同一组积木，只是格子位置和 ID 不同。
    static let legacyClassicPages: [BoardPage] = {
        let slots: [BoardPageRole: [(Int, Int, Int, Int)]] = [
            .music: [(0, 0, 3, 2), (3, 0, 4, 2), (7, 0, 5, 2)],
            .quota: [(0, 0, 1, 1), (0, 1, 1, 1), (1, 0, 4, 2), (5, 0, 3, 2), (8, 0, 4, 2)],
            .cost: [(0, 0, 1, 1), (0, 1, 1, 1), (1, 0, 3, 2), (4, 0, 8, 2)],
        ]
        return classicPages.map { page in
            var old = page
            old.widgets = zip(page.widgets, slots[page.role] ?? []).map { widget, slot in
                var w = widget
                w.id = "\(widget.kind.rawValue)-\(slot.0)-\(slot.1)"
                w.slot = GridSlot(col: slot.0, row: slot.1, colSpan: slot.2, rowSpan: slot.3)
                return w
            }
            return old
        }
    }()

    /// 旧的 12 列带鱼版式按比例换到 17 列：先按旧网格校验，越界或重叠的存档直接判为读不出；
    /// 和旧原版页一模一样的换成新原版页，其余（含标着原版却改过内容的）按网格页保留，按列边线等比换算（相邻两块共用的边换到同一处，不会重叠）。
    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        let stored = try c.decode(MagneticGrid.self, forKey: .grid)
        let pages = try c.decode([BoardPage].self, forKey: .pages)
        guard stored == Self.legacyUltrawideGrid else { self.init(grid: stored, pages: pages); return }
        let legal = pages.allSatisfy { page in
            page.widgets.allSatisfy { stored.contains($0.slot) && stored.canPlace($0.slot, in: page.widgets, ignoring: $0.id) }
        }
        guard legal else {
            throw DecodingError.dataCorruptedError(forKey: .pages, in: c, debugDescription: "legacy 12-column layout has invalid slots")
        }
        let grid = MagneticGrid.standard(.ultrawide)
        func edge(_ x: Int) -> Int { Int((Double(x) * Double(grid.columns) / Double(stored.columns)).rounded()) }
        self.init(grid: grid, pages: pages.map { page in
            if page.trackMode == .ultrawideClassic, Self.legacyClassicPages.contains(page),
               let fresh = Self.classicPages.first(where: { $0.role == page.role }) {
                return fresh
            }
            var moved = page
            moved.trackMode = .grid
            moved.widgets = page.widgets.map { widget in
                var w = widget
                let start = edge(widget.slot.col), end = edge(widget.slot.col + widget.slot.colSpan)
                w.slot = GridSlot(col: start, row: widget.slot.row, colSpan: max(1, end - start), rowSpan: widget.slot.rowSpan)
                return w
            }
            return moved
        })
    }

    func index(id: String?, fallback: BoardPageRole) -> Int {
        pages.firstIndex { $0.id == id } ?? pages.firstIndex { $0.role == fallback } ?? 0
    }

    func turned(from index: Int, by step: Int) -> Int {
        let count = pages.count
        guard count > 0 else { return 0 }
        return ((index + step % count) % count + count) % count
    }

    /// 改过的页走网格；内容改回和定稿一模一样时自动回到定稿画法。
    mutating func changePage(_ page: BoardPage) {
        guard let index = pages.firstIndex(where: { $0.id == page.id }), page != pages[index] else { return }
        var classic = page
        classic.trackMode = .ultrawideClassic
        pages[index] = page
        pages[index].trackMode = grid == .standard(.ultrawide) && Self.classicPages.contains(classic) ? .ultrawideClassic : .grid
    }

    static let classicPages = official(.auto, profile: .ultrawide).pages

    func valid(for profile: BoardProfile) -> Bool {
        guard grid == .standard(profile), !pages.isEmpty,
              Set(pages.map(\.id)).count == pages.count else { return false }
        return pages.allSatisfy { page in
            let widgets = page.widgets
            guard !page.id.isEmpty, widgets.count <= grid.rows * grid.columns,
                  Set(widgets.map(\.id)).count == widgets.count,
                  widgets.allSatisfy({ !$0.id.isEmpty && grid.contains($0.slot) }) else { return false }
            if page.trackMode == .ultrawideClassic {
                guard profile == .ultrawide, Self.classicPages.contains(page) else { return false }
            }
            return widgets.allSatisfy { grid.canPlace($0.slot, in: widgets, ignoring: $0.id) }
        }
    }

    static func official(_ preset: BoardPreset, profile: BoardProfile) -> Self {
        let grid = MagneticGrid.standard(profile)
        if preset == .allInOne {
            return BoardLayout(grid: grid, pages: [mixed(profile)])
        }
        return BoardLayout(grid: grid, pages: templates(profile, track: profile == .ultrawide ? .ultrawideClassic : .grid))
    }

    private static func widget(_ kind: WidgetKind, _ x: Int, _ y: Int, _ w: Int, _ h: Int,
                               _ provider: QuotaProvider = .claude) -> BoardWidget {
        BoardWidget(id: "\(kind.rawValue)-\(x)-\(y)", kind: kind, surface: kind.defaultSurface,
                    slot: GridSlot(col: x, row: y, colSpan: w, rowSpan: h), config: WidgetConfig(provider: provider))
    }

    private static func templates(_ profile: BoardProfile, track: BoardTrackMode) -> [BoardPage] {
        let status = WidgetKind.statusOverview, cover = WidgetKind.musicCover, controls = WidgetKind.musicControls
        let lyrics = WidgetKind.musicLyrics, quota = WidgetKind.quotaProvider
        let overview = WidgetKind.costOverview, detail = WidgetKind.costDetail
        let musicWidgets: [BoardWidget], quotaWidgets: [BoardWidget]
        var costWidgets: [BoardWidget]
        switch profile {
        case .ultrawide:
            musicWidgets = [widget(cover, 0, 0, 4, 2), widget(controls, 4, 0, 5, 2), widget(lyrics, 9, 0, 8, 2)]
            quotaWidgets = [widget(status, 0, 0, 2, 1), widget(.clock, 0, 1, 2, 1),
                            widget(quota, 2, 0, 5, 2), widget(quota, 7, 0, 5, 2, .codex), widget(quota, 12, 0, 5, 2, .antigravity)]
            costWidgets = [widget(status, 0, 0, 2, 1), widget(.clock, 0, 1, 2, 1),
                           widget(overview, 2, 0, 4, 2), widget(detail, 6, 0, 11, 2)]
        case .landscape:
            musicWidgets = [widget(cover, 0, 0, 2, 3), widget(controls, 0, 3, 2, 1), widget(lyrics, 2, 0, 4, 4)]
            quotaWidgets = [widget(status, 0, 0, 5, 1), widget(.clock, 5, 0, 1, 1),
                            widget(quota, 0, 1, 2, 3), widget(quota, 2, 1, 2, 3, .codex), widget(quota, 4, 1, 2, 3, .antigravity)]
            costWidgets = [widget(status, 0, 0, 5, 1), widget(.clock, 5, 0, 1, 1),
                           widget(overview, 0, 1, 2, 3), widget(detail, 2, 1, 4, 3)]
        case .square:
            musicWidgets = [widget(cover, 0, 0, 2, 2), widget(controls, 2, 0, 2, 2), widget(lyrics, 0, 2, 4, 2)]
            quotaWidgets = [widget(status, 0, 0, 3, 1), widget(.clock, 3, 0, 1, 1),
                            widget(quota, 0, 1, 2, 2), widget(quota, 2, 1, 2, 2, .codex), widget(quota, 0, 3, 4, 1, .antigravity)]
            costWidgets = [widget(status, 0, 0, 3, 1), widget(.clock, 3, 0, 1, 1),
                           widget(overview, 0, 1, 1, 3), widget(detail, 1, 1, 3, 3)]
        case .portrait:
            musicWidgets = [widget(cover, 0, 0, 2, 2), widget(controls, 0, 2, 2, 1), widget(lyrics, 0, 3, 2, 2)]
            quotaWidgets = [widget(status, 0, 0, 1, 1), widget(.clock, 1, 0, 1, 1),
                            widget(quota, 0, 1, 1, 2), widget(quota, 1, 1, 1, 2, .codex), widget(quota, 0, 3, 2, 2, .antigravity)]
            costWidgets = [widget(status, 0, 0, 1, 1), widget(.clock, 1, 0, 1, 1),
                           widget(overview, 0, 1, 2, 1), widget(detail, 0, 2, 2, 3)]
        }
        costWidgets[0].config.showUpdated = false
        costWidgets[0].config.showFastWarn = false
        costWidgets[0].config.showCostPeriodAndDelta = true
        return [BoardPage(id: "music", role: .music, trackMode: track, widgets: musicWidgets),
                BoardPage(id: "quota", role: .quota, trackMode: track, widgets: quotaWidgets),
                BoardPage(id: "cost", role: .cost, trackMode: track, widgets: costWidgets)]
    }

    /// 0.2.0 前的一屏混搭：右边那张额度卡写死 DeepSeek。只给升级时保住正在用它的版式。
    static func mixedWithDeepSeek(_ profile: BoardProfile) -> Self {
        BoardLayout(grid: .standard(profile), pages: [mixed(profile, second: .deepseek)])
    }

    /// 两张额度卡用新装就能读到的命令行来源（Claude、Codex），不放要另填接口密钥的来源。
    private static func mixed(_ profile: BoardProfile, second: QuotaProvider = .codex) -> BoardPage {
        let widgets: [BoardWidget]
        switch profile {
        case .ultrawide:
            widgets = [widget(.musicCover, 0, 0, 4, 2), widget(.musicControls, 4, 0, 4, 1), widget(.musicLyrics, 4, 1, 4, 1),
                       widget(.quotaProvider, 8, 0, 5, 2), widget(.quotaProvider, 13, 0, 4, 1, second),
                       widget(.statusOverview, 13, 1, 2, 1), widget(.clock, 15, 1, 2, 1)]
        case .landscape:
            widgets = [widget(.musicCover, 0, 0, 2, 2), widget(.musicControls, 0, 2, 2, 1), widget(.musicLyrics, 0, 3, 4, 1),
                       widget(.quotaProvider, 2, 0, 2, 3), widget(.quotaProvider, 4, 0, 2, 2, second),
                       widget(.statusOverview, 4, 2, 2, 1), widget(.clock, 4, 3, 2, 1)]
        case .square:
            widgets = [widget(.musicCover, 0, 0, 2, 2), widget(.musicControls, 2, 0, 2, 1), widget(.musicLyrics, 2, 1, 2, 1),
                       widget(.quotaProvider, 0, 2, 2, 2), widget(.quotaProvider, 2, 2, 2, 1, second),
                       widget(.statusOverview, 2, 3, 1, 1), widget(.clock, 3, 3, 1, 1)]
        case .portrait:
            widgets = [widget(.musicCover, 0, 0, 1, 2), widget(.musicControls, 1, 0, 1, 1), widget(.musicLyrics, 1, 1, 1, 1),
                       widget(.quotaProvider, 0, 2, 1, 2), widget(.quotaProvider, 1, 2, 1, 2, second),
                       widget(.statusOverview, 0, 4, 1, 1), widget(.clock, 1, 4, 1, 1)]
        }
        return BoardPage(id: "mixed", widgets: widgets)
    }
}

struct BoardSettings: Codable, Equatable {
    private(set) var version = 1
    var preset: BoardPreset = .auto
    private var custom: [BoardProfile: BoardLayout] = [:]
    private var presetDrafts: [BoardPreset: [BoardProfile: BoardLayout]]? = [:]
    /// 升级时同一比例撞了的旧预设草稿：不丢，留在这里，可在工作台换回。只属于三页。
    private var shelved: [BoardProfile: [BoardLayout]]?

    var savedLayouts: [BoardLayout] {
        Array(custom.values) + (presetDrafts ?? [:]).values.flatMap { Array($0.values) }
            + (shelved ?? [:]).values.flatMap { $0 }
    }

    /// 逐个额度积木的旧铭牌问一次 `take`；它收下（迁到账号页或与账号页相同）就从积木里清掉。返回是否有改动。
    mutating func takeLegacyPlanBadges(_ take: (QuotaProvider, String) -> Bool) -> Bool {
        var changed = false
        func visit(_ layout: inout BoardLayout) {
            for p in layout.pages.indices {
                for w in layout.pages[p].widgets.indices {
                    let widget = layout.pages[p].widgets[w]
                    guard widget.kind == .quotaProvider, let text = widget.config.planBadge,
                          let owner = widget.config.planBadgeProvider, take(owner, text) else { continue }
                    layout.pages[p].widgets[w].config.planBadge = nil
                    layout.pages[p].widgets[w].config.planBadgeProvider = nil
                    changed = true
                }
            }
        }
        for key in custom.keys.sorted(by: { $0.rawValue < $1.rawValue }) { visit(&custom[key]!) }
        for preset in (presetDrafts ?? [:]).keys.sorted(by: { $0.rawValue < $1.rawValue }) {
            for key in presetDrafts![preset]!.keys.sorted(by: { $0.rawValue < $1.rawValue }) { visit(&presetDrafts![preset]![key]!) }
        }
        for key in (shelved ?? [:]).keys.sorted(by: { $0.rawValue < $1.rawValue }) {
            for i in shelved![key]!.indices { visit(&shelved![key]![i]) }
        }
        return changed
    }

    /// 升级前一直用着「一屏混搭」原版、又连着 DeepSeek 的：把当时的样子存成草稿，默认卡换成 Codex 后画面不变。
    mutating func keepDeepSeekMixed() -> Bool {
        guard preset == .allInOne else { return false }
        let before = self
        for profile in BoardProfile.allCases where presetDrafts?[.allInOne]?[profile] == nil {
            save(BoardLayout.mixedWithDeepSeek(profile), for: profile)
        }
        return self != before
    }

    func hasShelved(for profile: BoardProfile) -> Bool {
        preset == .auto && !(shelved?[profile] ?? []).isEmpty
    }

    /// 取出最早另存的一份作为当前草稿，当前草稿（有改动时）放回另存。
    mutating func swapShelved(for profile: BoardProfile) -> Bool {
        guard hasShelved(for: profile), var list = shelved?[profile] else { return false }
        let next = list.removeFirst()
        if let current = custom[profile] { list.append(current) }
        custom[profile] = next
        shelved?[profile] = list.isEmpty ? nil : list
        if shelved?.isEmpty == true { shelved = nil }
        return true
    }

    func layout(for profile: BoardProfile) -> BoardLayout {
        let draft = preset == .auto ? custom[profile] : presetDrafts?[preset]?[profile]
        return draft ?? BoardLayout.official(preset, profile: profile)
    }

    mutating func save(_ layout: BoardLayout?, for profile: BoardProfile) {
        let draft = layout == BoardLayout.official(preset, profile: profile) ? nil : layout
        if preset == .auto {
            custom[profile] = draft
        } else {
            var drafts = presetDrafts ?? [:]
            var current = drafts[preset] ?? [:]
            current[profile] = draft
            drafts[preset] = current.isEmpty ? nil : current
            presetDrafts = drafts
        }
    }

    func code() -> String? {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.sortedKeys]
        return (try? encoder.encode(self)).flatMap { String(data: $0, encoding: .utf8) }
    }

    init(preset: BoardPreset = .auto, custom: [BoardProfile: BoardLayout] = [:]) {
        self.preset = preset
        if preset == .auto { self.custom = custom }
        else if !custom.isEmpty { presetDrafts = [preset: custom] }
    }

    init?(code: String) {
        self.init(code: code, maxBytes: BoardDocument.importMaxBytes)
        guard savedLayouts.allSatisfy({ layout in
            layout.pages.count <= BoardDocument.maxPages && layout.pages.allSatisfy { page in
                page.widgets.allSatisfy { ($0.config.customTitle?.count ?? 0) <= BoardDocument.maxTitleCharacters }
            }
        }) else { return nil }
    }

    fileprivate init?(code: String, maxBytes: Int) {
        guard code.utf8.count <= maxBytes,
              let decoded = try? JSONDecoder().decode(Self.self, from: Data(code.utf8)),
              decoded.version == 1,
              decoded.custom.allSatisfy({ $0.value.valid(for: $0.key) }),
              (decoded.shelved ?? [:]).allSatisfy({ item in item.value.allSatisfy { $0.valid(for: item.key) } }),
              (decoded.presetDrafts ?? [:]).values.allSatisfy({ layouts in
                  layouts.allSatisfy { $0.value.valid(for: $0.key) }
              }) else { return nil }
        self = decoded
    }

    private enum CodingKeys: String, CodingKey { case version, preset, custom, presetDrafts, shelved }

    /// 旧版按比例命名的预设（带鱼原版、16:9、4:3）都并入三页。同一比例撞车时，旧版当时正在用的那套
    /// 当草稿，其余原样另存（`shelved`），工作台可换回。
    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        version = try c.decode(Int.self, forKey: .version)
        let storedPreset = try c.decode(String.self, forKey: .preset)
        preset = BoardPreset(stored: storedPreset)
        let auto = BoardPreset.auto.rawValue
        var custom = try c.decodeIfPresent([BoardProfile: BoardLayout].self, forKey: .custom) ?? [:]
        let drafts = try c.decodeIfPresent([String: [BoardProfile: BoardLayout]].self, forKey: .presetDrafts)
        var shelved = try c.decodeIfPresent([BoardProfile: [BoardLayout]].self, forKey: .shelved) ?? [:]
        var mixed: [BoardProfile: BoardLayout] = [:]
        var threePages: [(String, [BoardProfile: BoardLayout])] = [(auto, custom)]
        if let drafts {
            for (key, layouts) in drafts.sorted(by: { $0.key < $1.key }) {
                if BoardPreset(rawValue: key) == .allInOne { mixed = layouts }
                else if key != auto { threePages.append((key, layouts)) }
            }
        } else if BoardPreset(rawValue: storedPreset) == .allInOne {
            mixed = custom; threePages = []
        } else {
            threePages = [(storedPreset, custom)]
        }
        // 正在用的那套排第一；没在用旧比例预设时三页自己的草稿排第一。
        let active = BoardPreset(rawValue: storedPreset) == .allInOne ? auto : storedPreset
        threePages = threePages.filter { $0.0 == active } + threePages.filter { $0.0 != active }
        custom = [:]
        for (_, layouts) in threePages {
            for (profile, layout) in layouts.sorted(by: { $0.key.rawValue < $1.key.rawValue }) {
                if custom[profile] == nil { custom[profile] = layout }
                else if custom[profile] != layout, !(shelved[profile] ?? []).contains(layout) {
                    shelved[profile, default: []].append(layout)
                }
            }
        }
        self.custom = custom
        self.shelved = shelved.isEmpty ? nil : shelved
        presetDrafts = mixed.isEmpty ? [:] : [.allInOne: mixed]
    }
}

/// 分享使用新的编辑限制；本机存档只查几何有效性，保留旧版本允许的内容。
enum BoardDocument {
    static let maxPages = 16
    static let maxTitleCharacters = 120
    static let importMaxBytes = 1 << 20
    static let storageMaxBytes = 8 << 20

    private static let storageKey = "boardLayout"

    static func restore(from backend: SettingsBackend) -> BoardSettings? {
        guard let code = backend.object(forKey: storageKey) as? String else { return nil }
        return BoardSettings(code: code, maxBytes: storageMaxBytes)
    }

    @discardableResult
    static func save(_ settings: BoardSettings, to backend: SettingsBackend) -> Bool {
        guard let code = settings.code(), BoardSettings(code: code, maxBytes: storageMaxBytes) == settings else { return false }
        backend.set(code, forKey: storageKey)
        return true
    }
}

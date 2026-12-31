import SwiftUI

/// 翻页：和换歌同一套做法（`MusicFlow.swift`），画面只由每一页的比重决定，比重加起来总是 1，由 `Motion.big` 带动。
/// 旧页的字先逐行翻走，圆环、封面、卡片、时钟这些两页都有的东西再走过去，到位后新页的字才翻出来，所以路上不压字。
/// 比重只剩一页时，画的就是那一页原来的样子，没有任何逐帧重画。

// MARK: - 比重

struct PageWeights: VectorArithmetic {
    var w: [String: Double] = [:]
    static let zero = PageWeights()
    static func only(_ id: String) -> PageWeights { PageWeights(w: [id: 1]) }
    static func + (a: Self, b: Self) -> Self { PageWeights(w: a.w.merging(b.w, uniquingKeysWith: +)) }
    static func - (a: Self, b: Self) -> Self { PageWeights(w: a.w.merging(b.w.mapValues { -$0 }, uniquingKeysWith: +)) }
    static func == (a: Self, b: Self) -> Bool { Set(a.w.keys).union(b.w.keys).allSatisfy { a[$0] == b[$0] } }
    mutating func scale(by k: Double) { for i in w.keys { w[i]! *= k } }
    var magnitudeSquared: Double { w.values.reduce(0) { $0 + $1 * $1 } }
    subscript(_ id: String) -> Double { w[id] ?? 0 }
}

/// 一页在翻页时怎么算。
struct PageFace: Equatable {
    let id: String
    let role: BoardPageRole
    /// 三个主页面整屏一起变；加了别的积木的页（混搭页）每块积木各走各的。
    var staged = true
    /// 有音乐积木：底色跟封面走，奶黄、淡粉主题下用白那套颜色。
    var music = false
    var blocks: [PageBlock] = []
    /// 这一页有哪几张卡片。
    var topics: [String] = []
}
/// 混搭页里的一块积木。两页里 `look` 一样、大小也一样，就是同一块：整块留着走过去，里面的字不翻。
struct PageBlock: Equatable {
    struct Look: Equatable { var kind: WidgetKind, config: WidgetConfig, surface: WidgetSurface, near: [String] }
    var look: Look
    var slot: GridSlot
}
/// 留着的那一块在这一页里怎么画。
struct BlockHold: Equatable {
    struct Stop: Equatable { var slot: GridSlot, share: Double }
    /// 有这块的几页加起来占多少：满 1 就原样画，不到 1 是正翻去没有它的页。
    var weight: Double
    /// 几页里只画一份。
    var shown: Bool
    var stops: [Stop]
    var whole: Bool { weight > 0.999 }
}

/// 这一刻画哪几页、各占多少。
struct PageCast: Equatable {
    struct Part: Equatable { var face: PageFace; var weight: Double }
    /// 整屏一起变的几页（音乐、额度、消费各最多一页），比重已折成合计 1。
    var stage: [Part] = []
    /// 混搭页。`fade` 时是盖在上面淡入淡出的页，`weight` 是不透明度。
    var tops: [Part] = []
    /// `stage` 那几页一共占多少。
    var group = 1.0
    /// 减弱动态效果：只淡入淡出。
    var fade = false
    /// 有混搭页在里面：底色、卡片、会走的东西分层画。
    var split = false
    var holds: [String: [Int: BlockHold]] = [:]
    /// 不止一页有的内容：这些卡片自己找自己，剩下的按先后配对。按全部页算，中途改主意去第三页时配对不变。
    var topics: Set<String> = []
    var moving: Bool { stage.count + tops.count > 1 }

    static let tail = 0.008
    /// 走的那段：旧字收完才动，新字出来以前到位。
    static func pull(_ w: Double) -> Double { smooth((w - 0.26) / 0.48) + 0.001 * max(0, w) }

    /// `recent`：最近翻到的在最后。
    init(_ weights: PageWeights, pages: [PageFace], recent: [String], current: String, crossfade: Bool = false) {
        var live = recent.compactMap { id in pages.first { $0.id == id } }.filter { weights[$0.id] > Self.tail }
        if let full = live.first(where: { weights[$0.id] > 1 - Self.tail }) { live = [full] }
        if live.isEmpty, let page = pages.first(where: { $0.id == current }) ?? pages.first { live = [page] }
        fade = crossfade && live.count > 1
        split = !fade && live.count > 1 && (live.contains { !$0.staged } || Set(live.map(\.role)).count < live.count)
        // 分层画时按页的先后排，中途改主意翻回去，谁上谁下不变。
        if split { live = pages.filter { p in live.contains { $0.id == p.id } } }
        let sum = live.count == 1 ? 1 : live.reduce(0) { $0 + weights[$1.id] }
        for f in live {
            let part = Part(face: f, weight: live.count == 1 ? 1 : split ? weights[f.id] / sum : weights[f.id])
            if f.staged, !fade, !stage.contains(where: { $0.face.role == f.role }) { stage.append(part) } else { tops.append(part) }
        }
        if fade {
            var under = 0.0
            for i in tops.indices { under += tops[i].weight; tops[i].weight /= under }
        }
        let base = stage.reduce(0) { $0 + $1.weight }
        group = split ? base : 1
        if base > 0 { for i in stage.indices { stage[i].weight /= base } }
        if split {
            holds = Self.held(tops)
            var seen: Set<String> = []
            for p in pages { for t in Set(p.topics) where !seen.insert(t).inserted { topics.insert(t) } }
        }
    }

    /// 一页的实际比重。
    func weight(_ p: Part) -> Double { split && stage.contains { $0.face.id == p.face.id } ? p.weight * group : p.weight }
    /// 混搭页里一块积木的比重；那份不画就是 nil。
    func weight(_ p: Part, block: Int) -> Double? {
        guard let h = holds[p.face.id]?[block] else { return p.weight }
        return h.shown ? h.weight : nil
    }

    /// 找出几页里同一块的积木。路上会和别的留着的积木撞上的不算，照旧翻走再翻进来。
    private static func held(_ parts: [Part]) -> [String: [Int: BlockHold]] {
        struct Member { var part: Int, block: Int }
        var groups: [[Member]] = []
        for (n, p) in parts.enumerated() {
            for (i, b) in p.face.blocks.enumerated() {
                let same = groups.indices.first { g in
                    let first = groups[g][0], q = parts[first.part].face, o = q.blocks[first.block]
                    return !groups[g].contains { $0.part == n } && q.music == p.face.music && o.look == b.look && o.slot.colSpan == b.slot.colSpan && o.slot.rowSpan == b.slot.rowSpan
                        && (b.look.kind != .musicCover || o.slot == b.slot)
                }
                if let same { groups[same].append(Member(part: n, block: i)) } else { groups.append([Member(part: n, block: i)]) }
            }
        }
        groups.removeAll { $0.count < 2 }
        let slots = groups.map { g in g.map { parts[$0.part].face.blocks[$0.block].slot } }
        let paths = slots.map { s in s.dropFirst().reduce(s[0]) { $0.hull($1) } }
        var out: [String: [Int: BlockHold]] = [:]
        for (g, members) in groups.enumerated() {
            let still = slots[g].allSatisfy { $0 == slots[g][0] }
            if !still, paths.indices.contains(where: { $0 != g && paths[$0].touches(paths[g]) }) { continue }
            let pulls = members.map { pull(parts[$0.part].weight) }, all = pulls.reduce(0, +)
            let stops = zip(slots[g], pulls).map { BlockHold.Stop(slot: $0, share: $1 / all) }
            let weight = min(1, members.reduce(0) { $0 + parts[$1.part].weight })
            for (i, m) in members.enumerated() { out[parts[m.part].face.id, default: [:]][m.block] = BlockHold(weight: weight, shown: i == 0, stops: stops) }
        }
        return out
    }
}
private extension GridSlot {
    func hull(_ o: GridSlot) -> GridSlot {
        let c = min(col, o.col), r = min(row, o.row)
        return GridSlot(col: c, row: r, colSpan: max(col + colSpan, o.col + o.colSpan) - c, rowSpan: max(row + rowSpan, o.row + o.rowSpan) - r)
    }
    func touches(_ o: GridSlot) -> Bool { col < o.col + o.colSpan && o.col < col + colSpan && row < o.row + o.rowSpan && o.row < row + rowSpan }
}

/// 页里的东西照这个决定自己露出多少。
struct PageFlow: Equatable {
    enum Mode { case rest, staged }
    enum Layer { case page, ground }
    var mode = Mode.rest
    var weight = 1.0
    var page = ""
    /// 混搭页：每块积木各报各的；三个主页面整页一起算，`block` 一直是 -1。
    var loose = false
    var block = -1
    /// 有混搭页参与：底色由外层单独画。
    var split = false
    /// `ground`：这一份只画底色。
    var layer = Layer.page
    var holds: [Int: BlockHold] = [:]
    var staged: Bool { mode == .staged }
    /// 字露出多少：走的那页先收完，来的那页等东西到位才出来。
    var text: Double { staged ? Self.text(weight) : 1 }
    static func text(_ w: Double) -> Double { smooth((w - 0.70) / 0.26) }

    /// 混搭页里第 `i` 块积木用的那一份：留着的积木按几页合起来的比重算。
    func inside(_ i: Int) -> PageFlow {
        var f = self
        if loose { f.block = i }
        f.holds = [:]
        if let h = holds[i] { f.weight = h.weight; if h.whole { f.mode = .rest } }
        return f
    }
}
private struct PageFlowKey: EnvironmentKey { static let defaultValue = PageFlow() }
/// 离屏逐帧出图时直接指定比重。
private struct PageProbeKey: EnvironmentKey { static let defaultValue: PageWeights? = nil }
extension EnvironmentValues {
    var pageFlow: PageFlow { get { self[PageFlowKey.self] } set { self[PageFlowKey.self] = newValue } }
    var pageProbe: PageWeights? { get { self[PageProbeKey.self] } set { self[PageProbeKey.self] = newValue } }
}

// MARK: - 会走的东西

struct RingLook: Equatable {
    var line: CGFloat, fraction: Double
    var a: Color, b: Color
    /// 判断额度是不是重置了：同一项、用量掉下来、下次重置时间往后挪。
    var card = "", used: Double? = nil, resetsAt: Date? = nil
    var missing = false

    static func wasReset(_ old: RingLook, _ new: RingLook) -> Bool { QuotaReset.happened(used: (old.used, new.used), at: (old.resetsAt, new.resetsAt)) }
}
enum QuotaReset {
    static func happened(used: (Double?, Double?), at: (Date?, Date?)) -> Bool {
        guard let u0 = used.0, let u1 = used.1, let t0 = at.0, let t1 = at.1 else { return false }
        return u1 < u0 - 0.5 && t1.timeIntervalSince(t0) > 600
    }
}

struct FlowSpot {
    enum Key: Hashable { case cover, sky, clock, date, today, todayLabel, name(String), number(String), total, ring(String, Int), segments, panel(Int), block }
    enum Ink {
        case text(Text)
        case figure(Figure, HorizontalAlignment, stretch: CGFloat = 1)
        case ring(RingLook)
        case segments([Segment], line: CGFloat)
        case cover(NSImage?, radius: CGFloat, square: Bool, dimmed: Bool, glow: Color)
        case sky(Date)
        case panel(CGFloat)
        /// 这块一路上会经过的整片地方，相对它现在的左上角。
        case block(CGRect)
    }
    struct Segment { var name: String; var start: Double, length: Double; var colors: (Color, Color) }
    var frame: Anchor<CGRect>
    var ink: Ink
}
struct SpotID: Hashable { var page: String, key: FlowSpot.Key, block = -1 }
struct FlowSpotKey: PreferenceKey {
    static let defaultValue: [SpotID: FlowSpot] = [:]
    static func reduce(value: inout [SpotID: FlowSpot], nextValue: () -> [SpotID: FlowSpot]) { value.merge(nextValue()) { a, _ in a } }
}

private struct Spot: ViewModifier {
    let key: FlowSpot.Key, ink: FlowSpot.Ink
    @Environment(\.pageFlow) private var flow
    func body(content: Content) -> some View {
        content.opacity(flow.staged && key != .sky ? 0 : 1)
            .anchorPreference(key: FlowSpotKey.self, value: .bounds) { [SpotID(page: flow.page, key: key, block: flow.block): FlowSpot(frame: $0, ink: ink)] }
    }
}
private struct PageText: ViewModifier {
    @Environment(\.pageFlow) private var flow
    func body(content: Content) -> some View {
        if flow.staged {
            content.modifier(Flip(show: flow.text, up: false))
                .background { if PageAudit.on { GeometryReader { PageAudit.see(.fixed, $0.frame(in: .named(PageAudit.space)), show: flow.text) } } }.transition(.identity)
        } else { content.transition(.identity) }
    }
}
private struct PageGrow: ViewModifier {
    let x: Bool, y: Bool, anchor: UnitPoint
    @Environment(\.pageFlow) private var flow
    func body(content: Content) -> some View {
        // 停着时连 1 倍缩放也不挂：挂了系统就不再把边对齐到整像素。
        if flow.staged { content.scaleEffect(x: x ? max(0.0001, flow.text) : 1, y: y ? max(0.0001, flow.text) : 1, anchor: anchor).transition(.identity) } else { content.transition(.identity) }
    }
}
private struct PageBack: ViewModifier {
    @Environment(\.pageFlow) private var flow
    func body(content: Content) -> some View { content.opacity(flow.staged && flow.layer != .ground ? 0 : 1) }
}
private struct PageGround: ViewModifier {
    @Environment(\.pageFlow) private var flow
    func body(content: Content) -> some View { content.opacity(flow.split && flow.layer != .ground ? 0 : 1) }
}
/// 混搭页里的一块积木：两页都有同样的一块时只画一份，从一处走到另一处。
struct HeldBlock: ViewModifier {
    let index: Int, rect: CGRect
    let frame: (GridSlot) -> CGRect
    @Environment(\.pageFlow) private var flow
    @Environment(\.songFlow) private var song
    func body(content: Content) -> some View {
        let mine = flow.inside(index), hold = flow.holds[index]
        var tune = song
        if hold != nil { tune.page = mine.text }
        let at = hold.map { h in h.stops.reduce(CGPoint.zero) { p, s in let f = frame(s.slot); return CGPoint(x: p.x + f.minX * s.share, y: p.y + f.minY * s.share) } }
        let home = hold == nil ? .zero : self.home
        let path = (hold?.stops ?? []).map { CGRect(origin: frame($0.slot).origin, size: rect.size) }.reduce(CGRect.null) { $0.union($1) }.offsetBy(dx: -(at?.x ?? 0), dy: -(at?.y ?? 0))
        return content.environment(\.pageFlow, mine).environment(\.songFlow, tune)
            .background { if PageAudit.on, let hold, hold.shown, hold.whole { GeometryReader { PageAudit.see(.moving, $0.frame(in: .named(PageAudit.space)), show: 1, name: "block \(index)") } } }
            .opacity(hold?.shown == false ? 0 : 1)
            // 报出这块占着哪里；里面的东西各自报各自的，不能盖掉。
            .transformAnchorPreference(key: FlowSpotKey.self, value: .bounds) { $0[SpotID(page: flow.page, key: .block, block: index)] = FlowSpot(frame: $1, ink: .block(path)) }
            .offset(x: (at?.x ?? 0) - home.x, y: (at?.y ?? 0) - home.y)
    }
    private var home: CGPoint { rect.origin }
}
extension View {
    /// 翻页时这样东西由 `PageTravel` 画：两页都有就走过去，只有一页有就原地翻出来或长出来。
    func flowSpot(_ key: FlowSpot.Key, _ ink: FlowSpot.Ink) -> some View { modifier(Spot(key: key, ink: ink)) }
    /// 一行字：翻页时在自己这一行里翻走、翻进来。
    func pageText() -> some View { modifier(PageText()) }
    /// 小牌、胶囊、图标：从小变大。
    func pagePop() -> some View { modifier(PageGrow(x: true, y: true, anchor: .center)) }
    /// 横条从左长出来；柱子从底长起来。
    func pageBar() -> some View { modifier(PageGrow(x: true, y: false, anchor: .leading)) }
    func pageRise() -> some View { modifier(PageGrow(x: false, y: true, anchor: .bottom)) }
    /// 页面底色、卡片底板：翻页时由外层画。
    func pageBack() -> some View { modifier(PageBack()) }
    /// 音乐页跟着封面走的底色：和混搭页互翻时由外层画。
    func pageGround() -> some View { modifier(PageGround()) }
}

/// 给逐帧测量用（scripts/motion-reel）：把这一帧的字、圆环、封面在哪报出来，好量它们最近时隔多远。平时关着。
enum PageAudit {
    enum Kind { case fixed, moving, ring(CGFloat), cover }
    struct Item { var kind: Kind, box: CGRect, name = "", home = CGRect.zero }
    static let space = "page-stage"
    nonisolated(unsafe) static var on = false
    nonisolated(unsafe) static var items: [Item] = []
    /// 翻进来的字只露出下半截；行高里上下的空白不算字。
    static func note(_ kind: Kind, _ r: CGRect, show: Double = 1, _ name: String = "") {
        guard on, show > 0.02, r.width > 1 else { return }
        switch kind { case .ring, .cover: items.append(Item(kind: kind, box: r, name: name)); return; default: break }
        let ink = r.insetBy(dx: 0, dy: r.height * 0.17)
        let top = show < 1 ? min(r.maxY - 1, ink.minY + (1 - show) * r.height * 1.05) : ink.minY, bottom = show < 1 ? min(r.maxY, top + ink.height) : ink.maxY
        items.append(Item(kind: kind, box: CGRect(x: ink.minX, y: top, width: ink.width, height: bottom - top), name: name, home: r))
    }
    static func see(_ kind: Kind, _ r: CGRect, show: Double, name: String = "") -> Color { note(kind, r, show: show, name); return .clear }
}

// MARK: - 舞台

struct PageFlowStage<Content: View, Back: View>: View {
    let pages: [PageFace]
    let current: String
    let size: CGSize
    @ViewBuilder let content: (String) -> Content
    @ViewBuilder let back: (String) -> Back
    @Environment(\.motion) private var motion
    @Environment(\.pageProbe) private var probe
    @Environment(\.colorScheme) private var outer
    @SwiftUI.State private var weights = PageWeights()
    @SwiftUI.State private var recent: [String] = []
    @SwiftUI.State private var round = 0

    var body: some View {
        Frames(weights: probe ?? (weights.w.isEmpty ? .only(current) : weights)) { w in
            draw(PageCast(w, pages: pages, recent: order(w), current: current, crossfade: motion == .gentle))
        }
        .onChange(of: current, initial: true) { old, new in turn(old, new) }
    }

    private func order(_ w: PageWeights) -> [String] {
        let known = probe != nil || recent.isEmpty ? pages.map(\.id).filter { $0 != current } + [current] : recent
        return known
    }

    private func turn(_ old: String, _ new: String) {
        recent.removeAll { $0 == new }
        recent.append(new)
        round += 1
        let mine = round
        guard old != new, motion != .still, !MotionGate.quiet else { weights = .only(new); recent = [new]; return }
        if weights.w.isEmpty { weights = .only(old) }
        withAnimation(motion == .full ? Motion.big : .easeOut(duration: 0.25), completionCriteria: .removed) { weights = .only(new) } completion: {
            if round == mine { recent = [new] }
        }
    }

    private func draw(_ cast: PageCast) -> some View {
        let music = cast.stage.first { $0.face.role == .music }, away = 1 - (music?.weight ?? 0)
        let staged = cast.stage.count > 1 && !cast.split, mode: PageFlow.Mode = staged || cast.split ? .staged : .rest
        return ZStack {
            if staged {
                // 额度、消费的底色先垫好，音乐页的底收小时露出来的就是它。
                backs(cast, cast.stage.filter { $0.face.role != .music })
            }
            ForEach(cast.stage.filter { $0.face.role == .music }, id: \.face.id) { p in
                host(p, cast, mode).modifier(MusicWindow(away: staged ? away : 0, size: size)).transition(.identity)
            }
            ZStack {
                ForEach(cast.stage.filter { $0.face.role != .music }, id: \.face.id) { p in host(p, cast, mode).transition(.identity) }
            }
            .backgroundPreferenceValue(FlowSpotKey.self) { spots in
                if staged { travel(cast, spots, .panels) }
            }
            ForEach(cast.tops, id: \.face.id) { p in host(p, cast, mode).opacity(cast.fade ? p.weight : 1).transition(.identity) }
        }
        .frame(width: size.width, height: size.height)
        .backgroundPreferenceValue(FlowSpotKey.self) { spots in
            if cast.split { ZStack { grounds(cast); travel(cast, spots, .panels) }.transition(.identity) }
        }
        .coordinateSpace(.named(PageAudit.space))
        .overlayPreferenceValue(FlowSpotKey.self) { spots in
            GeometryReader { g in
                ZStack(alignment: .topLeading) {
                    ResetWash(rings: cast.moving ? [] : ResetWash.rings(spots, g), size: size)
                    if staged || cast.split { PageTravel(cast: cast, spots: spots, proxy: g, size: size, layer: .front).transition(.identity) }
                }
            }
            .allowsHitTesting(false)
        }
        .clipped()
    }

    private func travel(_ cast: PageCast, _ spots: [SpotID: FlowSpot], _ layer: PageTravel.Layer) -> some View {
        GeometryReader { PageTravel(cast: cast, spots: spots, proxy: $0, size: size, layer: layer) }.transition(.identity)
    }

    private func scheme(_ f: PageFace) -> ColorScheme { T.palette.pageScheme(music: f.music, else: outer) }

    /// 几页的底色叠成一张，按比重匀开。
    private func backs(_ cast: PageCast, _ parts: [PageCast.Part]) -> some View {
        ForEach(Array(parts.enumerated()), id: \.element.face.id) { i, p in
            back(p.face.id).environment(\.colorScheme, scheme(p.face)).opacity(Self.over(parts, i)).transition(.identity)
        }
    }
    private static func over(_ parts: [PageCast.Part], _ i: Int) -> Double { i == 0 ? 1 : parts[i].weight / max(0.0001, parts[...i].reduce(0) { $0 + $1.weight }) }

    /// 有混搭页时的底色：跟封面走的在上面收成圆，露出底下的主题底色。
    private func grounds(_ cast: PageCast) -> some View {
        let parts = (cast.stage + cast.tops).map { PageCast.Part(face: $0.face, weight: cast.weight($0)) }
        let music = parts.filter(\.face.music), plain = parts.filter { !$0.face.music }
        return ZStack {
            backs(cast, plain)
            if !music.isEmpty {
                ZStack {
                    ForEach(Array(music.enumerated()), id: \.element.face.id) { i, p in
                        content(p.face.id)
                            .environment(\.pageFlow, PageFlow(mode: .staged, weight: p.weight, page: "ground", split: true, layer: .ground))
                            .environment(\.colorScheme, scheme(p.face)).opacity(Self.over(music, i)).transition(.identity)
                    }
                }
                .modifier(MusicWindow(away: plain.reduce(0) { $0 + $1.weight }, size: size)).transition(.identity)
            }
        }
        .allowsHitTesting(false).accessibilityHidden(true)
    }

    private func host(_ p: PageCast.Part, _ cast: PageCast, _ mode: PageFlow.Mode) -> some View {
        content(p.face.id).environment(\.pageFlow, PageFlow(mode: mode, weight: cast.weight(p), page: p.face.id, loose: !p.face.staged, split: cast.split, holds: cast.holds[p.face.id] ?? [:]))
            .environment(\.colorScheme, scheme(p.face))
    }

    private struct Frames<Inner: View>: View, Animatable {
        var weights: PageWeights
        let content: (PageWeights) -> Inner
        var animatableData: PageWeights { get { weights } set { weights = newValue } }
        var body: some View { content(weights) }
    }
}

/// 音乐页（或整屏时钟）的画面收成一个圆，露出底下的额度、消费页。圆心在封面中间。
private struct MusicWindow: ViewModifier {
    let away: Double, size: CGSize
    /// 圆心，里外两圈半径：里圈以内全是音乐页的底，外圈以外全是底下那页。
    static func disc(_ away: Double, _ size: CGSize) -> (center: CGPoint, from: CGFloat, to: CGFloat) {
        let c = CGPoint(x: size.width > size.height ? size.height / 2 : size.width / 2, y: size.width > size.height ? size.height / 2 : size.height * 0.3)
        let reach = hypot(max(c.x, size.width - c.x), max(c.y, size.height - c.y)), soft = min(430, reach * 0.3)
        let r = (reach + soft) * (1 - smooth((away - 0.22) / 0.5))
        return (c, max(0, r - min(soft, r)), max(0.1, r))
    }
    func body(content: Content) -> some View {
        if away > 0 {
            content.mask {
                GeometryReader { _ in
                    let (c, from, to) = Self.disc(away, size)
                    RadialGradient(stops: (0...6).map { .init(color: .black.opacity(1 - smooth(Double($0) / 6)), location: Double($0) / 6) },
                                   center: UnitPoint(x: c.x / size.width, y: c.y / size.height), startRadius: from, endRadius: to)
                }
            }.transition(.identity)
        } else { content.transition(.identity) }
    }
}

// MARK: - 路上怎么画

private func mix(_ a: CGPoint, _ b: CGPoint, _ k: Double) -> CGPoint { CGPoint(x: blend(a.x, b.x, k), y: blend(a.y, b.y, k)) }
private func mix(_ a: CGRect, _ b: CGRect, _ k: Double) -> CGRect {
    CGRect(x: blend(a.minX, b.minX, k), y: blend(a.minY, b.minY, k), width: blend(a.width, b.width, k), height: blend(a.height, b.height, k))
}
private func blended(_ a: CGFloat, _ b: CGFloat, _ k: Double) -> CGFloat { blend(a, b, k) }
private func mix(_ a: Color, _ b: Color, _ k: Double) -> Color {
    guard let x = NSColor(a).usingColorSpace(.sRGB), let y = NSColor(b).usingColorSpace(.sRGB) else { return b }
    return Color(nsColor: x.blended(withFraction: k, of: y) ?? y)
}
private extension CGRect { var middle: CGPoint { CGPoint(x: midX, y: midY) } }

struct PageTravel: View {
    enum Layer { case panels, front }
    let cast: PageCast
    let spots: [SpotID: FlowSpot]
    let proxy: GeometryProxy
    let size: CGSize
    let layer: Layer
    @Environment(\.colorScheme) private var outer

    private var landscape: Bool { size.width > size.height }
    private var wide: Bool { size.width / size.height > 2.6 }

    var body: some View {
        switch layer {
        case .panels: cast.split ? AnyView(slabs) : AnyView(panels)
        case .front: if cast.split { mixed } else { front }
        }
    }

    // 三页的比重

    private func part(_ r: BoardPageRole) -> PageCast.Part? { cast.stage.first { $0.face.role == r } }
    private var m: Double { part(.music)?.weight ?? 0 }
    private var c: Double { part(.cost)?.weight ?? 0 }
    private var q: Double { part(.quota)?.weight ?? 0 }
    /// 离开音乐页多远。
    private var u: Double { 1 - m }
    /// 额度到消费走了多少。
    private var s: Double { c / max(0.0001, q + c) }

    private func spot(_ r: BoardPageRole, _ k: FlowSpot.Key) -> (CGRect, FlowSpot.Ink)? {
        part(r).flatMap { spots[SpotID(page: $0.face.id, key: k)] }.map { (proxy[$0.frame], $0.ink) }
    }
    private func all(_ r: BoardPageRole) -> [(FlowSpot.Key, CGRect, FlowSpot.Ink)] {
        guard let id = part(r)?.face.id else { return [] }
        return spots.filter { $0.key.page == id }.map { ($0.key.key, proxy[$0.value.frame], $0.value.ink) }
    }

    // MARK: 卡片底板

    private static func sorted(_ r: [CGRect]) -> [CGRect] { r.sorted { (($0.minY / 40).rounded(), $0.minX) < (($1.minY / 40).rounded(), $1.minX) } }

    /// 额度、消费两页的卡片各是哪种内容：看圆环落在哪张里。
    private var stageTopics: [String] {
        let quota = Self.sorted(all(.quota).compactMap { k, f, _ in if case .panel = k { f } else { nil } }), cost = Self.sorted(all(.cost).compactMap { k, f, _ in if case .panel = k { f } else { nil } })
        let rings = all(.quota).compactMap { k, f, _ -> (String, CGPoint)? in if case .ring(let p, 0) = k { (p, f.middle) } else { nil } }, total = spot(.cost, .segments)?.0.middle
        return (0..<max(quota.count, cost.count)).map { i in
            if quota.indices.contains(i) { return rings.first { quota[i].contains($0.1) }?.0 ?? "" }
            return (total.map(cost[i].contains) ?? false ? WidgetKind.costOverview : .costDetail).rawValue
        }
    }

    /// 额度、消费的卡片此刻在哪；从音乐页来时从屏幕外滑进来。
    private var stagePieces: [Piece] {
        func list(_ r: BoardPageRole) -> [CGRect] { Self.sorted(all(r).compactMap { k, f, _ in if case .panel = k { f } else { nil } }) }
        let pairs = Self.pieces(list(.quota), list(.cost)), t = smooth((s - 0.05) / 0.62)
        return pairs.enumerated().map { i, p in
            var out = Self.between(p.from, p.to, t)
            if m > 0 {
                let away = 1 - smooth((u - 0.24 - 0.02 * Double(i)) / 0.42)
                out.shift(landscape ? away * (size.width + 40 - pairs.map(\.from.rect.minX).min()!) : 0, landscape ? 0 : away * (size.height + 40 - out.rect.minY))
            }
            return out
        }
    }

    private var panels: some View { Slab(pieces: stagePieces, music: 0) }

    /// 把几块卡片画成一张：投影和描边按合起来的轮廓算，拼着的地方看不出缝。
    private struct Slab: View {
        let pieces: [Piece]
        /// 音乐页那套颜色占多少。
        let music: Double
        var body: some View {
            Canvas { ctx, _ in
                guard !pieces.isEmpty else { return }
                let shapes = pieces.map(\.path), whole = shapes.dropFirst().reduce(shapes[0]) { $0.union($1) }
                let base = T.palette.plain(music: false), other = T.palette.plain(music: true)
                func tint(_ k: KeyPath<Palette, Color>) -> Color { base == other ? base[keyPath: k] : mix(base[keyPath: k], other[keyPath: k], music) }
                var back = ctx
                back.addFilter(.shadow(color: .black.opacity(blend(base.panelShadow, other.panelShadow, music)), radius: 18, y: 6))
                back.drawLayer { c in
                    for (p, path) in zip(pieces, shapes) {
                        c.fill(path, with: .linearGradient(Gradient(colors: [tint(\.panelTop), tint(\.panelBottom)]), startPoint: CGPoint(x: 0, y: p.top), endPoint: CGPoint(x: 0, y: p.bottom)))
                    }
                }
                var edge = ctx
                edge.clip(to: whole)
                let top = pieces.map(\.top).min()!, bottom = pieces.map(\.bottom).max()!, ink = tint(\.ink), k = base.inkScale
                edge.stroke(whole, with: .linearGradient(Gradient(colors: [ink.opacity(0.13 * k), ink.opacity(0.03 * k)]), startPoint: CGPoint(x: 0, y: top), endPoint: CGPoint(x: 0, y: bottom)), lineWidth: 2)
            }
        }
    }

    struct Piece: Equatable {
        var rect: CGRect, corners: [CGFloat], top: CGFloat, bottom: CGFloat
        /// 压在封面投影上面多少。
        var over = 0.0
        init(rect: CGRect, corners: [CGFloat], top: CGFloat, bottom: CGFloat) { self.rect = rect; self.corners = corners; self.top = top; self.bottom = bottom }
        init(_ r: CGRect) { let k = min(32, r.width / 2, r.height / 2); self.init(rect: r, corners: [k, k, k, k], top: r.minY, bottom: r.maxY) }
        mutating func shift(_ x: CGFloat, _ y: CGFloat) { rect = rect.offsetBy(dx: x, dy: y); top += y; bottom += y }
        var path: Path { UnevenRoundedRectangle(topLeadingRadius: corners[0], bottomLeadingRadius: corners[3], bottomTrailingRadius: corners[2], topTrailingRadius: corners[1], style: .continuous).path(in: rect) }
    }
    static func between(_ a: Piece, _ b: Piece, _ t: Double) -> Piece {
        var out = Piece(rect: mix(a.rect, b.rect, t), corners: zip(a.corners, b.corners).map { blended($0, $1, t) }, top: blended(a.top, b.top, t), bottom: blended(a.bottom, b.bottom, t))
        out.over = blended(a.over, b.over, t)
        return out
    }
    static func pieces(_ a: [CGRect], _ b: [CGRect]) -> [(from: Piece, to: Piece)] { pieces(a.map { Piece($0) }, b.map { Piece($0) }) }
    /// 两页的卡片配对：第一张对第一张；数目不一样时，少的那边把后面那块切开，切口不带圆角，到位时看不出缝。
    static func pieces(_ a: [Piece], _ b: [Piece]) -> [(from: Piece, to: Piece)] {
        if a.isEmpty { return b.map { ($0, $0) } }
        if b.isEmpty { return a.map { ($0, $0) } }
        func fit(_ few: [Piece], like many: [Piece]) -> [Piece] {
            if few.count >= many.count { return Array(few.prefix(many.count)) }
            let keep = few.count - 1, whole = few[keep], last = whole.rect, k = whole.corners, tail = many[keep...].map(\.rect), n = CGFloat(tail.count)
            let across = abs(tail[tail.count - 1].midX - tail[0].midX) > abs(tail[tail.count - 1].midY - tail[0].midY)
            let cut = (0..<tail.count).map { i -> Piece in
                let first = i == 0, end = i == tail.count - 1, x = CGFloat(i), lap: CGFloat = end ? 0 : 1
                let r = across ? CGRect(x: last.minX + last.width / n * x, y: last.minY, width: last.width / n + lap, height: last.height)
                    : CGRect(x: last.minX, y: last.minY + last.height / n * x, width: last.width, height: last.height / n + lap)
                return Piece(rect: r, corners: across ? [first ? k[0] : 0, end ? k[1] : 0, end ? k[2] : 0, first ? k[3] : 0] : [first ? k[0] : 0, first ? k[1] : 0, end ? k[2] : 0, end ? k[3] : 0], top: whole.top, bottom: whole.bottom)
            }
            return few.prefix(keep) + cut
        }
        let n = max(a.count, b.count)
        let x = a.count == n ? a : fit(a, like: b), y = b.count == n ? b : fit(b, like: a)
        return zip(x, y).map { ($0, $1) }
    }

    /// 整屏时钟的大数字和日期在路上。浅色主题里它从天色走到亮底：压着天色的那部分是白字，压着亮底和卡片的那部分是深字，中途不发灰。
    @ViewBuilder private func bigTime(_ now: Date, shrink: Double, to: CGRect?, away: Double?, share: Double = 1, cards: [Piece]) -> some View {
        let clock = { (tone: Color?) in SkyClock(now: now, hint: nil, size: size, shrink: shrink, small: to.map { SmallClock(clock: $0) }, part: .numerals, tone: tone) }
        if !T.palette.isLight {
            clock(nil)
        } else if let away {
            let disc = MusicWindow.disc(away, size), wide = disc.to - disc.from
            let sky = GraphicsContext.Shading.radialGradient(Gradient(colors: [.black, .clear]), center: disc.center, startRadius: disc.from + wide * 0.18, endRadius: disc.from + wide * 0.28)
            let all = Path(CGRect(origin: .zero, size: size))
            clock(T.text).mask { Canvas { c, _ in
                c.fill(all, with: .color(.black))
                c.blendMode = .destinationOut; c.fill(all, with: sky)
                c.blendMode = .normal; for p in cards { c.fill(p.path, with: .color(.black)) }
            } }
            clock(.white).mask { Canvas { c, _ in
                c.fill(all, with: sky)
                c.blendMode = .destinationOut; for p in cards { c.fill(p.path, with: .color(.black)) }
            } }
        } else {
            clock(mix(.white, T.text, smooth((0.9 - share) / 0.15)))
        }
    }

    // MARK: 圆环

    struct Pose { var center = CGPoint.zero; var radius = 0.0, line = 0.0, start = 0.0, length = 0.0, track = 0.0, total = 0.0 }
    private struct Ring: Identifiable { var id: String; var order: Int; var look: RingLook; var fill: (Color, Color); var pose: Pose }

    private var ringLandings: [Ring] {
        let quota = all(.quota).compactMap { k, f, i -> (String, Int, CGRect, RingLook)? in
            if case .ring(let p, let n) = k, case .ring(let l) = i, !l.missing { (p, n, f, l) } else { nil }
        }.sorted { ($0.1 > 0 ? 1 : 0, ($0.2.midY / 40).rounded(), $0.2.midX, $0.1) < ($1.1 > 0 ? 1 : 0, ($1.2.midY / 40).rounded(), $1.2.midX, $1.1) }
        var total = CGRect.zero, line = 0.0, segments: [FlowSpot.Segment] = []
        if case let (f, .segments(list, l))? = spot(.cost, .segments) { total = f; line = l; segments = list }
        var out: [Ring] = [], names: [String] = []
        for (p, n, f, look) in quota {
            if n == 0 { names.append(p) }
            let order = names.firstIndex(of: p) ?? 0
            let seg = n == 0 ? segments.first { $0.name == p } : nil
            let a = Pose(center: f.middle, radius: f.width / 2, line: look.line, length: look.fraction, track: 1)
            var pose = a
            if !segments.isEmpty {
                // 等旧页的字翻完才动，新页的字翻出来以前停稳。
                let lag = 0.02 * Double(order), go = smooth((s - 0.22 - lag) / 0.48), grow = smooth((s - 0.40) / 0.32)
                pose.center = mix(a.center, total.middle, go)
                pose.radius = blend(a.radius, seg == nil ? min(a.radius, total.width / 2) : total.width / 2, grow)
                pose.line = seg == nil ? a.line * (1 - smooth(s / 0.42)) : blend(a.line, line, grow)
                pose.start = (seg.map(\.start) ?? 0) * go - Double(order) * go
                pose.length = blend(a.length, seg?.length ?? a.length, go)
                pose.track = 1 - smooth((s - 0.05) / 0.4); pose.total = seg == nil ? 0 : go
            } else if s > 0 { pose.line = a.line * (1 - smooth(s / 0.4)) }
            out.append(Ring(id: "\(p) \(n)", order: order, look: look, fill: seg?.colors ?? (look.a, look.b), pose: pose))
        }
        // 只在消费页有的那几家：在总环上自己长出来。
        for g in segments where !names.contains(g.name) {
            let show = quota.isEmpty && q == 0 ? 1 : smooth((s - 0.6) / 0.35)
            out.append(Ring(id: g.name, order: out.count, look: RingLook(line: line, fraction: g.length, a: g.colors.0, b: g.colors.1), fill: g.colors,
                            pose: Pose(center: total.middle, radius: total.width / 2, line: line * show, start: g.start, length: g.length * show, total: 1)))
        }
        return out
    }

    private static func ringDrift(_ progress: Double, order: Int) -> Double {
        smooth((progress - 0.32 - 0.02 * Double(order)) / 0.35)
    }

    private var rings: [Ring] {
        var out = ringLandings
        guard m > 0 else { return out }
        let cover = spot(.music, .cover)?.0
        for i in out.indices {
            let b = out[i].pose, o = Double(out[i].order)
            if let cover {
                // 先在封面外面缩成圆环大小，再滚到各自的位置。
                out[i].pose.center = mix(cover.middle, b.center, Self.ringDrift(u, order: out[i].order))
                out[i].pose.radius = blend(min(cover.width, cover.height) / 2 * 1.03 + 6 * o, b.radius, smooth(u / 0.36))
                out[i].pose.line = b.line * smooth((u - 0.05) / 0.35)
                out[i].pose.start = b.start - (0.9 + 0.35 * o) * (1 - smooth((u - 0.02) / 0.76))
                out[i].pose.length = blend(1, b.length, smooth((u - 0.30) / 0.44))
            } else {
                // 整屏时钟没有封面：数字收走以后，圆环在自己的位置上转着变粗。半径不变，免得扫过里面的数字。
                let grow = smooth((u - 0.46 - 0.03 * o) / 0.32)
                out[i].pose.length = b.length * grow; out[i].pose.line = b.line * grow
                out[i].pose.start = b.start - 0.5 * (1 - grow)
            }
            out[i].pose.track = b.track * smooth((u - 0.45) / 0.25)
        }
        return out
    }

    private struct RingDraw: View {
        let ring: Ring
        var body: some View {
            let p = ring.pose, d = max(0, p.radius * 2), len = min(1, max(0.001, p.length)), l = ring.look
            if p.line > 0.3, d > 1 {
                let _ = PageAudit.note(.ring(p.line), CGRect(x: p.center.x - d / 2, y: p.center.y - d / 2, width: d, height: d), "ring \(ring.id)")
                ZStack {
                    ArcRing(fraction: len, colors: (l.a, l.b), diameter: d, line: p.line, track: p.track, dot: 1 - p.total)
                        .rotationEffect(.degrees(360 * p.start))
                    if p.total > 0 {
                        // 只转弧线，渐变的方向不跟着转，和停着的总环一样。
                        Circle().trim(from: 0, to: len).rotation(.degrees(360 * p.start)).stroke(costFill(ring.fill), style: StrokeStyle(lineWidth: p.line, lineCap: .round))
                            .rotationEffect(.degrees(-90)).shadow(color: ring.fill.0.opacity(0.4 * p.total), radius: 9).opacity(p.total)
                    }
                }
                .frame(width: d, height: d)
                .position(p.center).transition(.identity)
            }
        }
    }

    // MARK: 前景

    private var front: some View {
        let rings = rings
        return ZStack(alignment: .topLeading) {
            if case let (f, .segments(_, line))? = spot(.cost, .segments) {
                let show = smooth((s - 0.6) / 0.3) * smooth((u - 0.5) / 0.25)
                Circle().stroke(T.ink(0.06 * show), lineWidth: line).frame(width: f.width, height: f.height).position(f.middle)
            }
            ForEach(rings.reversed()) { RingDraw(ring: $0) }
            coverCircle(into: rings.first?.pose)?.drawn()
            Canvas { ctx, _ in texts(ctx) }
            if m > 0 { Canvas { ctx, _ in musicDate(ctx) }.environment(\.colorScheme, scheme(music: true)) }
            if m > 0, spot(.music, .clock) == nil, case let (_, .sky(now))? = spot(.music, .sky) {
                let to = spot(.quota, .clock)?.0, other = spot(.cost, .clock)?.0
                let rect = to.flatMap { a in other.map { mix(a, $0, s) } } ?? to ?? other
                bigTime(now, shrink: smooth(u / 0.74), to: rect, away: u, cards: stagePieces)
            }
        }
        .frame(width: size.width, height: size.height, alignment: .topLeading)
    }

    private struct Cover {
        var at: CGPoint, size: CGSize, round: CGFloat, lead: CGFloat
        var art: NSImage?, dimmed: Bool, glow: Color, line: Double
        init?(_ f: CGRect, _ ink: FlowSpot.Ink) {
            guard case .cover(let art, let radius, let square, let dimmed, let glow) = ink else { return nil }
            at = f.middle; size = f.size; round = radius; lead = square ? 0 : radius; line = square ? 0 : 0.10
            self.art = art; self.dimmed = dimmed; self.glow = glow
        }
        @ViewBuilder func drawn(shade: Bool = true) -> some View {
            if size.width > 1 {
                let _ = PageAudit.note(.cover, CGRect(x: at.x - size.width / 2, y: at.y - size.height / 2, width: size.width, height: size.height))
                CoverPicture(art: art, size: size, round: round, lead: lead, dimmed: dimmed, glow: glow, line: line, shade: shade).position(at)
                    .environment(\.colorScheme, T.palette.pageScheme(music: true, else: .dark))
            }
        }
    }
    /// 音乐页的封面离开时缩成圆，落到第一家圆环里。
    private func coverCircle(into ring: Pose?) -> Cover? {
        guard let (f, ink) = spot(.music, .cover), var c = Cover(f, ink) else { return nil }
        let hole = ring.map { max(20, $0.radius * 1.3) } ?? 120
        let k = smooth(u / 0.36), gone = 1 - smooth((u - 0.36) / 0.34)
        let w = blend(f.width, hole, k) * gone, h = blend(f.height, hole, k) * gone
        c.round = blend(c.round, min(w, h) / 2, smooth(u / 0.3)); c.lead = blend(c.lead, min(w, h) / 2, smooth(u / 0.3))
        c.size = CGSize(width: w, height: h); c.at = ring?.center ?? c.at
        return c
    }

    // MARK: 字

    private func texts(_ ctx: GraphicsContext) {
        let veil = cast.split ? PageFlow.text(cast.group) : 1
        func put(_ a: FlowSpot.Ink, _ b: FlowSpot.Ink, _ p: Double, in box: CGRect, show: Double, pop: Bool = false, name: String) { Self.write(ctx, a, b, p, in: box, show: show * veil, pop: pop, name: name) }
        let quota = all(.quota), cost = all(.cost), here = PageFlow.text(q + c)
        // 额度、消费两页都有的：名字、今天、时间日期，直接走过去。
        for (k, f, ink) in quota {
            if cast.split, k == .clock { continue }
            switch k {
            case .clock, .date, .today, .todayLabel, .name:
                let show = k == .clock && spot(.music, .clock) != nil ? 0 : k == .clock && m > 0 && spot(.music, .sky) != nil ? 0 : here
                if let (g, other) = spot(.cost, k) {
                    if isName(k) {
                        // 圆环滚到一起时要从名字那几行穿过去：名字不走，在旧处翻走、在新处翻进来。
                        put(ink, ink, 1, in: f, show: PageFlow.text(q), name: "\(k)"); put(other, other, 1, in: g, show: PageFlow.text(c), name: "\(k)")
                        continue
                    }
                    let t = k == .todayLabel ? smooth((s - 0.04) / 0.36) : smooth((s - 0.22) / 0.48)
                    put(ink, other, s, in: mix(f, g, t), show: show, name: "\(k)")
                } else { put(ink, ink, 1, in: f, show: show * PageFlow.text(u > 0 ? 1 - s : 1), name: "\(k)") }
            case .number:
                // 另外两家的圆环要滚过第一家圆环的正中，数字留着会被压：先翻走，拼成总环以后总额再翻出来。
                put(ink, ink, 1, in: f, show: PageFlow.text(q), pop: true, name: "\(k)")
            default: break
            }
        }
        for (k, f, ink) in cost {
            if cast.split, k == .clock { continue }
            switch k {
            case .clock, .date, .today, .todayLabel, .name:
                let show = k == .clock && (spot(.music, .clock) != nil || m > 0 && spot(.music, .sky) != nil) ? 0 : PageFlow.text(c)
                if spot(.quota, k) == nil { put(ink, ink, 1, in: f, show: show, name: "\(k)") }
            case .total: put(ink, ink, 1, in: f, show: PageFlow.text(c), pop: true, name: "\(k)")
            default: break
            }
        }
        if !cast.split, m > 0, spot(.music, .clock) != nil, let c = stageClock { put(c.from, c.to, c.p, in: c.box, show: c.show, name: "clock") }
    }
    private func musicDate(_ ctx: GraphicsContext) {
        if let (f, ink) = spot(.music, .date) { Self.write(ctx, ink, ink, 1, in: f, show: PageFlow.text(m * cast.group)) }
    }
    private func scheme(music: Bool) -> ColorScheme { T.palette.pageScheme(music: music, else: outer) }

    private struct Clock { var box: CGRect, from: FlowSpot.Ink, to: FlowSpot.Ink, p: Double, show: Double }
    /// 三个主页面的小时间此刻在哪。
    private var stageClock: Clock? {
        let a = spot(.quota, .clock), b = spot(.cost, .clock)
        let rest = a.flatMap { x in b.map { Clock(box: mix(x.0, $0.0, smooth((s - 0.22) / 0.48)), from: x.1, to: $0.1, p: s, show: 1) } }
            ?? (a ?? b).map { Clock(box: $0.0, from: $0.1, to: $0.1, p: 1, show: PageFlow.text(a == nil ? c : q)) }
        guard let (f, ink) = spot(.music, .clock) else { return rest }
        guard let to = a.flatMap({ x in b.map { mix(x.0, $0.0, s) } }) ?? a?.0 ?? b?.0 else { return Clock(box: f, from: ink, to: ink, p: 1, show: PageFlow.text(m)) }
        // 连着翻过三页时，三条路混在一起绕不开圆环：时间就地翻走，等只剩两页再翻回来。
        let drop = wide && q > 0 ? underpassEnd(from: f, to: to) : 0.50
        return Clock(box: Self.route(f, to, u, size, over: s, dropUntil: drop), from: ink, to: a?.1 ?? b!.1, p: u, show: 1 - smooth((min(m, q, c) - 0.012) / 0.05))
    }
    private func isName(_ k: FlowSpot.Key) -> Bool { if case .name = k { true } else { false } }

    /// 超宽屏往左之前已经要落到环下。按圆环何时够到文字左缘，给下落留出提前量。
    private func underpassEnd(from a: CGRect, to b: CGRect) -> Double {
        guard let cover = spot(.music, .cover)?.0 else { return 0.50 }
        let targets = ringLandings
        func reachesClock(_ progress: Double) -> Bool {
            let left = Self.wideClockX(a, b, progress)
            return targets.contains { ring in
                let pose = ring.pose
                let x = blend(cover.midX, pose.center.x, Self.ringDrift(progress, order: ring.order))
                return x + pose.radius + pose.line / 2 + 8 >= left
            }
        }
        guard reachesClock(0.50) else { return 0.50 }
        // 这一段圆环的半径已经固定，只会向右或留在文字左边。
        var lo = 0.40, hi = 0.50
        for _ in 0..<8 {
            let mid = (lo + hi) / 2
            if reachesClock(mid) { hi = mid } else { lo = mid }
        }
        return lo - 0.025
    }

    private static func wideClockX(_ a: CGRect, _ b: CGRect, _ u: Double) -> CGFloat {
        blend(a.minX, b.minX, smooth((u - 0.44) / 0.28))
    }

    /// 小时间从音乐页走到额度、消费页：绕开正在滚出去的圆环。
    static func route(_ a: CGRect, _ b: CGRect, _ u: Double, _ size: CGSize, over: Double = 0, dropUntil: Double = 0.50) -> CGRect {
        let k = smooth((u - 0.28) / 0.42), w = blend(a.width, b.width, k), h = blend(a.height, b.height, k)
        let wide = size.width / size.height > 2.6
        if size.height > size.width {
            // 用出发时的窄字框走右侧通道；越过圆环后，才向内落进可能宽得多的终点字框。
            let side = max(a.minX, size.width - 24 - a.width), y = smooth((u - 0.34) / 0.22)
            let land = smooth((u - 0.53) / 0.19)
            let x = blend(blend(a.minX, side, smooth((u - 0.26) / 0.14)), b.minX, land)
            let height = blend(a.height, b.height, land)
            return CGRect(x: x, y: blend(a.midY, b.midY, y) - height / 2, width: blend(a.width, b.width, land), height: height)
        }
        if wide, over > 0 {
            // 去消费：总环底下留的地方不够一行时间，改从圆环上面往左，再沿左栏下来。
            let under = route(a, b, u, size, dropUntil: dropUntil)
            let top = CGRect(x: blend(a.minX, b.minX, smooth((u - 0.34) / 0.24)), y: blend(a.midY, b.midY, smooth((u - 0.52) / 0.22)) - h / 2, width: w, height: h)
            return mix(under, top, over)
        }
        let x = wide ? wideClockX(a, b, u) : blend(a.minX, b.minX, smooth((u - 0.30) / 0.22))
        let y = wide ? smooth((u - 0.26) / (dropUntil - 0.26)) : smooth((u - 0.42) / 0.30)
        return CGRect(x: x, y: blend(a.midY, b.midY, y) - h / 2, width: w, height: h)
    }

    /// 在 `box` 里写一段字；`p` 从旧写法到新写法，`show` 露出多少（翻进来）。
    static func write(_ ctx: GraphicsContext, _ from: FlowSpot.Ink, _ to: FlowSpot.Ink, _ p: Double, in box: CGRect, show: Double, pop: Bool = false, name: String = "") {
        guard show > 0.002 else { return }
        PageAudit.note(.moving, pop ? box.insetBy(dx: box.width * (1 - show) / 2, dy: box.height * (1 - show) / 2) : box, show: pop ? 1 : show, name)
        var c = ctx
        if pop, show < 0.998 {
            // 圆环里的数字从中间放大：翻进来会贴到环上。
            c.translateBy(x: box.midX, y: box.midY); c.scaleBy(x: show, y: show); c.translateBy(x: -box.midX, y: -box.midY)
        } else if show < 0.998 {
            c.clip(to: Path(box.insetBy(dx: -8, dy: 0)))
            c.translateBy(x: 0, y: (1 - show) * box.height * 1.05)
        }
        switch (from, to) {
        case (.text(let a), .text(let b)):
            let t = c.resolve(p < 0.5 ? a : b), m = t.measure(in: CGSize(width: 9999, height: 9999)), k = box.width / max(1, m.width)
            c.translateBy(x: box.minX, y: box.midY); c.scaleBy(x: k, y: k)
            c.draw(t, at: CGPoint(x: 0, y: 0), anchor: .leading)
        case (.figure(let a, _, let sa), .figure(let b, let align, let sb)):
            let k = blend(sa, sb, p)
            c.translateBy(x: box.midX, y: 0); c.scaleBy(x: k, y: 1); c.translateBy(x: -box.midX, y: 0)
            RollGlyphs.draw(c, a, b, p, in: box, align: align)
        default: break
        }
    }

    // MARK: 混搭页

    /// 一页（或三个主页面合起来的那一份）里的一样东西。
    struct Stop<Look> { var key: String, page: String, kind: String, weight: Double, look: Look }
    /// 几页里同一样东西配成一组：先配同一种积木里的，再配剩下的。一组里每页最多一份。
    static func match<L>(_ stops: [Stop<L>]) -> [[Stop<L>]] {
        var out: [[Stop<L>]] = [], pages: [String] = []
        for s in stops where !pages.contains(s.page) { pages.append(s.page) }
        for page in pages {
            var left = stops.filter { $0.page == page }
            for strict in [true, false] {
                left.removeAll { s in
                    guard let i = out.firstIndex(where: { g in g[0].key == s.key && !g.contains { $0.page == page } && (!strict || g[0].kind == s.kind) }) else { return false }
                    out[i].append(s)
                    return true
                }
            }
            out += left.map { [$0] }
        }
        return out
    }
    /// 一组东西各占多少、一共露出多少：每页都有就一直在；有的页没有，就和字一起先收走、后进来。
    static func shares<L>(_ g: [Stop<L>]) -> (each: [Double], shown: Double) {
        let pulls = g.map { PageCast.pull($0.weight) }, sum = pulls.reduce(0, +)
        return (pulls.map { $0 / max(1e-9, sum) }, PageFlow.text(min(1, g.reduce(0) { $0 + $1.weight })))
    }

    private struct Block { var index: Int, key: FlowSpot.Key, box: CGRect, ink: FlowSpot.Ink, kind: String, topic: String, weight: Double }
    /// 一张混搭页里要由这里画的东西；整块留着的积木自己画，不算。
    private func blocks(_ p: PageCast.Part) -> [Block] {
        spots.filter { $0.key.page == p.face.id && $0.key.key != .block }.sorted { ($0.key.block, "\($0.key.key)") < ($1.key.block, "\($1.key.key)") }.compactMap { id, spot in
            guard let w = cast.weight(p, block: id.block), !(cast.holds[p.face.id]?[id.block]?.whole ?? false) else { return nil }
            let block = p.face.blocks.indices.contains(id.block) ? p.face.blocks[id.block] : nil
            return Block(index: id.block, key: id.key, box: proxy[spot.frame], ink: spot.ink, kind: block?.look.kind.rawValue ?? "", topic: p.face.topics.indices.contains(id.block) ? p.face.topics[id.block] : "", weight: w)
        }
    }

    // 卡片：同一种内容的卡片从一处走到另一处；剩下的按先后配对，合成另一页的样子。对面没有卡片可配就滑出屏幕。

    private var slabs: some View { Slab(pieces: cards, music: cast.tops.reduce(0) { $0 + ($1.face.music ? $1.weight : 0) }) }
    private var cards: [Piece] {
        var acc: [Piece] = [], pull = 0.0, held = 0.0, own: [Stop<Piece>] = []
        func add(_ list: [Piece], _ w: Double) {
            guard !list.isEmpty else { return }
            let p = PageCast.pull(w)
            acc = Self.pieces(acc, list).map { Self.between($0.from, $0.to, acc.isEmpty ? 1 : p / max(1e-9, pull + p)) }
            pull += p; held += w
        }
        func away(_ w: Double, _ pull: Double) -> Double { w > 0.999 ? 0 : 1 - pull / max(1e-9, pull + PageCast.pull(1 - w)) }
        func slide(_ list: [Piece], _ k: Double) -> [Piece] {
            let left = list.map(\.rect.minX).min() ?? 0, top = list.map(\.rect.minY).min() ?? 0
            return list.map { var p = $0; p.shift(landscape ? k * (size.width + 40 - left) : 0, landscape ? 0 : k * (size.height + 40 - top)); return p }
        }
        if !cast.stage.isEmpty {
            let named = Array(zip(stagePieces, stageTopics))
            own += named.filter { cast.topics.contains($0.1) }.map { Stop(key: $0.1, page: "", kind: "", weight: cast.group, look: $0.0) }
            add(named.filter { !cast.topics.contains($0.1) }.map(\.0), cast.group)
        }
        for p in cast.tops {
            let cards = blocks(p).filter { if case .panel = $0.key { true } else { false } }
            let cover = p.face.blocks.firstIndex { $0.look.kind == .musicCover } ?? .max
            func piece(_ b: Block) -> Piece { var out = Piece(b.box); out.over = b.index > cover ? 1 : 0; return out }
            own += cards.filter { cast.topics.contains($0.topic) }.map { Stop(key: $0.topic, page: p.face.id, kind: "", weight: $0.weight, look: piece($0)) }
            let rest = cards.filter { !cast.topics.contains($0.topic) }.map(piece)
            add(Self.sorted(rest.map(\.rect)).compactMap { r in rest.first { $0.rect == r } }, p.weight)
        }
        var all = slide(acc, away(held, pull))
        for g in Self.match(own) {
            var piece = g[0].look, sum = 0.0
            for s in g { let p = PageCast.pull(s.weight); sum += p; piece = Self.between(piece, s.look, p / max(1e-9, sum)) }
            all += slide([piece], away(min(1, g.reduce(0) { $0 + $1.weight }), sum))
        }
        return all
    }

    private var mixed: some View {
        let tops = cast.tops.map { ($0, blocks($0)) }, rings = ringStops(tops), covers = coverStops(tops), cards = covers.isEmpty ? [] : cards
        return ZStack(alignment: .topLeading) {
            ForEach(Array(Self.match(tracks(tops)).enumerated()), id: \.offset) { _, g in
                let (each, shown) = Self.shares(g), r = Self.mean(g.map(\.look.0), each), line = zip(g, each).reduce(0) { $0 + $1.0.look.1 * $1.1 } * shown
                Circle().stroke(T.ink(0.06), lineWidth: line).frame(width: r.width, height: r.height).position(r.middle)
            }
            ForEach(Array(covers.map(Self.together).enumerated()), id: \.offset) { _, c in
                // 排在封面后面的卡片盖住封面的投影，停着时就是这样。
                c.drawn(shade: true).mask { Canvas { ctx, size in
                    ctx.fill(Path(CGRect(origin: .zero, size: size)), with: .color(.black))
                    ctx.blendMode = .destinationOut
                    for p in cards where p.over > 0 { ctx.fill(p.path, with: .color(.black.opacity(p.over))) }
                } }
            }
            ForEach(Array(rings.enumerated().map(Self.together))) { RingDraw(ring: $0) }
            ForEach(Array(covers.map(Self.together).enumerated()), id: \.offset) { $1.drawn(shade: false) }
            if !cast.stage.isEmpty {
                Canvas { ctx, _ in texts(ctx) }.environment(\.colorScheme, scheme(music: false))
                if m > 0 { Canvas { ctx, _ in musicDate(ctx) }.environment(\.colorScheme, scheme(music: true)) }
            }
            ForEach(tops, id: \.0.face.id) { p, list in
                Canvas { ctx, _ in
                    for b in list {
                        switch b.key {
                        case .date, .today, .todayLabel, .name: Self.write(ctx, b.ink, b.ink, 1, in: b.box, show: PageFlow.text(b.weight), name: "\(b.key)")
                        case .number, .total: Self.write(ctx, b.ink, b.ink, 1, in: b.box, show: PageFlow.text(b.weight), pop: true, name: "\(b.key)")
                        default: break
                        }
                    }
                }
                .environment(\.colorScheme, scheme(music: p.face.music))
            }
            clocks(tops, around: parked + Self.paths(rings.map { $0.map { CGRect(x: $0.look.pose.center.x - $0.look.pose.radius, y: $0.look.pose.center.y - $0.look.pose.radius, width: $0.look.pose.radius * 2, height: $0.look.pose.radius * 2) } })
                + Self.paths(covers.map { $0.map { CGRect(x: $0.look.at.x - $0.look.size.width / 2, y: $0.look.at.y - $0.look.size.height / 2, width: $0.look.size.width, height: $0.look.size.height) } }))
        }
        .frame(width: size.width, height: size.height, alignment: .topLeading)
    }

    private static func mean(_ r: [CGRect], _ k: [Double]) -> CGRect {
        zip(r, k).reduce(CGRect.zero) { CGRect(x: $0.minX + $1.0.minX * $1.1, y: $0.minY + $1.0.minY * $1.1, width: $0.width + $1.0.width * $1.1, height: $0.height + $1.0.height * $1.1) }
    }

    /// 消费总环底下那圈浅色槽。
    private func tracks(_ tops: [(PageCast.Part, [Block])]) -> [Stop<(CGRect, CGFloat)>] {
        var out: [Stop<(CGRect, CGFloat)>] = []
        if case let (f, .segments(_, line))? = spot(.cost, .segments) { out.append(Stop(key: "track", page: "", kind: "", weight: cast.group, look: (f, line * smooth((s - 0.6) / 0.3) * smooth((u - 0.5) / 0.25)))) }
        for (p, list) in tops { for b in list { if case .segments(_, let line) = b.ink { out.append(Stop(key: "track", page: p.face.id, kind: "", weight: b.weight, look: (b.box, line))) } } }
        return out
    }

    /// 圆环：额度的环和消费总环里同一家的那段也能互相走。
    private func ringStops(_ tops: [(PageCast.Part, [Block])]) -> [[Stop<Ring>]] {
        var stops: [Stop<Ring>] = cast.stage.isEmpty ? [] : rings.map { Stop(key: $0.id.contains(" ") ? $0.id : $0.id + " 0", page: "", kind: $0.pose.total > 0.5 ? "segment" : "ring", weight: cast.group, look: $0) }
        for (p, list) in tops {
            for b in list {
                switch (b.key, b.ink) {
                case (.ring(let name, let n), .ring(let l)) where !l.missing:
                    stops.append(Stop(key: "\(name) \(n)", page: p.face.id, kind: "ring", weight: b.weight, look: Ring(id: "", order: n, look: l, fill: (l.a, l.b), pose: Pose(center: b.box.middle, radius: b.box.width / 2, line: l.line, length: l.fraction, track: 1))))
                case (.segments, .segments(let list, let line)):
                    for g in list {
                        stops.append(Stop(key: "\(g.name) 0", page: p.face.id, kind: "segment", weight: b.weight, look: Ring(id: "", order: 0, look: RingLook(line: line, fraction: g.length, a: g.colors.0, b: g.colors.1), fill: g.colors,
                                                                                                                      pose: Pose(center: b.box.middle, radius: b.box.width / 2, line: line, start: g.start, length: g.length, total: 1))))
                    }
                default: break
                }
            }
        }
        return Self.match(stops)
    }
    private static func together(_ i: Int, _ g: [Stop<Ring>]) -> Ring {
        let (each, shown) = Self.shares(g)
        func sum(_ k: KeyPath<Pose, Double>) -> Double { zip(g, each).reduce(0) { $0 + $1.0.look.pose[keyPath: k] * $1.1 } }
        var ring = (g.first { $0.look.pose.total > 0 } ?? g[0]).look
        if let plain = g.first(where: { $0.look.pose.total == 0 }) { ring.look = plain.look.look }
        ring.id = "\(i) \(g[0].key)"
        ring.pose = Pose(center: CGPoint(x: zip(g, each).reduce(0) { $0 + $1.0.look.pose.center.x * $1.1 }, y: zip(g, each).reduce(0) { $0 + $1.0.look.pose.center.y * $1.1 }),
                         radius: sum(\.radius), line: sum(\.line) * shown, start: sum(\.start), length: sum(\.length) * shown, track: sum(\.track) * shown, total: sum(\.total))
        return ring
    }

    private func coverStops(_ tops: [(PageCast.Part, [Block])]) -> [[Stop<Cover>]] {
        var stops: [Stop<Cover>] = []
        if !cast.stage.isEmpty, let c = coverCircle(into: rings.first?.pose), c.size.width > 1 { stops.append(Stop(key: "cover", page: "", kind: "", weight: cast.group, look: c)) }
        for (p, list) in tops { for b in list { if let c = Cover(b.box, b.ink) { stops.append(Stop(key: "cover", page: p.face.id, kind: "", weight: b.weight, look: c)) } } }
        return Self.match(stops)
    }
    private static func together(_ g: [Stop<Cover>]) -> Cover {
        let (each, shown) = Self.shares(g)
        func sum(_ f: (Cover) -> CGFloat) -> CGFloat { zip(g, each).reduce(0) { $0 + f($1.0.look) * $1.1 } }
        var c = g[g.count - 1].look
        c.at = CGPoint(x: sum(\.at.x), y: sum(\.at.y))
        c.size = CGSize(width: sum(\.size.width) * shown, height: sum(\.size.height) * shown)
        c.round = sum(\.round) * shown; c.lead = sum(\.lead) * shown; c.line = Double(sum { CGFloat($0.line) })
        return c
    }

    /// 两页都有的几样各自扫过的地方；只有一页有的，时间动身以前已经收走。
    private static func paths(_ groups: [[CGRect]]) -> [CGRect] { groups.filter { $0.count > 1 }.map { $0.dropFirst().reduce($0[0]) { $0.union($1) } } }

    /// 小时间：两页都有就走过去；路上会压到留着的积木、圆环或封面时，改成翻走再翻进来。
    @ViewBuilder private func clocks(_ tops: [(PageCast.Part, [Block])], around: [CGRect]) -> some View {
        let stage = cast.stage.isEmpty ? nil : stageClock
        let stops: [Stop<Clock>] = (stage.map { [Stop(key: "clock", page: "", kind: "", weight: cast.group, look: $0)] } ?? [])
            + tops.flatMap { p, list in list.compactMap { b in b.key == .clock ? Stop(key: "clock", page: p.face.id, kind: b.kind, weight: b.weight, look: Clock(box: b.box, from: b.ink, to: b.ink, p: 1, show: 1)) : nil } }
        let sky = cast.stage.first { spots[SpotID(page: $0.face.id, key: .sky)] != nil } ?? cast.tops.first { spots[SpotID(page: $0.face.id, key: .sky)] != nil }
        let groups = Self.match(stops), lead = groups.max { $0.reduce(0) { $0 + $1.weight } < $1.reduce(0) { $0 + $1.weight } }
        if let sky, case .sky(let now)? = spots[SpotID(page: sky.face.id, key: .sky)]?.ink {
            // 整屏时钟的大数字收成对面那页的小时间；对面没有时间就沉下去。
            let away = 1 - (cast.stage + cast.tops).filter { spots[SpotID(page: $0.face.id, key: .sky)] != nil }.reduce(0) { $0 + cast.weight($1) }
            let box = lead.map { g in Self.mean(g.map(\.look.box), Self.shares(g).each) }
            let plain = (cast.stage + cast.tops).filter { !$0.face.music }.reduce(0) { $0 + cast.weight($1) }
            bigTime(now, shrink: smooth(away / 0.74), to: box, away: plain > 0 ? plain : nil, share: 1 - away, cards: cards)
        }
        Canvas { ctx, _ in
            for (i, g) in groups.enumerated() where sky == nil || i != groups.firstIndex(where: { $0[0].page == lead?[0].page && $0[0].look.box == lead?[0].look.box }) {
                let boxes = g.map(\.look.box), path = boxes.dropFirst().reduce(boxes[0]) { $0.union($1) }
                if g.count > 1, !around.contains(where: { $0.intersects(path) }) {
                    let (each, _) = Self.shares(g), last = g[g.count - 1].look
                    let show = PageFlow.text(min(1, g.reduce(0) { $0 + $1.weight * $1.look.show }))
                    Self.write(ctx, g[0].look.p < 0.5 ? g[0].look.from : g[0].look.to, last.to, each[g.count - 1], in: Self.mean(boxes, each), show: show, name: "clock")
                } else {
                    for c in g { Self.write(ctx, c.look.from, c.look.to, c.look.p, in: c.look.box, show: PageFlow.text(c.weight) * c.look.show, name: "clock") }
                }
            }
        }
    }
    /// 原样留着的积木一路上占着的地方。
    private var parked: [CGRect] {
        cast.tops.flatMap { p in spots.compactMap { id, spot in
            guard id.page == p.face.id, id.key == .block, let h = cast.holds[p.face.id]?[id.block], h.shown, h.whole, case .block(let path) = spot.ink else { return nil }
            let at = proxy[spot.frame].origin
            return path.offsetBy(dx: at.x, dy: at.y)
        } }
    }
}

/// 路上的封面：和 `CoverView` 同样的投影和描边，圆角可以一路收成圆。
private struct CoverPicture: View {
    let art: NSImage?, size: CGSize, round: CGFloat, lead: CGFloat, dimmed: Bool, glow: Color, line: Double
    var shade = true
    var body: some View {
        let shape = UnevenRoundedRectangle(topLeadingRadius: lead, bottomLeadingRadius: lead, bottomTrailingRadius: round, topTrailingRadius: round, style: .continuous)
        Group {
            if let art { Image(nsImage: art).resizable().interpolation(.high).scaledToFill() }
            else {
                ZStack {
                    LinearGradient(colors: [T.panelTop, T.panelBottom], startPoint: .top, endPoint: .bottom)
                    Image(systemName: "music.note").font(.system(size: max(size.width, size.height) * 0.26, weight: .semibold)).foregroundStyle(T.ink(0.18))
                }
            }
        }
        .frame(width: size.width, height: size.height)
        .clipShape(shape)
        .overlay(shape.strokeBorder(T.ink(line), lineWidth: 1))
        .overlay(shape.fill(.black.opacity(dimmed ? 0.42 : 0)))
        .shadow(color: shade ? T.shadow(0.6) : .clear, radius: 24, y: 18)
        .shadow(color: glow.opacity(shade ? 0.28 : 0), radius: 60, y: 10)
        .scaleEffect(dimmed && line > 0 ? 0.965 : 1)
    }
}

// MARK: - 额度重置

/// 额度重置：那家的颜色从它的圆环漫过整屏一次，然后褪干净。滤色叠上去，字和圆环一直看得清。
struct ResetWash: View {
    struct Source: Equatable { var center: CGPoint; var look: RingLook; var width: CGFloat = 0 }
    let rings: [Source]
    let size: CGSize
    @Environment(\.motion) private var motion
    @Environment(\.washProbe) private var probe
    @SwiftUI.State private var from = Source(center: .zero, look: RingLook(line: 0, fraction: 0, a: .clear, b: .clear))
    @SwiftUI.State private var pos = 1.0

    static func rings(_ spots: [SpotID: FlowSpot], _ g: GeometryProxy) -> [Source] {
        spots.values.compactMap { s in if case .ring(let l) = s.ink { Source(center: CGPoint(x: g[s.frame].midX, y: g[s.frame].midY), look: l, width: g[s.frame].width) } else { nil } }
            .sorted { (-$0.width, $0.look.card, $0.center.x) < (-$1.width, $1.look.card, $1.center.x) }   // 内外两圈一起重置时用外圈的颜色
    }

    var body: some View {
        Wave(p: probe ?? pos, source: probe != nil ? rings.first ?? from : from, size: size)
            .onChange(of: rings) { old, new in
                guard motion == .full, !MotionGate.dataQuiet else { return }
                let hit = new.first { n in old.contains { $0.look.card == n.look.card && RingLook.wasReset($0.look, n.look) } }
                guard let hit else { return }
                from = hit; pos = 0
                DispatchQueue.main.async { withAnimation(Motion.big) { pos = 1 } }
            }
    }

    private struct Wave: View, Animatable {
        var p: Double
        let source: Source, size: CGSize
        var animatableData: Double { get { p } set { p = newValue } }
        var body: some View {
            if p > 0.002, p < 0.99 {
                let reach = hypot(max(source.center.x, size.width - source.center.x), max(source.center.y, size.height - source.center.y))
                let r = 60 + (reach + 420) * p, alpha = 0.5 * smooth(p / 0.12) * (1 - smooth((p - 0.25) / 0.72))
                RadialGradient(stops: [.init(color: source.look.a.opacity(alpha), location: 0), .init(color: source.look.a.opacity(alpha), location: max(0, 1 - 420 / r)), .init(color: source.look.a.opacity(0), location: 1)],
                               center: UnitPoint(x: source.center.x / size.width, y: source.center.y / size.height), startRadius: 0, endRadius: r)
                    .frame(width: size.width, height: size.height)
                    .blendMode(T.palette.isLight ? .multiply : .screen).transition(.identity)
            }
        }
    }
}
private struct WashProbeKey: EnvironmentKey { static let defaultValue: Double? = nil }
extension EnvironmentValues { var washProbe: Double? { get { self[WashProbeKey.self] } set { self[WashProbeKey.self] = newValue } } }

/// 额度页、消费页的底色，页面自己和翻页时共用。
struct PageBackdrop: View {
    enum Kind { case quota, cost, board }
    let kind: Kind
    var body: some View {
        ZStack {
            T.bg
            switch kind {
            case .quota:
                RadialGradient(colors: [Color(hex: 0xFF6A3D, T.palette.glowWarm), .clear], center: UnitPoint(x: 0.2, y: 1.0), startRadius: 0, endRadius: 700)
                RadialGradient(colors: [Color(hex: 0x2F7BFF, T.palette.glowCool), .clear], center: UnitPoint(x: 0.55, y: 0.0), startRadius: 0, endRadius: 640)
                RadialGradient(colors: [Color(hex: 0x7B5CFF, T.palette.glowCool), .clear], center: UnitPoint(x: 0.9, y: 1.0), startRadius: 0, endRadius: 700)
            case .cost:
                RadialGradient(colors: [Color(hex: 0xFF6A3D, T.palette.glowWarm), .clear], center: UnitPoint(x: 0.27, y: 1.0), startRadius: 0, endRadius: 760)
                RadialGradient(colors: [Color(hex: 0x2F7BFF, T.palette.glowCool), .clear], center: UnitPoint(x: 0.82, y: 0.0), startRadius: 0, endRadius: 760)
            case .board:
                RadialGradient(colors: [Color(hex: 0xFF6A3D, T.palette.glowWarm), .clear], center: .bottomLeading, startRadius: 0, endRadius: 760)
                RadialGradient(colors: [Color(hex: 0x2F7BFF, T.palette.glowCool), .clear], center: .topTrailing, startRadius: 0, endRadius: 680)
            }
        }
    }
}

private extension BoardWidget {
    /// 同一种内容（同一家的额度、同一种积木）：大小不同也算同一张卡片。
    var topic: String { kind == .quotaProvider ? QuotaStore.providerName(config.provider) : kind.rawValue }
}
extension BoardPage {
    /// 翻页时怎么算：官方那三种内容整屏一起变，加了别的积木就算混搭。
    var face: PageFace {
        let pure = role != .mixed && widgets.allSatisfy { w in
            switch w.kind {
            case .clock, .statusOverview: true
            case .musicCover, .musicControls, .musicLyrics: role == .music
            case .quotaProvider: role == .quota
            case .costOverview, .costDetail: role == .cost
            default: false
            }
        }
        return PageFace(id: id, role: role, staged: pure, music: hasMusic, blocks: pure || trackMode == .ultrawideClassic ? [] : blocks, topics: widgets.map(\.topic))
    }

    /// 速览和时钟的画法还看上下邻居，邻居不同就不算同一块。
    private var blocks: [PageBlock] {
        widgets.map { w in
            let near = w.kind != .clock && w.kind != .statusOverview ? [] : ["\(role)"] + widgets.filter { $0.id != w.id && $0.slot.col < w.slot.col + w.slot.colSpan && w.slot.col < $0.slot.col + $0.slot.colSpan }.map { "\($0.kind) \($0.surface) \($0.slot)" }
            return PageBlock(look: .init(kind: w.kind, config: w.config, surface: w.surface, near: near), slot: w.slot)
        }
    }
}

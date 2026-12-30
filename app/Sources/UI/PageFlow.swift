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
    /// 三个主页面整屏一起变；混搭页只有两页都有的东西走过去，其余照旧淡入淡出。
    var staged = true
    var shares: Set<FlowShare> = []
}
enum FlowShare: Hashable { case cover, clock, rings(String), total }

/// 这一刻画哪几页、各占多少。
struct PageCast: Equatable {
    struct Part: Equatable { var face: PageFace; var weight: Double }
    /// 整屏一起变的几页（音乐、额度、消费各最多一页），比重已折成合计 1。
    var stage: [Part] = []
    /// 盖在上面淡入淡出的页，`weight` 是不透明度。
    var tops: [Part] = []
    /// 正好两页、其中有混搭页时，两边都有的东西。
    var shared: Set<FlowShare> = []
    var moving: Bool { stage.count + tops.count > 1 }

    static let tail = 0.008

    /// `recent`：最近翻到的在最后。
    init(_ weights: PageWeights, pages: [PageFace], recent: [String], current: String, crossfade: Bool = false) {
        var live = recent.compactMap { id in pages.first { $0.id == id } }.filter { weights[$0.id] > Self.tail }
        if let full = live.first(where: { weights[$0.id] > 1 - Self.tail }) { live = [full] }
        if live.isEmpty, let page = pages.first(where: { $0.id == current }) ?? pages.first { live = [page] }
        var sum = 0.0
        for f in live {
            let w = live.count == 1 ? 1 : weights[f.id]
            sum += w
            if f.staged, !crossfade || live.count == 1, !stage.contains(where: { $0.face.role == f.role }) { stage.append(Part(face: f, weight: w)) }
            else { tops.append(Part(face: f, weight: w)) }
        }
        let base = stage.reduce(0) { $0 + $1.weight }
        for i in stage.indices { stage[i].weight /= base }
        var under = base
        for i in tops.indices { under += tops[i].weight; tops[i].weight /= under }
        if stage.count + tops.count == 2, !tops.isEmpty, !crossfade { let all = (stage + tops).map(\.face.shares); shared = all[0].intersection(all[1]) }
    }
}

/// 页里的东西照这个决定自己露出多少。
struct PageFlow: Equatable {
    enum Mode { case rest, staged, simple }
    var mode = Mode.rest
    var weight = 1.0
    var page = ""
    var shared: Set<FlowShare> = []
    var staged: Bool { mode == .staged }
    var simple: Bool { mode == .simple }
    /// 字露出多少：走的那页先收完，来的那页等东西到位才出来。
    var text: Double { staged ? Self.text(weight) : 1 }
    static func text(_ w: Double) -> Double { smooth((w - 0.70) / 0.26) }
    func hides(_ s: FlowShare?) -> Bool { staged || s.map(shared.contains) ?? false }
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
    enum Key: Hashable { case cover, sky, clock, date, today, todayLabel, name(String), number(String), total, ring(String, Int), segments, panel(Int) }
    enum Ink {
        case text(Text)
        case figure(Figure, HorizontalAlignment, stretch: CGFloat = 1)
        case ring(RingLook)
        case segments([Segment], line: CGFloat)
        case cover(NSImage?, radius: CGFloat, square: Bool, dimmed: Bool, glow: Color)
        case sky(Date)
        case panel(CGFloat)
    }
    struct Segment { var name: String; var start: Double, length: Double; var colors: (Color, Color) }
    var frame: Anchor<CGRect>
    var ink: Ink

    static func share(_ k: Key) -> FlowShare? {
        switch k {
        case .cover: .cover
        case .clock, .date: .clock
        case .ring(let p, _): .rings(p)
        case .segments: .total
        default: nil
        }
    }
}
struct SpotID: Hashable { var page: String, key: FlowSpot.Key }
struct FlowSpotKey: PreferenceKey {
    static let defaultValue: [SpotID: FlowSpot] = [:]
    static func reduce(value: inout [SpotID: FlowSpot], nextValue: () -> [SpotID: FlowSpot]) { value.merge(nextValue()) { a, _ in a } }
}

private struct Spot: ViewModifier {
    let key: FlowSpot.Key, ink: FlowSpot.Ink
    @Environment(\.pageFlow) private var flow
    func body(content: Content) -> some View {
        content.opacity(key != .sky && flow.hides(FlowSpot.share(key)) ? 0 : 1)
            .anchorPreference(key: FlowSpotKey.self, value: .bounds) { [SpotID(page: flow.page, key: key): FlowSpot(frame: $0, ink: ink)] }
    }
}
private struct PageText: ViewModifier {
    @Environment(\.pageFlow) private var flow
    func body(content: Content) -> some View {
        if flow.staged {
            content.background { if PageAudit.on { GeometryReader { PageAudit.see(.fixed, $0.frame(in: .named(PageAudit.space)), show: flow.text) } } }
                .modifier(Flip(show: flow.text, up: false)).transition(.identity)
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
    func body(content: Content) -> some View { content.opacity(flow.staged ? 0 : 1) }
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
}

/// 给逐帧测量用（scripts/motion-reel）：把这一帧的字、圆环、封面在哪报出来，好量它们最近时隔多远。平时关着。
enum PageAudit {
    enum Kind { case fixed, moving, ring(CGFloat), cover }
    struct Item { var kind: Kind, box: CGRect, name = "" }
    static let space = "page-stage"
    nonisolated(unsafe) static var on = false
    nonisolated(unsafe) static var items: [Item] = []
    /// 翻进来的字只露出下半截；行高里上下的空白不算字。
    static func note(_ kind: Kind, _ r: CGRect, show: Double = 1, _ name: String = "") {
        guard on, show > 0.02 else { return }
        switch kind { case .ring, .cover: items.append(Item(kind: kind, box: r, name: name)); return; default: break }
        let ink = r.insetBy(dx: 0, dy: r.height * 0.17)
        let top = show < 1 ? min(r.maxY - 1, ink.minY + (1 - show) * r.height * 1.05) : ink.minY, bottom = show < 1 ? min(r.maxY, top + ink.height) : ink.maxY
        items.append(Item(kind: kind, box: CGRect(x: ink.minX, y: top, width: ink.width, height: bottom - top), name: name))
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
        let staged = cast.stage.count > 1
        return ZStack {
            if staged {
                // 额度、消费的底色先垫好，音乐页的底收小时露出来的就是它。
                let dark = cast.stage.filter { $0.face.role != .music }
                ForEach(Array(dark.enumerated()), id: \.element.face.id) { i, p in
                    back(p.face.id).opacity(i == 0 ? 1 : p.weight / max(0.0001, dark.reduce(0) { $0 + $1.weight })).transition(.identity)
                }
            }
            ForEach(cast.stage.filter { $0.face.role == .music }, id: \.face.id) { p in
                host(p, cast, staged ? .staged : .rest).modifier(MusicWindow(away: staged ? away : 0, size: size)).transition(.identity)
            }
            ZStack {
                ForEach(cast.stage.filter { $0.face.role != .music }, id: \.face.id) { p in host(p, cast, staged ? .staged : .rest).transition(.identity) }
            }
            .backgroundPreferenceValue(FlowSpotKey.self) { spots in
                if staged { GeometryReader { PageTravel(cast: cast, spots: spots, proxy: $0, size: size, layer: .panels) }.transition(.identity) }
            }
            ForEach(cast.tops, id: \.face.id) { p in host(p, cast, cast.moving ? .simple : .rest).opacity(p.weight).transition(.identity) }
        }
        .frame(width: size.width, height: size.height)
        .coordinateSpace(.named(PageAudit.space))
        .overlayPreferenceValue(FlowSpotKey.self) { spots in
            GeometryReader { g in
                ZStack(alignment: .topLeading) {
                    ResetWash(rings: cast.moving ? [] : ResetWash.rings(spots, g), size: size)
                    if staged { PageTravel(cast: cast, spots: spots, proxy: g, size: size, layer: .front).transition(.identity) }
                    if !cast.shared.isEmpty { PageTravel(cast: cast, spots: spots, proxy: g, size: size, layer: .shared).transition(.identity) }
                }
            }
            .allowsHitTesting(false)
        }
        .clipped()
    }

    private func host(_ p: PageCast.Part, _ cast: PageCast, _ mode: PageFlow.Mode) -> some View {
        content(p.face.id).environment(\.pageFlow, PageFlow(mode: mode, weight: p.weight, page: p.face.id, shared: cast.shared))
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
    func body(content: Content) -> some View {
        if away > 0 {
            content.mask {
                GeometryReader { _ in
                    let c = CGPoint(x: size.width > size.height ? size.height / 2 : size.width / 2, y: size.width > size.height ? size.height / 2 : size.height * 0.3)
                    let reach = hypot(max(c.x, size.width - c.x), max(c.y, size.height - c.y)), soft = min(430, reach * 0.3)
                    let r = (reach + soft) * (1 - smooth((away - 0.22) / 0.5))
                    RadialGradient(stops: (0...6).map { .init(color: .black.opacity(1 - smooth(Double($0) / 6)), location: Double($0) / 6) },
                                   center: UnitPoint(x: c.x / size.width, y: c.y / size.height), startRadius: max(0, r - min(soft, r)), endRadius: max(0.1, r))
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
private extension CGRect { var middle: CGPoint { CGPoint(x: midX, y: midY) } }

struct PageTravel: View {
    enum Layer { case panels, front, shared }
    let cast: PageCast
    let spots: [SpotID: FlowSpot]
    let proxy: GeometryProxy
    let size: CGSize
    let layer: Layer

    private var landscape: Bool { size.width > size.height }
    private var wide: Bool { size.width / size.height > 2.6 }

    var body: some View {
        switch layer {
        case .panels: panels
        case .front: front
        case .shared: shared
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

    private var panels: some View {
        func list(_ r: BoardPageRole) -> [CGRect] {
            all(r).compactMap { k, f, _ in if case .panel = k { f } else { nil } }.sorted { (($0.minY / 40).rounded(), $0.minX) < (($1.minY / 40).rounded(), $1.minX) }
        }
        let a = list(.quota), b = list(.cost), t = smooth((s - 0.05) / 0.62)
        let pairs = Self.pieces(a, b)
        return Canvas { ctx, _ in
            var whole = Path(), pieces: [(Path, CGFloat, CGFloat)] = []
            for (i, p) in pairs.enumerated() {
                var r = mix(p.from.rect, p.to.rect, t)
                if m > 0 {
                    let away = 1 - smooth((u - 0.24 - 0.02 * Double(i)) / 0.42)
                    r = r.offsetBy(dx: landscape ? away * (size.width + 40 - pairs.map(\.from.rect.minX).min()!) : 0, dy: landscape ? 0 : away * (size.height + 40 - r.minY))
                }
                let k = zip(p.from.corners, p.to.corners).map { blend($0, $1, t) }
                let path = UnevenRoundedRectangle(topLeadingRadius: k[0], bottomLeadingRadius: k[3], bottomTrailingRadius: k[2], topTrailingRadius: k[1], style: .continuous).path(in: r)
                pieces.append((path, blend(p.from.top, p.to.top, t) + r.minY - mix(p.from.rect, p.to.rect, t).minY, blend(p.from.bottom, p.to.bottom, t) + r.minY - mix(p.from.rect, p.to.rect, t).minY))
                whole = whole.isEmpty ? path : whole.union(path)
            }
            guard !pieces.isEmpty else { return }
            var back = ctx
            back.addFilter(.shadow(color: .black.opacity(T.palette.panelShadow), radius: 18, y: 6))
            back.drawLayer { c in
                for (path, top, bottom) in pieces {
                    c.fill(path, with: .linearGradient(Gradient(colors: [T.panelTop, T.panelBottom]), startPoint: CGPoint(x: 0, y: top), endPoint: CGPoint(x: 0, y: bottom)))
                }
            }
            var edge = ctx
            edge.clip(to: whole)
            let box = pieces.reduce((CGFloat.infinity, -CGFloat.infinity)) { (min($0.0, $1.1), max($0.1, $1.2)) }
            edge.stroke(whole, with: .linearGradient(Gradient(colors: [T.ink(0.13), T.ink(0.03)]), startPoint: CGPoint(x: 0, y: box.0), endPoint: CGPoint(x: 0, y: box.1)), lineWidth: 2)
        }
    }

    struct Piece { var rect: CGRect, corners: [CGFloat], top: CGFloat, bottom: CGFloat }
    /// 两页的卡片配对：第一张对第一张；数目不一样时，少的那边把后面那块切开，切口不带圆角，到位时看不出缝。
    static func pieces(_ a: [CGRect], _ b: [CGRect]) -> [(from: Piece, to: Piece)] {
        func whole(_ r: CGRect) -> Piece { let k = min(32, r.width / 2, r.height / 2); return Piece(rect: r, corners: [k, k, k, k], top: r.minY, bottom: r.maxY) }
        if a.isEmpty { return b.map { (whole($0), whole($0)) } }
        if b.isEmpty { return a.map { (whole($0), whole($0)) } }
        func fit(_ few: [CGRect], like many: [CGRect]) -> [Piece] {
            if few.count >= many.count { return few.prefix(many.count).map(whole) }
            let keep = few.count - 1, last = few[keep], tail = Array(many[keep...]), n = CGFloat(tail.count)
            let across = abs(tail[tail.count - 1].midX - tail[0].midX) > abs(tail[tail.count - 1].midY - tail[0].midY)
            let cut = (0..<tail.count).map { i -> Piece in
                let first = i == 0, end = i == tail.count - 1, x = CGFloat(i), lap: CGFloat = end ? 0 : 1
                let r = across ? CGRect(x: last.minX + last.width / n * x, y: last.minY, width: last.width / n + lap, height: last.height)
                    : CGRect(x: last.minX, y: last.minY + last.height / n * x, width: last.width, height: last.height / n + lap)
                return Piece(rect: r, corners: across ? [first ? 32 : 0, end ? 32 : 0, end ? 32 : 0, first ? 32 : 0] : [first ? 32 : 0, first ? 32 : 0, end ? 32 : 0, end ? 32 : 0], top: last.minY, bottom: last.maxY)
            }
            return few.prefix(keep).map(whole) + cut
        }
        let n = max(a.count, b.count)
        let x = a.count == n ? a.map(whole) : fit(a, like: b), y = b.count == n ? b.map(whole) : fit(b, like: a)
        return zip(x, y).map { ($0, $1) }
    }

    // MARK: 圆环

    struct Pose { var center = CGPoint.zero; var radius = 0.0, line = 0.0, start = 0.0, length = 0.0, track = 0.0, total = 0.0 }
    private struct Ring: Identifiable { var id: String; var order: Int; var look: RingLook; var fill: (Color, Color); var pose: Pose }

    private var rings: [Ring] {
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
        guard m > 0 else { return out }
        let cover = spot(.music, .cover)?.0
        for i in out.indices {
            let b = out[i].pose, o = Double(out[i].order)
            if let cover {
                // 先在封面外面缩成圆环大小，再滚到各自的位置。
                out[i].pose.center = mix(cover.middle, b.center, smooth((u - 0.32 - 0.02 * o) / 0.35))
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
            if let cover = spot(.music, .cover) { coverCircle(cover.0, cover.1, into: rings.first?.pose) }
            Canvas { ctx, _ in texts(ctx) }
            if m > 0, spot(.music, .clock) == nil, case let (_, .sky(now))? = spot(.music, .sky) {
                let to = spot(.quota, .clock)?.0, other = spot(.cost, .clock)?.0
                let rect = to.flatMap { a in other.map { mix(a, $0, s) } } ?? to ?? other
                SkyClock(now: now, hint: nil, size: size, shrink: smooth(u / 0.74), small: rect.map { SmallClock(clock: $0) }, part: .numerals)
            }
        }
        .frame(width: size.width, height: size.height, alignment: .topLeading)
    }

    @ViewBuilder private func coverCircle(_ f: CGRect, _ ink: FlowSpot.Ink, into ring: Pose?) -> some View {
        if case .cover(let art, let radius, let square, let dimmed, let glow) = ink {
            let hole = ring.map { max(20, $0.radius * 1.3) } ?? 120
            let k = smooth(u / 0.36), gone = 1 - smooth((u - 0.36) / 0.34)
            let w = blend(f.width, hole, k) * gone, h = blend(f.height, hole, k) * gone
            if w > 1 {
                let at = ring.map { $0.center } ?? f.middle
                let _ = PageAudit.note(.cover, CGRect(x: at.x - w / 2, y: at.y - h / 2, width: w, height: h))
                CoverPicture(art: art, size: CGSize(width: w, height: h), round: blend(radius, min(w, h) / 2, smooth(u / 0.3)),
                             lead: blend(square ? 0 : radius, min(w, h) / 2, smooth(u / 0.3)), dimmed: dimmed, glow: glow, line: square ? 0 : 0.10)
                    .position(at)
            }
        }
    }

    // MARK: 字

    private func texts(_ ctx: GraphicsContext) {
        let quota = all(.quota), cost = all(.cost), here = PageFlow.text(q + c)
        // 额度、消费两页都有的：名字、今天、时间日期，直接走过去。
        for (k, f, ink) in quota {
            switch k {
            case .clock, .date, .today, .todayLabel, .name:
                let show = k == .clock && spot(.music, .clock) != nil ? 0 : k == .clock && m > 0 && spot(.music, .sky) != nil ? 0 : here
                if let (g, other) = spot(.cost, k) {
                    if isName(k) {
                        // 圆环滚到一起时要从名字那几行穿过去：名字不走，在旧处翻走、在新处翻进来。
                        Self.write(ctx, ink, ink, 1, in: f, show: PageFlow.text(q), name: "\(k)"); Self.write(ctx, other, other, 1, in: g, show: PageFlow.text(c), name: "\(k)")
                        continue
                    }
                    let t = k == .todayLabel ? smooth((s - 0.04) / 0.36) : smooth((s - 0.22) / 0.48)
                    Self.write(ctx, ink, other, s, in: mix(f, g, t), show: show, name: "\(k)")
                } else { Self.write(ctx, ink, ink, 1, in: f, show: show * PageFlow.text(u > 0 ? 1 - s : 1), name: "\(k)") }
            case .number(let p):
                // 另外两家的圆环要滚过第一家圆环的正中，数字留着会被压：先翻走，拼成总环以后总额再翻出来。
                Self.write(ctx, ink, ink, 1, in: f, show: PageFlow.text(q), pop: true, name: "\(k)")
            default: break
            }
        }
        for (k, f, ink) in cost {
            switch k {
            case .clock, .date, .today, .todayLabel, .name:
                let show = k == .clock && (spot(.music, .clock) != nil || m > 0 && spot(.music, .sky) != nil) ? 0 : PageFlow.text(c)
                if spot(.quota, k) == nil { Self.write(ctx, ink, ink, 1, in: f, show: show, name: "\(k)") }
            case .total: Self.write(ctx, ink, ink, 1, in: f, show: PageFlow.text(c), pop: true, name: "\(k)")
            default: break
            }
        }
        guard m > 0 else { return }
        if let (f, ink) = spot(.music, .date) { Self.write(ctx, ink, ink, 1, in: f, show: PageFlow.text(m)) }
        if let (f, ink) = spot(.music, .clock) {
            let a = spot(.quota, .clock), b = spot(.cost, .clock)
            guard let to = a.flatMap({ x in b.map { mix(x.0, $0.0, s) } }) ?? a?.0 ?? b?.0 else { return Self.write(ctx, ink, ink, 1, in: f, show: PageFlow.text(m)) }
            Self.write(ctx, ink, a?.1 ?? b!.1, u, in: Self.route(f, to, u, size, over: s), show: 1, name: "clock")
        }
    }
    private func isName(_ k: FlowSpot.Key) -> Bool { if case .name = k { true } else { false } }

    /// 小时间从音乐页走到额度、消费页：绕开正在滚出去的圆环。
    /// 超宽屏先落到圆环下面，再往左进左栏；其余比例先贴着封面下面走到右边，再沿右边上去。
    static func route(_ a: CGRect, _ b: CGRect, _ u: Double, _ size: CGSize, over: Double = 0) -> CGRect {
        let k = smooth((u - 0.28) / 0.42), w = blend(a.width, b.width, k), h = blend(a.height, b.height, k)
        let wide = size.width / size.height > 2.6
        if size.height > size.width {
            // 竖屏：趁圆环还叠在封面那里，先靠右边上去，再往左到位。
            let side = max(a.minX, size.width - 24 - max(a.width, b.width)), y = smooth((u - 0.34) / 0.22)
            let x = blend(blend(a.minX, side, smooth((u - 0.26) / 0.14)), b.minX, smooth((u - 0.50) / 0.22))
            return CGRect(x: x, y: blend(a.midY, b.midY, y) - h / 2, width: w, height: h)
        }
        if wide, over > 0 {
            // 去消费：总环底下留的地方不够一行时间，改从圆环上面往左，再沿左栏下来。
            let under = route(a, b, u, size)
            let top = CGRect(x: blend(a.minX, b.minX, smooth((u - 0.34) / 0.24)), y: blend(a.midY, b.midY, smooth((u - 0.52) / 0.22)) - h / 2, width: w, height: h)
            return mix(under, top, over)
        }
        let x = wide ? smooth((u - 0.44) / 0.28) : smooth((u - 0.30) / 0.22), y = wide ? smooth((u - 0.26) / 0.24) : smooth((u - 0.42) / 0.30)
        return CGRect(x: blend(a.minX, b.minX, x), y: blend(a.midY, b.midY, y) - h / 2, width: w, height: h)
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

    /// 两页都有的东西从一处走到另一处，别的照旧淡入淡出。
    private var shared: some View {
        let both = (cast.stage + cast.tops).map(\.face.id)
        let t = cast.tops.last.map { smooth(($0.weight - 0.05) / 0.9) } ?? 0
        let a = both.count == 2 ? both[0] : "", b = both.count == 2 ? both[1] : ""
        let keys = spots.keys.filter { $0.page == a && spots[SpotID(page: b, key: $0.key)] != nil && FlowSpot.share($0.key).map(cast.shared.contains) == true }
        return ZStack(alignment: .topLeading) {
            ForEach(keys, id: \.self) { id in
                let x = spots[id]!, y = spots[SpotID(page: b, key: id.key)]!, f = proxy[x.frame], g = proxy[y.frame], r = mix(f, g, t)
                switch (x.ink, y.ink) {
                case (.ring(let i), .ring(let j)) where !i.missing && !j.missing:
                    ArcRing(fraction: blend(i.fraction, j.fraction, t), colors: (j.a, j.b), diameter: r.width, line: blend(i.line, j.line, t)).position(r.middle)
                case (.segments(let list, let i), .segments(_, let j)):
                    let line = blend(i, j, t)
                    ZStack {
                        Circle().stroke(T.ink(0.06), lineWidth: line)
                        ForEach(list, id: \.name) { s in
                            Circle().trim(from: s.start, to: s.start + s.length).stroke(costFill(s.colors), style: StrokeStyle(lineWidth: line, lineCap: .round)).rotationEffect(.degrees(-90))
                        }
                    }
                    .frame(width: r.width, height: r.height).position(r.middle)
                case (.cover(let art, let ra, let sa, let dimmed, let glow), .cover(_, let rb, let sb, _, _)):
                    CoverPicture(art: art, size: r.size, round: blend(ra, rb, t), lead: blend(sa ? 0 : ra, sb ? 0 : rb, t), dimmed: dimmed, glow: glow, line: sb ? 0 : 0.10).position(r.middle)
                default:
                    Canvas { ctx, _ in Self.write(ctx, x.ink, y.ink, t, in: r, show: 1) }
                }
            }
        }
        .frame(width: size.width, height: size.height, alignment: .topLeading)
    }
}

/// 路上的封面：和 `CoverView` 同样的投影和描边，圆角可以一路收成圆。
private struct CoverPicture: View {
    let art: NSImage?, size: CGSize, round: CGFloat, lead: CGFloat, dimmed: Bool, glow: Color, line: Double
    var body: some View {
        let shape = UnevenRoundedRectangle(topLeadingRadius: lead, bottomLeadingRadius: lead, bottomTrailingRadius: round, topTrailingRadius: round, style: .continuous)
        Group {
            if let art { Image(nsImage: art).resizable().interpolation(.high).scaledToFill() }
            else { LinearGradient(colors: [T.panelTop, T.panelBottom], startPoint: .top, endPoint: .bottom) }
        }
        .frame(width: size.width, height: size.height)
        .clipShape(shape)
        .overlay(shape.strokeBorder(T.ink(line), lineWidth: 1))
        .overlay(shape.fill(.black.opacity(dimmed ? 0.42 : 0)))
        .shadow(color: T.shadow(0.6), radius: 24, y: 18)
        .shadow(color: glow.opacity(0.28), radius: 60, y: 10)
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

extension BoardPage {
    /// 翻页时怎么算：官方那三种内容整屏一起变，加了别的积木就算混搭。
    var face: PageFace {
        var shares: Set<FlowShare> = [], pure = role != .mixed
        for w in widgets {
            switch w.kind {
            case .musicCover: shares.insert(.cover); pure = pure && role == .music
            case .musicControls: if w.config.showClock { shares.insert(.clock) }; pure = pure && role == .music
            case .musicLyrics: pure = pure && role == .music
            case .clock: shares.insert(.clock)
            case .statusOverview: break
            case .quotaProvider: shares.insert(.rings(QuotaStore.providerName(w.config.provider))); pure = pure && role == .quota
            case .costOverview: if w.config.showRing { shares.insert(.total) }; pure = pure && role == .cost
            case .costDetail: pure = pure && role == .cost
            default: pure = false
            }
        }
        if trackMode == .ultrawideClassic { shares.insert(.clock) }
        return PageFace(id: id, role: role, staged: pure, shares: shares)
    }
}

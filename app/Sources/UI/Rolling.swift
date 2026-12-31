import SwiftUI

/// 会变的数值、数字和柱子怎么从旧的走到新的。
/// 每一处只有一个数 `pos`（走到第几份内容），由 `Motion.big` / `Motion.small` 带动：能打断、能倒回，停下来画的就是原来的视图。

// MARK: - 一卷内容

/// 决定新内容放在哪一格。没变就什么也不做；切回上一份就原路倒回。
final class RollDeck<V: Equatable> {
    private(set) var faces: [Int: V] = [:]
    private(set) var target = 0
    var position = 0.0
    var round = 0
    var spendPeriod: CostPeriod?
    /// 离整数这么近就当停稳，弹簧最后一点尾巴不画。
    static var tail: Double { 0.008 }

    /// `jump`：直接换成新的（第一次、刚唤醒、不许动的时候）。
    func absorb(_ v: V, jump: Bool) {
        guard let shown = faces[target] else { faces[target] = v; return }
        guard shown != v else { return }
        if jump { faces[target] = v; return }
        let low = Int(position.rounded(.down)), high = Int(position.rounded(.up))
        func free(_ i: Int) -> Bool { faces[i] == v || !(low...high).contains(i) }
        let i = faces[target - 1] == v ? target - 1 : free(target + 1) ? target + 1 : free(target - 1) ? target - 1 : high + 1
        faces[i] = v
        target = i
    }

    func settle() { faces = faces.filter { $0.key == target } }

    /// 现在画哪两份、走了多少；停着时两份相同、走了 1。
    func at(_ p: Double) -> (V, V, Double) {
        position = p
        let near = Int(p.rounded())
        if abs(p - Double(near)) < Self.tail, let v = faces[near] {
            // 停在旧的那份上、还没起步：照旧画旧的，不能先闪一下新的。
            if near != target, let new = faces[target] { return (v, new, 0) }
            return (v, v, 1)
        }
        let a = Int(p.rounded(.down)), b = a + 1
        guard let x = faces[a], let y = faces[b] else { let v = faces[target]!; return (v, v, 1) }
        // 往回走时把两份对调，内容总是「从旧到新」。
        return target <= a ? (y, x, Double(b) - p) : (x, y, p - Double(a))
    }
}

/// 内容变了就从旧的走到新的；`content(旧, 新, 走了多少)`。
struct Rolled<V: Equatable, Content: View>: View {
    let value: V
    var big: (V, V) -> Bool = { _, _ in false }
    /// 第一次出现时从这份内容走过来（换周期时多出来的行）。
    var entering: V? = nil
    var small: Animation = Motion.small
    /// 差得看不出来的变化直接换，不动。
    var same: (V, V) -> Bool = { _, _ in false }
    @ViewBuilder let content: (V, V, Double) -> Content
    @Environment(\.motion) private var motion
    @Environment(\.spendPeriod) private var spendPeriod
    @SwiftUI.State private var deck = RollDeck<V>()
    @SwiftUI.State private var pos = 0.0

    var body: some View {
        let _ = arrive()
        Frame(pos: pos) { p in
            let (a, b, q) = deck.at(p)
            content(a, b, q)
        }
        .onAppear(perform: go)
        .onChange(of: value) { go() }
    }

    private func arrive() {
        let changingPeriod = MotionGate.changingPeriod(from: deck.spendPeriod, to: spendPeriod)
        deck.spendPeriod = spendPeriod
        if deck.faces.isEmpty, let entering, motion == .full, changingPeriod { deck.absorb(entering, jump: true) }
        let quiet = MotionGate.dataQuiet && !changingPeriod
        deck.absorb(value, jump: motion != .full || quiet || (deck.faces[deck.target].map { same($0, value) } ?? false))
    }

    private func go() {
        let goal = Double(deck.target)
        guard pos != goal else { return }
        deck.round += 1
        let mine = deck.round, from = deck.faces[Int(deck.position.rounded())] ?? value
        withAnimation(big(from, value) ? Motion.big : small, completionCriteria: .removed) { pos = goal } completion: { if deck.round == mine { deck.settle() } }
    }

    private struct Frame: View, Animatable {
        var pos: Double
        @ViewBuilder let content: (Double) -> Content
        var animatableData: Double { get { pos } set { pos = newValue } }
        var body: some View { content(pos) }
    }
}

// MARK: - 数字

/// 一个数字的写法：几段不同字号、粗细的字，加颜色。
struct Figure: Equatable {
    struct Run: Equatable { var text: String; var size: CGFloat; var weight: Font.Weight; var tint: Color? = nil }
    enum Ink: Equatable { case flat(Color), fade([Color]) }
    var runs: [Run]
    var ink: Ink

    init(_ s: String, _ size: CGFloat, weight: Font.Weight = .bold, ink: Ink) { runs = [Run(text: s, size: size, weight: weight)]; self.ink = ink }
    /// 「$412」：$ 小一号、细一点。和 `costMoney` 同一种写法。
    init(money v: Double, _ size: CGFloat, dollar: CGFloat = 0.6, ink: Ink) {
        runs = [Run(text: "$", size: (size * dollar).rounded(), weight: .semibold), Run(text: v <= 0 ? "0" : Money.bare(v), size: size, weight: .heavy)]
        self.ink = ink
    }
    /// 排行、趋势里的写法：$ 用次要文字色。
    init(amount v: Double, _ size: CGFloat, dollar: CGFloat = 0.6, dollarColor: Color = T.text2, ink: Ink) {
        self.init(money: v, size, dollar: dollar, ink: ink)
        runs[0].tint = dollarColor
    }

    var text: Text { runs.dropFirst().reduce(Self.text(runs[0])) { $0 + Self.text($1) } }
    static func text(_ r: Run) -> Text { let t = num(r.text, r.size, weight: r.weight); return r.tint.map { t.foregroundStyle($0) } ?? t }
    var string: String { runs.map(\.text).joined() }
    var style: AnyShapeStyle {
        switch ink {
        case .flat(let c): AnyShapeStyle(c)
        case .fade(let c): AnyShapeStyle(LinearGradient(colors: c, startPoint: .top, endPoint: .bottom))
        }
    }

    fileprivate struct Cell { var ch: Character; var run: Run }
    fileprivate var cells: [Cell] { runs.flatMap { r in r.text.map { Cell(ch: $0, run: r) } } }
}

/// 数字变了，只有变了的那几位往上滚。`content` 给停着时的写法（对齐、缩字都写在里面）。
struct RollFigure<Content: View>: View {
    let figure: Figure
    var align: HorizontalAlignment = .leading
    var big = false
    @ViewBuilder let content: (Text) -> Content
    /// 停着时有多宽：放不下时系统会把字缩小，滚走的旧数字要从那个大小起步。
    private final class Seen { var figure: Figure?; var width: CGFloat = 0 }
    @SwiftUI.State private var seen = Seen()

    var body: some View {
        Rolled(value: figure, big: { _, _ in big }) { a, b, p in
            let rest = p >= 1 || a.string == b.string
            content(b.text).foregroundStyle(b.style).opacity(rest ? 1 : 0)
                .overlay {
                    if rest { GeometryReader { g in let _ = (seen.figure = b, seen.width = g.size.width); Color.clear }.transition(.identity) }
                    else { RollGlyphs(from: a, to: b, p: p, align: align, room: seen.figure == a ? seen.width : nil).transition(.identity) }
                }
        }
    }
}

/// 滚到一半的数字，画在新数字那一格的位置上。
struct RollGlyphs: View {
    let from: Figure, to: Figure, p: Double
    var align = HorizontalAlignment.leading
    var room: CGFloat? = nil
    private static var bleed: CGFloat { 160 }

    var body: some View {
        Canvas { ctx, size in
            Self.draw(ctx, from, to, p, in: CGRect(origin: .zero, size: size).insetBy(dx: Self.bleed, dy: Self.bleed), align: align, room: room)
        }
        .padding(-Self.bleed).allowsHitTesting(false)
    }

    static func draw(_ ctx: GraphicsContext, _ from: Figure, _ to: Figure, _ p: Double, in box: CGRect, align: HorizontalAlignment, room: CGFloat? = nil) {
        let a = Array(from.cells.reversed()), b = Array(to.cells.reversed())
        func wide(_ c: Figure.Cell) -> CGFloat { ctx.resolve(num(String(c.ch), c.run.size, weight: c.run.weight)).measure(in: huge).width }
        let wa = a.map(wide), wb = b.map(wide), sa = wa.reduce(0, +), sb = wb.reduce(0, +)
        let kb = sb > box.width + 1 ? box.width / sb : 1, ka = room.map { sa > $0 + 1 ? $0 / sa : 1 } ?? (kb < 1 ? min(1, box.width / sa) : 1)
        func right(_ w: CGFloat) -> CGFloat { align == .trailing ? box.maxX : align == .center ? box.midX + w / 2 : box.minX + w }
        // 基线按新数字整段的排版取，停稳时接得上。
        let whole = ctx.resolve(to.text), m = whole.measure(in: huge), base = box.minY + whole.firstBaseline(in: m) * kb + (box.height - m.height * kb) / 2
        let ink: GraphicsContext.Shading = switch to.ink {
        case .flat(let c): .color(c)
        case .fade(let c): .linearGradient(Gradient(colors: c), startPoint: CGPoint(x: 0, y: box.minY), endPoint: CGPoint(x: 0, y: box.maxY))
        }
        var xa = right(sa * ka), xb = right(sb * kb)
        for i in 0..<max(a.count, b.count) {
            let ca = i < a.count ? a[i] : nil, cb = i < b.count ? b[i] : nil
            let la = (ca == nil ? 0 : wa[i]) * ka, lb = (cb == nil ? 0 : wb[i]) * kb
            xa -= la; xb -= lb
            let q = unit((p - 0.05 * Double(min(i, 4))) / 0.8), x = blend(xa, xb, q), w = blend(la, lb, q)
            let z = max(ca?.run.size ?? 0, cb?.run.size ?? 0)
            func put(_ c: Figure.Cell?, _ k: CGFloat, _ dy: CGFloat, _ g: GraphicsContext) {
                guard let c else { return }
                var t = g.resolve(num(String(c.ch), c.run.size * k, weight: c.run.weight)); t.shading = c.run.tint.map { .color($0) } ?? ink
                let s = t.measure(in: huge)
                g.draw(t, at: CGPoint(x: x + (w - s.width) / 2, y: base - t.firstBaseline(in: s) + dy), anchor: .topLeading)
            }
            if let ca, let cb, ca.ch == cb.ch { put(cb, blend(ka * ca.run.size / cb.run.size, kb, q), 0, ctx); continue }
            var g = ctx
            // 窗口只有数字本身那么高：滚进滚出时不压上下两行的字。
            let foot = [ca, cb].contains { $0.map { !$0.ch.isNumber } ?? false } ? 0.12 : 0.03
            g.clip(to: Path(CGRect(x: min(x, x + w) - 4, y: base - z * 0.80, width: max(w, 1) + 8, height: z * (0.80 + foot))))
            if q < 1 { put(ca, ka, -q * z * 0.95, g) }
            if q > 0 { put(cb, kb, (1 - q) * z * 0.95, g) }
        }
    }
    private static let huge = CGSize(width: 9999, height: 9999)
}

/// 一行字整行翻成另一行（周期名、模型名）。
struct RollLine<Content: View>: View {
    let line: String
    var big = false
    @ViewBuilder let content: (String) -> Content
    var body: some View {
        Rolled(value: line, big: { _, _ in big }, entering: "") { a, b, p in
            ZStack(alignment: .leading) {
                if p < 1 {
                    content(b).modifier(Flip(show: p, up: false)).transition(.identity)
                    content(a).modifier(Flip(show: 1 - p, up: true)).transition(.identity)
                } else { content(b).transition(.identity) }
            }
        }
    }
}

/// 重置时间、还剩多久：重置了才翻过去；平时每分钟往下数，直接换字。
struct ResetLine<Content: View>: View {
    let line: String, at: Date?
    var align = Alignment.leading
    @ViewBuilder let content: (String) -> Content
    private struct Face: Equatable { var line: String; var at: Date? }
    var body: some View {
        Rolled(value: Face(line: line, at: at), same: { abs(($0.at ?? .distantPast).timeIntervalSince($1.at ?? .distantPast)) < 600 }) { a, b, p in
            Between(p: p, trailing: align == .trailing) {
                if p < 1 {
                    content(b.line).modifier(Flip(show: p, up: false)).transition(.identity)
                    content(a.line).modifier(Flip(show: 1 - p, up: true)).transition(.identity)
                } else { content(b.line).transition(.identity) }
            }
        }
    }
}

/// 新旧两行（先新后旧）叠在一起，宽度从旧的走到新的，旁边的东西不跳。停着只有一行，就是它自己。
private struct Between: Layout {
    let p: Double, trailing: Bool
    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        let s = subviews.map { $0.sizeThatFits(proposal) }
        guard let new = s.first else { return .zero }
        return s.count < 2 ? new : CGSize(width: blend(s[1].width, new.width, p), height: max(s[1].height, new.height))
    }
    func placeSubviews(in b: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        for v in subviews { v.place(at: CGPoint(x: trailing ? b.maxX : b.minX, y: b.minY), anchor: trailing ? .topTrailing : .topLeading, proposal: proposal) }
    }
    func explicitAlignment(of guide: VerticalAlignment, in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGFloat? {
        subviews.first?.dimensions(in: proposal)[explicit: guide]
    }
}

/// 左栏的「N 项偏快」：有了就让出一行，没了就收回这一行，下面的字跟着平移，不跳。
struct WarnRoom: View {
    let text: String?
    let top: CGFloat
    var body: some View {
        Rolled(value: text ?? "") { a, b, p in
            let shown = b.isEmpty ? a : b, k = a.isEmpty ? p : 1 - p
            if p == 1 || !a.isEmpty && !b.isEmpty {
                if !b.isEmpty { WarnLine(text: p < 0.5 ? a : b).pageText().padding(.top, top) }
            } else {
                Squash(k: k) { WarnLine(text: shown).modifier(Flip(show: smooth((k - 0.4) / 0.6), up: true)).padding(.top, top) }.transition(.identity)
            }
        }
    }
}
/// 只占原来高度（或宽度）的一部分。
struct Squash: Layout {
    let k: Double
    var across = false
    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        let s = subviews.first?.sizeThatFits(across ? .unspecified : proposal) ?? .zero
        return across ? CGSize(width: s.width * k, height: s.height) : CGSize(width: s.width, height: s.height * k)
    }
    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        subviews.first?.place(at: bounds.origin, anchor: .topLeading, proposal: .unspecified)
    }
}

/// 在自己这一行里露出来：0 完全翻走，1 停着。始终是实心字。
struct Flip: ViewModifier {
    let show: Double, up: Bool
    func body(content: Content) -> some View {
        content.visualEffect { [show, up] v, g in v.offset(y: show >= 1 ? 0 : (1 - show) * (up ? -1 : 1) * g.size.height * 1.05) }
            .clipShape(FlipWindow(open: show >= 1))
    }
}
private struct FlipWindow: Shape {
    let open: Bool
    func path(in r: CGRect) -> Path { Path(open ? r.insetBy(dx: -400, dy: -400) : r.insetBy(dx: -8, dy: 0)) }
}

// MARK: - 柱子

/// 一段柱子：哪一天、在图里的位置，外加整根柱子的圆角外框（叠柱只露出外框里的部分）。
struct BarPiece: Equatable {
    var day: Int, source: String
    var rect: CGRect
    var column: CGRect, radius: CGFloat
    var colors: Pair
    var opacity: Double
    var glow: Double = 0, glowRadius: CGFloat = 9
    var flat = false
    struct Pair: Equatable { var a: Color, b: Color; init(_ c: (Color, Color)) { a = c.0; b = c.1 } }
}

/// 从一组柱子走到另一组：天数不同就是一根裂成几根（或几根并回一根），天数一样就只是长高变矮。
struct BarMorph: View {
    let from: [BarPiece], to: [BarPiece], p: Double

    /// 细的那组有几根，画面上就有几根；粗的那组每根由相邻几根重叠着扮演。
    static func pairs(_ a: Int, _ b: Int) -> [(Int, Int)] {
        let n = max(a, b)
        return (0..<n).map { ($0 * a / n, $0 * b / n) }
    }

    var body: some View {
        Canvas { ctx, size in
            let na = (from.map(\.day).max() ?? -1) + 1, nb = (to.map(\.day).max() ?? -1) + 1
            guard na > 0, nb > 0 else { return }
            let a = Dictionary(grouping: from, by: \.day), b = Dictionary(grouping: to, by: \.day), pairs = Self.pairs(na, nb)
            let splits = na != nb
            var ctx = ctx
            ctx.translateBy(x: Self.bleed, y: Self.bleed)
            /// 同一个透明度的柱子放进一层里再整层变淡，叠在一起的几根不会越叠越亮。
            var layers: [(alpha: Double, draw: (GraphicsContext) -> Void)] = []
            for (j, (i, k)) in pairs.enumerated() {
                let q = splits ? unit((p - 0.12 * Double(j) / Double(pairs.count)) / 0.86) : p
                let x = a[i] ?? [], y = b[k] ?? []
                for s in Self.sources(x, y) {
                    let u = x.first { $0.source == s }, v = y.first { $0.source == s }
                    let f = u ?? Self.flat(v!), t = v ?? Self.flat(u!)
                    let last = j == pairs.count - 1
                    let alpha = blend(f.opacity, t.opacity, q)
                    let rect = Self.mix(f.rect, t.rect, q), column = Self.mix(f.column, t.column, q), r = blend(f.radius, t.radius, q)
                    let glow = last ? blend(f.glow, t.glow, q) : 0
                    layers.append((alpha, { c in
                        var c = c
                        if glow > 0 { c.addFilter(.shadow(color: t.colors.a.opacity(glow), radius: t.glowRadius)) }
                        c.drawLayer { c in
                            c.clip(to: Path(roundedRect: column, cornerRadius: min(r, column.width / 2, column.height / 2), style: .continuous))
                            c.fill(Path(rect), with: t.flat ? .color(t.colors.a) : .linearGradient(Gradient(colors: [t.colors.b, t.colors.a]), startPoint: CGPoint(x: 0, y: rect.minY), endPoint: CGPoint(x: 0, y: rect.maxY)))
                        }
                    }))
                }
            }
            let dim = layers.map(\.alpha).min() ?? 1
            ctx.drawLayer { c in
                c.opacity = dim
                c.drawLayer { c in for l in layers where l.alpha <= dim + 0.001 { l.draw(c) } }
            }
            for l in layers where l.alpha > dim + 0.001 { ctx.drawLayer { c in c.opacity = l.alpha; c.drawLayer { l.draw($0) } } }
        }
        .padding(-Self.bleed).allowsHitTesting(false)
    }
    private static let bleed: CGFloat = 40

    private static func sources(_ a: [BarPiece], _ b: [BarPiece]) -> [String] {
        var out = a.map(\.source)
        for s in b.map(\.source) where !out.contains(s) { out.append(s) }
        return out
    }
    /// 另一边没有这一段：从自己的底边长出来。
    private static func flat(_ v: BarPiece) -> BarPiece {
        var f = v
        f.rect = CGRect(x: v.rect.minX, y: v.rect.maxY, width: v.rect.width, height: 0)
        return f
    }
    private static func mix(_ a: CGRect, _ b: CGRect, _ k: Double) -> CGRect {
        let bottom = blend(a.maxY, b.maxY, k), h = blend(a.height, b.height, k), w = blend(a.width, b.width, k)
        return CGRect(x: blend(a.midX, b.midX, k) - w / 2, y: bottom - h, width: w, height: h)
    }
}

/// 柱子下面那排日期换周期：旧的往上翻走，新的翻进来，「今天」滑到新位置。
struct DayMorph: View {
    let from: [String], to: [String], p: Double
    let size: CGFloat
    var plain = T.text3, today = T.text
    var body: some View {
        GeometryReader { (g: GeometryProxy) in
            let out = unit(p / 0.45), into = unit((p - 0.5) / 0.45)
            let left = Double(from.count) - 0.5, right = Double(to.count) - 0.5
            let x = blend(left / Double(max(from.count, 1)), right / Double(max(to.count, 1)), p) * g.size.width
            ZStack(alignment: .topLeading) {
                row(Array(from.dropLast()), of: from.count, g.size).modifier(Flip(show: 1 - out, up: true))
                row(Array(to.dropLast()), of: to.count, g.size).modifier(Flip(show: into, up: false))
                if let last = to.last {
                    tx(last, size, bold: true).foregroundStyle(today).fixedSize().position(x: x, y: g.size.height / 2)
                }
            }
        }
    }
    private func row(_ s: [String], of n: Int, _ size: CGSize) -> some View {
        ZStack {
            ForEach(Array(s.enumerated()), id: \.offset) { i, t in
                let x: CGFloat = (CGFloat(i) + 0.5) / CGFloat(max(n, 1)) * size.width
                if !t.isEmpty { tx(t, self.size, bold: false).foregroundStyle(plain).fixedSize().position(x: x, y: size.height / 2) }
            }
        }
        .frame(width: size.width, height: size.height)
    }
}

/// 一排柱子：停着画 `rest`（原来的视图），变了就由 `BarMorph` 走过去。天数变了是大变化（一根裂成几根），天数不变只是长高变矮。
struct BarRow<Rest: View>: View {
    let pieces: (CGSize) -> [BarPiece]
    let count: Int
    @ViewBuilder let rest: Rest
    private struct Face: Equatable {
        var count: Int; var size: CGSize; var pieces: [BarPiece]
        static func recount(_ a: Face, _ b: Face) -> Bool { a.count != b.count }
        static func resized(_ a: Face, _ b: Face) -> Bool { a.size != b.size && a.count == b.count }
    }
    var body: some View {
        GeometryReader { g in
            Rolled(value: Face(count: count, size: g.size, pieces: pieces(g.size)), big: Face.recount, same: Face.resized) { (a: Face, b: Face, p: Double) in
                ZStack {
                    rest.opacity(p < 1 ? 0 : 1)
                    if p < 1 { BarMorph(from: a.pieces, to: b.pieces, p: p).transition(.identity) }
                }
            }
        }
    }
}

/// 柱子下面的日期：换周期时翻过去；只是过了一天不动。
struct DayRow<Rest: View>: View {
    let labels: [String]
    let size: CGFloat
    var plain = T.text3, today = T.text
    @ViewBuilder let rest: Rest
    var body: some View {
        Rolled(value: labels, big: { (x: [String], y: [String]) in x.count != y.count }, same: { (x: [String], y: [String]) in x.count == y.count }) { (a: [String], b: [String], p: Double) in
            // 盖在上面，不占地方：路上高度和停着时一样，柱子才不会被压矮。
            rest.opacity(p < 1 ? 0 : 1).overlay { if p < 1 { DayMorph(from: a, to: b, p: p, size: size, plain: plain, today: today).transition(.identity) } }
        }
    }
}

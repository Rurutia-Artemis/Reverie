import SwiftUI

/// 没放歌时的整屏时钟「天色」：数字站在地平线上，水里是断开的倒影；白天有太阳，夜里有月亮和固定的星星。
/// 整张画自带颜色，不跟主题走。每分钟只重画一次，两次之间全部静止。

// MARK: - 颜色

/// 不经过 SwiftUI 的颜色，好按时间插值，也好测。
struct SkyRGB: Equatable {
    var r: Double, g: Double, b: Double
    init(_ hex: UInt32) {
        r = Double(hex >> 16 & 0xFF) / 255; g = Double(hex >> 8 & 0xFF) / 255; b = Double(hex & 0xFF) / 255
    }
    func mixed(_ o: SkyRGB, _ k: Double) -> SkyRGB {
        var c = self
        c.r += (o.r - r) * k; c.g += (o.g - g) * k; c.b += (o.b - b) * k
        return c
    }
    func color(_ a: Double = 1) -> Color { Color(.sRGB, red: r, green: g, blue: b, opacity: a) }
}

/// 某个钟点的天和水。时间表照定稿（clock-source.html 的 SKY）。
struct SkyTone: Equatable {
    var top, middle, horizon, water, deep: SkyRGB

    private static let table: [(hour: Double, c: [UInt32])] = [
        (0, [0x070B1E, 0x121B3F, 0x26305F, 0x0B1230, 0x050816]),
        (4.6, [0x0D1433, 0x2B2C62, 0x5A4A7C, 0x141A40, 0x080C22]),
        (6.2, [0x27406F, 0xA8677F, 0xF2A76F, 0x5B5570, 0x1B2745]),
        (8.5, [0x1E5C9E, 0x4B93C6, 0xA6CFDB, 0x2F7196, 0x123F5E]),
        (14.5, [0x1A5AA3, 0x3F8CC8, 0x93C6DD, 0x286C97, 0x103B5B]),
        (17, [0x27578F, 0x8A8BA0, 0xF0B27A, 0x4A6480, 0x1B3550]),
        (18, [0x2B3A6E, 0xC2606B, 0xFF9A5C, 0x5A3F5F, 0x1C2140]),
        (19.3, [0x141B45, 0x4B3A78, 0xB0607C, 0x2A2550, 0x0D1030]),
        (21, [0x080D24, 0x17204A, 0x333A70, 0x0E1536, 0x060A1C]),
        (24, [0x070B1E, 0x121B3F, 0x26305F, 0x0B1230, 0x050816]),
    ]

    static func at(_ hour: Double) -> SkyTone {
        let i = max(0, min(table.count - 2, (table.firstIndex { $0.hour > hour } ?? table.count) - 1))
        let a = table[i], b = table[i + 1], k = unit((hour - a.hour) / (b.hour - a.hour))
        let c = (0..<5).map { SkyRGB(a.c[$0]).mixed(SkyRGB(b.c[$0]), k) }
        return SkyTone(top: c[0], middle: c[1], horizon: c[2], water: c[3], deep: c[4])
    }
}

func unit(_ x: Double) -> Double { min(1, max(0, x)) }
func blend(_ a: Double, _ b: Double, _ k: Double) -> Double { a + (b - a) * k }
/// 两头都平的 0…1。
func smooth(_ x: Double) -> Double { let t = unit(x); return t * t * (3 - 2 * t) }

// MARK: - 版式

/// 四种比例各自的位置。带鱼屏、16:9、竖屏照定稿；4:3 由 16:9 推出来。
struct SkyLayout: Equatable {
    let size: CGSize
    let stacked: Bool           // 竖屏：时和分上下两行，不画冒号
    let horizon: CGFloat
    let digit: CGFloat          // 数字字号
    let sun: CGFloat            // 太阳半径
    let sunRise: CGFloat        // 太阳最高能升到多高（占地平线高度）
    let glints: Int             // 太阳在水里的碎光条数
    let ripples: Int            // 倒影断成几条
    let dateSize: CGFloat
    let dateBaseline: CGFloat
    let margin: CGFloat
    let maxDigits: CGFloat      // 一行数字最宽多少，超过就整体缩

    init(_ size: CGSize) {
        self.size = size
        let w = size.width, h = size.height
        switch BoardCanvas(screen: size).profile {
        case .ultrawide:
            let u = h / 528
            stacked = false; horizon = (h * 0.77).rounded(); digit = 400 * u; sun = 86 * u; sunRise = 0.74; glints = 6; ripples = 9
            dateSize = 38 * u; dateBaseline = 76 * u; margin = 56 * u
        case .landscape:
            let u = min(w / 1280, h / 720)
            stacked = false; horizon = (h * 0.70).rounded(); digit = 400 * u; sun = 84 * u; sunRise = 0.74; glints = 8; ripples = 9
            dateSize = 32 * u; dateBaseline = 84 * u; margin = 56 * u
        case .square:
            // 比 16:9 窄，数字按宽度收；地平线略抬高一点，水面多留些。
            let u = min(w / 1024, h / 768)
            stacked = false; horizon = (h * 0.67).rounded(); digit = 336 * u; sun = 84 * u; sunRise = 0.67; glints = 10; ripples = 9
            dateSize = 32 * u; dateBaseline = 84 * u; margin = 52 * u
        case .portrait:
            let u = min(w / 720, h / 1100)
            stacked = true; horizon = (h * 0.60).rounded(); digit = 380 * u; sun = 96 * u; sunRise = 0.80; glints = 13; ripples = 18
            dateSize = 34 * u; dateBaseline = h - 64 * u; margin = 40 * u
        }
        maxDigits = w - 2 * margin
    }

    var digitsTop: CGFloat { horizon - digit * (stacked ? 1.54 : 0.74) }

    /// 「别的 App 在播放」放这里：横屏在左上、和日期同一行，在数字和正午的太阳上方；竖屏在倒影和日期之间的水面上。
    var hintFrame: CGRect {
        if stacked {
            let top = horizon + digit * 0.76, bottom = dateBaseline - dateSize * 1.6
            return CGRect(x: margin, y: top, width: size.width - 2 * margin, height: bottom - top)
        }
        let height = dateSize * 2.4
        return CGRect(x: margin, y: dateBaseline - dateSize * 0.36 - height / 2, width: size.width - 3 * margin - dateSize * 7.2, height: height)
    }
    var dateFrame: CGRect {
        let w = dateSize * 7.2, h = dateSize * 1.2
        return CGRect(x: stacked ? (size.width - w) / 2 : size.width - margin - w, y: dateBaseline - dateSize, width: w, height: h)
    }

    // 太阳和月亮

    struct Body: Equatable { var day: Bool; var center: CGPoint; var radius: CGFloat; var low: Double }
    func body(at hour: Double) -> Body {
        let day = hour >= 5.6 && hour < 18.7
        let f = day ? (hour - 5.6) / 13.1 : ((hour + 24 - 18.7).truncatingRemainder(dividingBy: 24)) / 10.9
        let y = horizon + sun * 0.6 - sin(.pi * f) * (horizon * sunRise + sun * 0.1)
        return Body(day: day, center: CGPoint(x: blend(size.width * 0.07, size.width * 0.93, f), y: y), radius: sun * (day ? 1 : 0.72),
                    low: 1 - unit((horizon - y) / (horizon * 0.6)))
    }
}

/// 一天里的第几分钟，按界面用的时区。
func skyMinute(_ now: Date) -> Int {
    var c = Calendar(identifier: .gregorian); c.timeZone = TimeText.timeZone
    let p = c.dateComponents([.hour, .minute], from: now)
    return (p.hour ?? 0) * 60 + (p.minute ?? 0)
}

// MARK: - 天、太阳、水

/// 背景只跟分钟和尺寸走。全用系统的渐变和形状图层拼，不为整屏留一张位图，停着时几乎不占内存。
struct SkyPicture: View, Equatable {
    let minute: Int
    let size: CGSize

    var body: some View {
        let hour = Double(minute) / 60, s = SkyLayout(size), tone = SkyTone.at(hour), hz = s.horizon, w = size.width, h = size.height
        let night = unit(hour < 6 ? (6 - hour) / 1.4 : (hour - 18.6) / 1.6)
        let sun = s.body(at: hour), c = sun.center, unitCenter = UnitPoint(x: c.x / w, y: c.y / hz)
        let disc = sun.day ? SkyRGB(0xFFDD80).mixed(SkyRGB(0xFFD9A0), sun.low) : SkyRGB(0xE9EDFF)
        let halo = sun.day ? SkyRGB(0xFFF0C8).mixed(SkyRGB(0xFF9A5C), sun.low) : SkyRGB(0xAFC0FF)
        ZStack(alignment: .topLeading) {
            ZStack(alignment: .topLeading) {
                LinearGradient(stops: [.init(color: tone.top.color(), location: 0), .init(color: tone.middle.color(), location: 0.6), .init(color: tone.horizon.color(), location: 1)],
                               startPoint: .top, endPoint: .bottom)
                if night > 0 {
                    ForEach(0..<4, id: \.self) { n in Stars(group: n, depth: hz * 0.82).fill(.white.opacity(night * (0.25 + Double(n) * 0.16))) }
                }
                RadialGradient(stops: [.init(color: halo.color(sun.day ? 0.5 : 0.22), location: 0), .init(color: halo.color(sun.day ? 0.16 : 0.06), location: 0.35),
                                       .init(color: halo.color(0), location: 1)],
                               center: unitCenter, startRadius: s.sun * 0.7, endRadius: s.sun * (sun.day ? 6 : 3.4))
                dot(c.x, c.y, sun.radius, disc.color())
                if !sun.day {
                    dot(c.x - 0.2 * s.sun, c.y - 0.15 * s.sun, 0.15 * s.sun, Self.crater)
                    dot(c.x + 0.22 * s.sun, c.y + 0.18 * s.sun, 0.1 * s.sun, Self.crater)
                    dot(c.x + 0.1 * s.sun, c.y - 0.32 * s.sun, 0.08 * s.sun, Self.crater)
                }
            }
            .frame(width: w, height: hz, alignment: .topLeading).clipped()
            LinearGradient(colors: [tone.water.color(), tone.deep.color()], startPoint: .top, endPoint: .bottom)
                .frame(width: w, height: h - hz).offset(y: hz)
            ForEach(0..<s.glints, id: \.self) { j in
                let k = Double(j) / Double(s.glints), long = s.sun * (1.7 - k * 1.2) * (j % 2 == 1 ? 0.72 : 1)
                RoundedRectangle(cornerRadius: 2.5).fill(disc.color((sun.day ? 0.6 : 0.3) * (1 - k) * unit(0.35 + sun.low * 0.7)))
                    .frame(width: long, height: 5).offset(x: c.x - long / 2, y: hz + 13 + Double(j) * (h - hz - 26) / Double(s.glints))
            }
        }
        .frame(width: w, height: h, alignment: .topLeading)
    }

    private static let crater = SkyRGB(0x96A5D7).color(0.35)
    private func dot(_ x: Double, _ y: Double, _ r: Double, _ color: Color) -> some View {
        Circle().fill(color).frame(width: 2 * r, height: 2 * r).offset(x: x - r, y: y - r)
    }

    /// 固定的散点：同一颗星永远在同一处。按亮度分四组，一组一个形状。
    private struct Stars: Shape {
        let group: Int, depth: Double
        func path(in rect: CGRect) -> Path {
            var p = Path()
            for n in stride(from: group, to: 90, by: 4) {
                let r = 0.8 + Double(n % 5) * 0.35, x = scatter(n, 127.1) * rect.width, y = scatter(n, 311.7) * depth
                p.addEllipse(in: CGRect(x: x - r, y: y - r, width: 2 * r, height: 2 * r))
            }
            return p
        }
        private func scatter(_ n: Int, _ k: Double) -> Double { let v = sin(Double(n) * k) * 43758.5; return v - v.rounded(.down) }
    }
}

// MARK: - 数字

/// 歌名上方的小时间、小日期在画布上的位置；大数字收到这里。
struct SmallClockAnchor { var clock: Anchor<CGRect>?; var date: Anchor<CGRect>? }
struct SmallClockKey: PreferenceKey {
    static let defaultValue = SmallClockAnchor()
    static func reduce(value: inout SmallClockAnchor, nextValue: () -> SmallClockAnchor) {
        let n = nextValue()
        value.clock = value.clock ?? n.clock; value.date = value.date ?? n.date
    }
}
struct SmallClock: Equatable { var clock: CGRect; var date: CGRect? }

/// 大数字和日期。`shrink` 0 是整屏时钟，1 正好落在歌名上方的小时间上；中间每个数字各走各的直线。
/// 没有小时间可去（积木里关了时钟）就沉到地平线下面。
struct SkyNumerals: View, Animatable {
    enum Part { case digits, reflection }
    let part: Part
    let old: String             // 换分钟时正在滚走的时间；平时和 now 一样
    let now: String             // HH:mm
    var roll: Double = 1        // 0 还是旧时间，1 新时间到位
    var shrink: Double = 0
    var small: SmallClock?
    /// 小时间在封面下面：日期要绕过封面和数字走。
    var under = false
    var date = ""
    /// 倒影收掉多少：翻到别的页时数字一走倒影就从下往上收干净。
    var drain = 0.0
    /// 指定数字和日期的颜色：翻页时底下一半天色一半浅底，外面按底色分两份画。
    var tone: Color?
    let size: CGSize

    var animatableData: AnimatablePair<Double, Double> {
        get { .init(roll, shrink) }
        set { roll = newValue.first; shrink = newValue.second }
    }

    var body: some View {
        let s = SkyLayout(size)
        switch part {
        case .digits:
            ZStack(alignment: .topLeading) {
                Canvas { ctx, _ in digits(ctx, s) }
                    .shadow(color: SkyRGB(0x000A28).color(0.22 * (1 - unit(shrink * 1.6))), radius: 20)
                    .mask(alignment: .top) { Rectangle().frame(height: s.horizon + (small == nil ? 0 : shrink * size.height)) }
                Canvas { ctx, _ in dateLine(ctx, s) }
            }
            .frame(width: size.width, height: size.height)
        case .reflection:
            Canvas { ctx, _ in reflection(ctx, s) }
                .frame(width: size.width, height: size.height)
        }
    }

    /// 停着时数字、倒影、日期画在两小块里，两次换分钟之间不再重画。
    var resting: some View {
        let s = SkyLayout(size), w = min(size.width, s.digit * (s.stacked ? 1.7 : 3) + 80).rounded(), x = ((size.width - w) / 2).rounded()
        let day = s.dateFrame.insetBy(dx: -20, dy: -8).integral
        return ZStack(alignment: .topLeading) {
            Canvas { ctx, _ in
                var ctx = ctx
                ctx.translateBy(x: -x, y: 0)
                reflection(ctx, s, line: false)
                ctx.drawLayer { c in
                    c.clip(to: Path(CGRect(x: 0, y: 0, width: size.width, height: s.horizon)))
                    c.addFilter(.shadow(color: SkyRGB(0x000A28).color(0.22), radius: 20))
                    c.drawLayer { digits($0, s) }
                }
            }
            .frame(width: w, height: size.height).offset(x: x)
            Canvas { ctx, _ in
                var ctx = ctx
                ctx.translateBy(x: -day.minX, y: -day.minY)
                dateLine(ctx, s)
            }
            .frame(width: day.width, height: day.height).offset(x: day.minX, y: day.minY)
            Rectangle().fill(.white.opacity(0.22)).frame(width: size.width, height: 2).offset(y: s.horizon - 1)
        }
        .frame(width: size.width, height: size.height, alignment: .topLeading)
    }

    private func reflection(_ ctx: GraphicsContext, _ s: SkyLayout, line: Bool = true) {
        // 竖屏的日期要从水面升上来：倒影先从下往上收干净，给它让路（停止时日期走了倒影才回来）。
        let depth = min(s.size.height - s.horizon, s.digit * 0.72) * (s.stacked ? 1 - smooth(shrink / 0.2) : 1) * (1 - drain)
        guard depth > 0.5 else { return }
        var cut = Path()
        for j in 0..<s.ripples {
            let step = depth / Double(s.ripples)
            cut.addRect(CGRect(x: 0, y: s.horizon + Double(j) * step + 2, width: size.width, height: step * (0.82 - Double(j) * 0.05 * 9 / Double(s.ripples))))
        }
        var c = ctx
        c.clip(to: cut)
        c.opacity = 0.2
        c.translateBy(x: 0, y: s.horizon * 2)
        c.scaleBy(x: 1, y: -1)
        c.drawLayer { digits($0, s) }
        if line { ctx.fill(Path(CGRect(x: 0, y: s.horizon - 1, width: size.width, height: 2)), with: .color(.white.opacity(0.22))) }
    }

    private static func face(_ s: String, _ size: CGFloat) -> Text {
        Text(verbatim: s).font(schemeFont(.latin, size: size, bold: true, weight: .heavy))
    }

    /// 这一帧每个数字站在哪、多大。
    private struct Placed {
        var glyphs: [Character: (GraphicsContext.ResolvedText, CGSize, CGFloat)] = [:]
        var spots: [(CGPoint, CGFloat)] = []
        var colon = (CGPoint.zero, CGFloat(1))
        /// 最右边那个数字的右边缘。
        var right: CGFloat = 0
    }

    private func placed(_ ctx: GraphicsContext, _ s: SkyLayout) -> Placed? {
        let z = s.digit, base = s.horizon - 2
        let a = Array(old.filter(\.isNumber)), b = Array(now.filter(\.isNumber))
        guard a.count == 4, b.count == 4 else { return nil }
        let ink = tone ?? (small == nil ? Color.white : Self.ink(shrink))
        var glyphs: [Character: (GraphicsContext.ResolvedText, CGSize, CGFloat)] = [:]
        for ch in Set(a + b) {
            var t = ctx.resolve(Self.face(String(ch), z)); t.shading = .color(ink)
            let m = t.measure(in: CGSize(width: 9999, height: 9999))
            glyphs[ch] = (t, m, t.firstBaseline(in: m))
        }
        let wide = (0..<4).map { i in blend(glyphs[a[i]]!.1.width, glyphs[b[i]]!.1.width, unit(roll)) }
        let gap = s.stacked ? 0 : z * 0.34
        // 大时钟上每个数字的中心和基线
        var big: [CGPoint] = [], fit = 1.0, colon = CGPoint.zero
        if s.stacked {
            fit = min(1, s.maxDigits / max(wide[0] + wide[1], wide[2] + wide[3]))
            for row in 0..<2 {
                let l = wide[row * 2], r = wide[row * 2 + 1], x = size.width / 2 - (l + r) / 2 * fit, y = row == 0 ? base - z * 0.798 : base
                big += [CGPoint(x: x + l / 2 * fit, y: y), CGPoint(x: x + (l + r / 2) * fit, y: y)]
            }
            colon = CGPoint(x: size.width / 2, y: base - z * 0.76)
        } else {
            let total = wide.reduce(gap, +)
            fit = min(1, s.maxDigits / total)
            var x = size.width / 2 - total / 2 * fit
            for i in 0..<4 {
                big.append(CGPoint(x: x + wide[i] / 2 * fit, y: base)); x += wide[i] * fit
                if i == 1 { colon = CGPoint(x: x + gap / 2 * fit, y: base); x += gap * fit }
            }
        }
        // 小时间上每个数字的中心和基线
        var tiny: [CGPoint] = [], tinyColon = CGPoint.zero, ratio = 1.0
        if let small, shrink > 0 {
            let full = Self.small(ctx, now), k = small.clock.width / max(1, full.width), y = small.clock.minY + full.baseline * k
            ratio = T.Size.clock * k / z
            let edges = (0...5).map { $0 == 0 ? 0 : Self.small(ctx, String(now.prefix($0))).width * k }
            for i in [0, 1, 3, 4] { tiny.append(CGPoint(x: small.clock.minX + (edges[i] + edges[i + 1]) / 2, y: y)) }
            tinyColon = CGPoint(x: small.clock.minX + (edges[2] + edges[3]) / 2, y: y)
        }
        let sink = small == nil ? shrink * z * (s.stacked ? 1.7 : 0.85) : 0
        func place(_ from: CGPoint, _ to: CGPoint?) -> (CGPoint, CGFloat) {
            guard let to else { return (CGPoint(x: from.x, y: from.y + sink), fit) }
            return (CGPoint(x: blend(from.x, to.x, shrink), y: blend(from.y, to.y, shrink)), blend(fit, ratio, shrink))
        }
        /// 竖屏的上下两行要并成一行：先左右错开，再对齐高度，两行不会叠在一起。
        func merge(_ i: Int) -> (CGPoint, CGFloat) {
            func middle(_ p: [CGPoint]) -> CGPoint { CGPoint(x: p.map(\.x).reduce(0, +) / 4, y: p.map(\.y).reduce(0, +) / 4) }
            let a = middle(big), b = middle(tiny), k = blend(fit, ratio, shrink)
            let side = blend((big[i].x - a.x) / fit, (tiny[i].x - b.x) / ratio, smooth(shrink / 0.55))
            let up = blend((big[i].y - a.y) / fit, (tiny[i].y - b.y) / ratio, smooth((shrink - 0.4) / 0.55))
            return (CGPoint(x: blend(a.x, b.x, shrink) + side * k, y: blend(a.y, b.y, shrink) + up * k), k)
        }
        // 左右错开时最左边的数字也留在画面里。
        var merged = s.stacked && !tiny.isEmpty ? (0..<4).map(merge) : []
        if let edge = merged.indices.map({ merged[$0].0.x - wide[$0] / 2 * merged[$0].1 }).min(), edge < 20 { for i in merged.indices { merged[i].0.x += 20 - edge } }
        let spots = !merged.isEmpty ? merged : (0..<4).map { place(big[$0], tiny.isEmpty ? nil : tiny[$0]) }
        return Placed(glyphs: glyphs, spots: spots, colon: place(colon, tiny.isEmpty ? nil : tinyColon), right: spots[3].0.x + wide[3] / 2 * spots[3].1)
    }

    private func digits(_ ctx: GraphicsContext, _ s: SkyLayout) {
        guard let at = placed(ctx, s) else { return }
        let z = s.digit, glyphs = at.glyphs, a = Array(old.filter(\.isNumber)), b = Array(now.filter(\.isNumber))
        let ink = tone ?? (small == nil ? Color.white : Self.ink(shrink))
        for i in 0..<4 {
            let (p, k) = at.spots[i]
            var c = ctx
            c.translateBy(x: p.x, y: p.y); c.scaleBy(x: k, y: k)
            func put(_ ch: Character, _ dy: CGFloat, _ c: GraphicsContext) {
                let (t, m, y) = glyphs[ch]!
                c.draw(t, at: CGPoint(x: -m.width / 2, y: dy - y), anchor: .topLeading)
            }
            if a[i] == b[i] || roll >= 1 { put(b[i], 0, c); continue }
            c.clip(to: Path(CGRect(x: -z, y: -z * 0.82, width: 2 * z, height: z * 0.92)))
            put(a[i], -roll * z * 1.12, c)
            put(b[i], (1 - roll) * z * 1.12, c)
        }
        let (p, k) = at.colon
        let show = s.stacked ? (small == nil ? 0 : smooth((shrink - 0.92) / 0.08)) : 1
        if show > 0 {
            let r = z * 0.057 * k * show * (small == nil ? 1 : blend(1, 1.4, shrink))       // 小时间的冒号按比例更粗，到位时接上
            for d in [-1.0, 1] {
                let y = p.y - z * (small == nil ? 0.36 : blend(0.36, 0.275, shrink)) * k + d * z * 0.17 * k
                ctx.fill(Path(roundedRect: CGRect(x: p.x - r, y: y - r, width: 2 * r, height: 2 * r), cornerRadius: r * 0.55), with: .color(ink))
            }
        }
    }

    private func dateLine(_ ctx: GraphicsContext, _ s: SkyLayout) {
        var t = ctx.resolve(tx(date, s.dateSize, bold: false))
        let m = t.measure(in: CGSize(width: 9999, height: 9999)), y = t.firstBaseline(in: m)
        let from = CGPoint(x: s.stacked ? (size.width - m.width) / 2 : size.width - s.margin - m.width, y: s.dateBaseline - y)
        var c = ctx
        if let to = small?.date {
            let end = to.width / max(1, m.width), at: CGPoint, k: CGFloat
            if s.stacked {
                // 竖屏从底下上来：先让到数字右边，再一路贴着数字右侧升到位，不穿过数字。
                let gap = to.minX - (small?.clock.maxX ?? to.minX), beside = (placed(ctx, s)?.right ?? from.x) + gap + 26 * (1 - shrink)
                k = blend(1, end, shrink)
                at = CGPoint(x: min(blend(from.x, beside, smooth((shrink - 0.3) / 0.3)), size.width - 20 - m.width * k), y: blend(from.y, to.minY, shrink))
            } else if under {
                // 先沿右边落到封面下沿以下，再往左靠过去。
                k = blend(1, end, shrink)
                at = CGPoint(x: blend(from.x, to.minX, shrink * shrink), y: blend(from.y, to.minY, 1 - pow(1 - shrink * shrink / (shrink + 0.04) * 1.04, 2.2)))
            } else {
                let late = pow(shrink, 1.5)       // 比数字晚一点到，不会先贴上去
                k = blend(1, end, late)
                at = CGPoint(x: blend(from.x, to.minX, late), y: blend(from.y, to.minY, late))
            }
            t.shading = .color(tone ?? Self.ink(shrink, from: 0.95, end: T.textOnCover))
            c.translateBy(x: at.x, y: at.y)
            c.scaleBy(x: k, y: k)
        } else {
            // 没有去处：从自己那条边出去，不变淡。
            t.shading = .color((tone ?? .white).opacity(0.95))
            c.translateBy(x: from.x, y: from.y + (s.stacked ? 1 : -1) * shrink * (s.stacked ? size.height - from.y : from.y + m.height))
        }
        c.draw(t, at: .zero, anchor: .topLeading)
    }

    private static func small(_ ctx: GraphicsContext, _ s: String) -> (width: CGFloat, baseline: CGFloat) {
        let t = ctx.resolve(num(s, T.Size.clock, weight: .heavy)), m = t.measure(in: CGSize(width: 9999, height: 9999))
        return (m.width, t.firstBaseline(in: m))
    }

    /// 从白走到小时间的颜色；浅色主题里小时间是深色，背景盖过来以后才变。
    private static func ink(_ k: Double, from: Double = 1, end: Color = T.text) -> Color {
        guard let a = NSColor(white: 1, alpha: from).usingColorSpace(.sRGB), let b = NSColor(end).usingColorSpace(.sRGB) else { return .white.opacity(from) }
        return Color(nsColor: a.blended(withFraction: smooth((k - 0.35) / 0.5), of: b) ?? b)
    }
}

// MARK: - 整屏

/// 停着的整屏时钟：背景、倒影、数字、日期、提示。换分钟时只有变了的数字从水面下滚上来。
struct SkyClock: View, Equatable {
    let now: Date
    let hint: String?
    let size: CGSize
    /// 往歌名上方收的进度；倒影跟着走，数字由外层盖在音乐页上面画。
    var shrink: Double = 0
    var small: SmallClock?
    var under = false
    var part = Layer.all
    enum Layer { case all, scenery, numerals }
    var drain = 0.0
    var tone: Color?

    /// 每秒刷新时，只要还是同一分钟就当没变，整块跳过。
    static func == (a: Self, b: Self) -> Bool {
        skyMinute(a.now) == skyMinute(b.now) && TimeText.date(a.now) == TimeText.date(b.now)
            && a.hint == b.hint && a.size == b.size && a.shrink == b.shrink && a.small == b.small && a.under == b.under && a.part == b.part && a.drain == b.drain && a.tone == b.tone
    }

    var body: some View {
        MinuteRoll(time: TimeText.clock(now)) { old, new, roll in
            ZStack(alignment: .topLeading) {
                if part != .numerals { SkyPicture(minute: skyMinute(now), size: size).equatable() }
                if part == .all, roll >= 1 {
                    SkyNumerals(part: .digits, old: new, now: new, date: TimeText.date(now), size: size).resting.transition(.identity)
                } else if part != .numerals {
                    SkyNumerals(part: .reflection, old: old, now: new, roll: roll, shrink: shrink, small: small, drain: drain, size: size)
                }
                if let hint, part != .numerals { hintText(hint) }
                if part == .numerals || part == .all && roll < 1 {
                    SkyNumerals(part: .digits, old: old, now: new, roll: roll, shrink: shrink, small: small, under: under, date: TimeText.date(now), tone: tone, size: size)
                }
            }
        }
        .frame(width: size.width, height: size.height)
    }

    private func hintText(_ hint: String) -> some View {
        let s = SkyLayout(size), f = s.hintFrame
        return tx(hint, max(T.Size.min, s.dateSize * 0.82), bold: false).foregroundStyle(.white.opacity(0.86))
            .lineLimit(2).minimumScaleFactor(0.75).multilineTextAlignment(s.stacked ? .center : .leading)
            .frame(width: f.width, height: f.height, alignment: s.stacked ? .bottom : .leading)
            .offset(x: f.minX, y: f.minY)
    }
}

/// 换分钟：先把旧时间留住，再让新时间滚上来。
private struct MinuteRoll<Content: View>: View {
    let time: String
    @ViewBuilder let content: (String, String, Double) -> Content
    @Environment(\.motion) private var motion
    @SwiftUI.State private var old = ""
    @SwiftUI.State private var roll = 1.0

    var body: some View {
        content(old.isEmpty ? time : old, time, roll)
            .onAppear { old = time }
            .onChange(of: time) { before, after in
                guard motion == .full else { old = after; return }
                old = before; roll = 0
                DispatchQueue.main.async {
                    withAnimation(Motion.small) { roll = 1 } completion: { if roll == 1 { old = time } }
                }
            }
    }
}

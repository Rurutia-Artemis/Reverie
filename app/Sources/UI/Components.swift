import SwiftUI
import AppKit

// MARK: - 表面

struct Panel: View {
    var radius: CGFloat = 32
    var body: some View {
        RoundedRectangle(cornerRadius: radius, style: .continuous)
            .fill(LinearGradient(colors: [T.panelTop, T.panelBottom], startPoint: .top, endPoint: .bottom))
            .overlay(RoundedRectangle(cornerRadius: radius, style: .continuous)
                .strokeBorder(LinearGradient(colors: [T.ink(0.13), T.ink(0.03)], startPoint: .top, endPoint: .bottom), lineWidth: 1))
            .shadow(color: T.palette.panelShade, radius: 18, y: 6)
    }
}

struct CapsulePanel: View {
    var body: some View {
        Capsule()
            .fill(LinearGradient(colors: [T.palette.capsuleTop, T.palette.capsuleBottom], startPoint: .top, endPoint: .bottom))
            .overlay(Capsule().strokeBorder(LinearGradient(colors: [T.ink(0.14), T.ink(0.03)], startPoint: .top, endPoint: .bottom), lineWidth: 1))
    }
}

/// 按下即反馈：缩小一点、变暗一点。
struct PressStyle: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .scaleEffect(configuration.isPressed ? 0.92 : 1)
            .opacity(configuration.isPressed ? 0.7 : 1)
            .animation(.easeOut(duration: 0.12), value: configuration.isPressed)
    }
}

/// 左栏里的橙色提示行：三角图标 + 文字。
struct WarnLine: View {
    let text: String
    var body: some View {
        HStack(spacing: 8) {
            Image(systemName: "exclamationmark.triangle.fill").font(.system(size: 21, weight: .bold)).foregroundStyle(T.warn)
            tx(text, T.Size.meta).foregroundStyle(T.warn).lineLimit(1)
        }
    }
}

/// 2304×528 画布的几何常量。
enum Stage {
    static let canvas = BoardCanvas.classicSize
    static let cardsX: CGFloat = 384          // 时间卡占 24…368，别的卡片从这里开始
    static let cardsRight: CGFloat = 2280     // 右边和上下一样留 24
    static let cardTop: CGFloat = 24
    static let cardHeight: CGFloat = 480
    static let gap: CGFloat = 16
}

struct ClockLabel: View {
    let now: Date
    var body: some View {
        HStack(alignment: .firstTextBaseline, spacing: 14) {
            let clock = num(TimeText.clock(now), T.Size.clock, weight: .heavy).foregroundStyle(T.text), date = tx(TimeText.date(now), T.Size.clockDate, bold: false).foregroundStyle(T.textOnCover)
            clock.flowText().smallClock(\.clock).flowSpot(.clock, .text(clock))
            date.flowText(dx: 120).smallClock(\.date).flowSpot(.date, .text(date))
        }
        .modifier(HiddenWhileShrinking())
    }
}

extension View {
    /// 报出小时间、小日期的位置，整屏时钟的大数字好收到这里。
    func smallClock(_ part: WritableKeyPath<SmallClockAnchor, Anchor<CGRect>?>) -> some View {
        anchorPreference(key: SmallClockKey.self, value: .bounds) { var v = SmallClockAnchor(); v[keyPath: part] = $0; return v }
    }
}

/// 大数字还在路上时，小时间先不画，免得有两份。
struct HiddenWhileShrinking: ViewModifier {
    @Environment(\.songFlow) private var flow
    func body(content: Content) -> some View { content.opacity(flow.scene < 1 ? 0 : 1) }
}

// MARK: - 封面与氛围光

struct CoverView: View {
    @Environment(\.motion) private var motion
    let art: NSImage?
    let side: CGFloat
    /// 空 = 正方形；给了就按这个高度裁掉左右。
    var height: CGFloat? = nil
    var radius: CGFloat = 32
    /// 左边两个角不画圆（贴着屏幕左边时，屏幕自己有圆角）。
    var squareLeading = false
    /// 换歌移动中左边两角临时带的圆角；停下来是 nil。
    var leadRadius: CGFloat? = nil
    var glow: Color = .clear
    var dimmed = false
    var body: some View {
        Crossfade(value: art, animation: Motion.cover) { art in
            Group {
                if let art {
                    Image(nsImage: art).resizable().interpolation(.high).scaledToFill()
                } else {
                    ZStack {
                        LinearGradient(colors: [T.panelTop, T.panelBottom], startPoint: .top, endPoint: .bottom)
                        Image(systemName: "music.note").font(.system(size: side * 0.26, weight: .semibold)).foregroundStyle(T.ink(0.18))
                    }
                }
            }
            .frame(width: side, height: height ?? side)
        }
        .clipShape(shape)
        .overlay(shape.strokeBorder(T.ink(squareLeading ? 0 : 0.10), lineWidth: 1))
        .overlay(shape.fill(.black.opacity(dimmed ? 0.42 : 0)))
        .shadow(color: T.shadow(0.6), radius: 24, y: 18)
        .shadow(color: glow.opacity(0.28), radius: 60, y: 10)
        // 暂停时稍微收一点；贴着屏幕左边的封面不收，免得露出边。
        .scaleEffect(dimmed && !squareLeading ? 0.965 : 1)
        .animation(motion == .still ? nil : Motion.toggle, value: dimmed)
        .animation(motion == .still ? nil : Motion.cover, value: glow)
    }

    private var shape: UnevenRoundedRectangle {
        let l = squareLeading ? leadRadius ?? 0 : radius
        return UnevenRoundedRectangle(topLeadingRadius: l, bottomLeadingRadius: l, bottomTrailingRadius: radius, topTrailingRadius: radius, style: .continuous)
    }
}

/// 音乐页背景：有封面时用封面模糊图铺满（颜色从封面往外延展）；没有封面时退回氛围光。
/// 深色背景下按封面亮度盖一层黑，浅色背景下盖一层白，保证文字看得清。
struct CoverBackground: View {
    let backdrop: CoverBackdrop?
    let palette: AlbumPalette
    var center = UnitPoint(x: 0.25, y: 0.56)
    var size = Stage.canvas
    var additionalShade: Double = 0
    private struct Look: Equatable {
        let backdrop: CoverBackdrop?
        let palette: AlbumPalette
    }

    var body: some View {
        Crossfade(value: Look(backdrop: backdrop, palette: palette), animation: Motion.backdrop) { layer($0.backdrop, $0.palette) }
    }

    @ViewBuilder private func layer(_ backdrop: CoverBackdrop?, _ palette: AlbumPalette) -> some View {
        if let backdrop {
            ZStack {
                T.bg
                Image(nsImage: backdrop.image).resizable().interpolation(.high).scaledToFill()
                    .frame(width: size.width, height: size.height).clipped()
                let tint = CoverTint.current
                if T.palette.isLight {
                    Self.mix(.white, palette.glow, tint.tintMix)
                        .opacity(tint.overlay(luminance: backdrop.luminance, lightTheme: true))
                } else {
                    Self.mix(.black, palette.glow, tint.tintMix * 0.6)
                        .opacity(tint.overlay(luminance: backdrop.luminance, lightTheme: false))
                    LinearGradient(colors: [.clear, .black.opacity(0.3)], startPoint: .center, endPoint: .bottom)
                    if additionalShade > 0 { Color.black.opacity(additionalShade) }
                }
            }
        } else {
            AlbumGlow(palette: palette, center: center)
        }
    }

    private static func mix(_ base: NSColor, _ c: Color, _ k: Double) -> Color {
        guard k > 0, let n = NSColor(c).usingColorSpace(.sRGB), let b = base.usingColorSpace(.sRGB) else { return Color(nsColor: base) }
        return Color(nsColor: b.blended(withFraction: k, of: n) ?? b)
    }
}

/// 封面颜色洇出来的氛围光，只在封面周围。
struct AlbumGlow: View {
    let palette: AlbumPalette
    var center = UnitPoint(x: 0.25, y: 0.56)
    var body: some View {
        ZStack {
            T.bg
            RadialGradient(colors: [palette.glow.opacity(0.30 * T.palette.albumGlow), palette.glow.opacity(0.08 * T.palette.albumGlow), .clear], center: center, startRadius: 0, endRadius: 560)
            RadialGradient(colors: [palette.glow2.opacity(0.35 * T.palette.albumGlow), .clear], center: UnitPoint(x: center.x - 0.12, y: center.y - 0.42), startRadius: 0, endRadius: 520)
            LinearGradient(colors: [.clear, T.palette.bottomShade], startPoint: .center, endPoint: .bottom)
        }
    }
}

// MARK: - 播放控制

/// 上一首 / 下一首：不加底，只有图标，热区 76。
struct IconButton: View {
    let symbol: String
    var size: CGFloat = 76
    var icon: CGFloat = 34
    var enabled = true
    var tint: Color? = nil          // 亮起时的颜色（例如歌词模式里的歌词按钮）
    let action: () -> Void
    var body: some View {
        Button(action: action) {
            Image(systemName: symbol).font(.system(size: icon, weight: .semibold)).foregroundStyle((tint ?? T.text).opacity(enabled ? 0.92 : 0.3))
                .frame(width: size, height: size)
                .contentShape(Circle())
        }
        .buttonStyle(PressStyle())
        .disabled(!enabled)
    }
}

/// 播放 / 暂停：深色背景下白底、图标用封面的深色；浅色背景下黑底白图标。
struct PlayButton: View {
    var size: CGFloat = 96
    let playing: Bool
    var accent: Color = Color(hex: 0x111114)      // 深色背景下图标用封面的深色，和白底搭
    var enabled = true
    let action: () -> Void
    @Environment(\.motion) private var motion
    var body: some View {
        let fill = T.palette.playFill
        let icon = T.palette.isLight ? T.palette.playIcon : T.deep(accent)
        Button(action: action) {
            ZStack {
                Circle().fill(fill)
                    .shadow(color: T.shadow(0.35), radius: 14, y: 6)
                Image(systemName: playing ? "pause.fill" : "play.fill")
                    .font(.system(size: size * 0.38, weight: .bold)).foregroundStyle(icon)
                    .contentTransition(motion == .full ? Self.swap : .opacity)
                    .offset(x: playing ? 0 : size * 0.035)     // 三角形光学居中
                    .animation(motion == .still ? nil : Motion.toggle, value: playing)
            }
            .frame(width: size, height: size)
            .opacity(enabled ? 1 : 0.35)
        }
        .buttonStyle(PressStyle())
        .disabled(!enabled)
    }

    private static var swap: ContentTransition {
        if #available(macOS 15, *) { .symbolEffect(.replace.magic(fallback: .replace)) } else { .symbolEffect(.replace) }
    }
}

/// 上一首、播放、下一首。按钮都做大（副屏上常点）：普通页 108 / 132，歌词模式 88 / 104。
struct TransportControls: View {
    let vm: MusicVM
    let actions: MusicActions
    var large = true
    var body: some View {
        HStack(spacing: large ? 22 : 12) {
            IconButton(symbol: "backward.fill", size: large ? 108 : 88, icon: large ? 46 : 38, action: { send(.previous) })
            PlayButton(size: large ? 132 : 104, playing: vm.playing, accent: vm.palette.glow, action: { send(.playPause) })
            IconButton(symbol: "forward.fill", size: large ? 108 : 88, icon: large ? 46 : 38, action: { send(.next) })
        }
    }

    private func send(_ command: Controls.Command) {
        if let identity = vm.identity { _ = actions.send(command, identity) }
    }
}

struct ProgressBar: View {
    let vm: MusicVM
    var height: CGFloat = 14
    /// 换歌途中的上一首：进度和时间从它那里走过来。
    var from: MusicVM? = nil
    @Environment(\.songFlow) private var flow
    var body: some View {
        if flow.busy { moving.transition(.identity) } else { resting.transition(.identity) }
    }

    /// 换歌、开始播放时的样子：条子被颜色前沿顶起一段弧，或从左边长出来。起止两头和 `resting` 一致。
    private var moving: some View {
        let knob = height + 10, k = from == nil ? 1 : flow.meter
        let progress = blend(from?.progress ?? vm.progress, vm.progress, k), grow = (flow.scene < 1 ? flow.barGrow : 1) * flow.page
        let elapsed = blend(from?.elapsed ?? vm.elapsed, vm.elapsed, k)
        let left = blend(max(0, (from?.duration ?? 0) - (from?.elapsed ?? 0)), max(0, vm.duration - vm.elapsed), k)
        return VStack(spacing: 10) {
            GeometryReader { g in
                let box = g.frame(in: .named(FlowSpace.name)), w = g.size.width, x = w * progress * grow, r = height / 2
                let lift = { (at: CGFloat) in g.size.height / 2 - flow.dir * 34 * flow.nudge(flow.distance(CGPoint(x: box.minX + at, y: box.midY))) }
                let line = { (end: CGFloat) in
                    Path { p in
                        p.move(to: CGPoint(x: r, y: lift(r)))
                        for i in 1...40 { let at = blend(r, max(r, end - r), Double(i) / 40); p.addLine(to: CGPoint(x: at, y: lift(at))) }
                    }
                    .stroke(style: StrokeStyle(lineWidth: height, lineCap: .round, lineJoin: .round))
                }
                ZStack(alignment: .topLeading) {
                    if grow > 0.001 {
                        line(w * grow).fill(T.ink(0.22))
                        line(max(height, x)).fill(T.palette.playFill.opacity(0.95))
                        Circle().fill(.white).frame(width: knob, height: knob)
                            .shadow(color: T.shadow(0.5), radius: 4, y: 2)
                            .scaleEffect(max(0.0001, grow))
                            .offset(x: x - knob / 2, y: lift(x) - knob / 2)
                    }
                }
            }
            .frame(height: knob)
            HStack {
                num(fmtTime(elapsed), T.Size.meta, weight: .semibold).flowText()
                Spacer()
                num("-" + fmtTime(left), T.Size.meta, weight: .semibold).flowText(dx: 560)
            }
            .foregroundStyle(T.textOnCover)
        }
    }

    private var resting: some View {
        // 圆点比条子高：外框按圆点算高度，条子自己定高，时间数字才不会被圆点压住。
        let knob = height + 10
        return VStack(spacing: 10) {
            GeometryReader { g in
                let x = g.size.width * vm.progress
                ZStack(alignment: .leading) {
                    Capsule().fill(T.ink(0.22)).frame(height: height)
                    Capsule().fill(T.palette.playFill.opacity(0.95))
                        .frame(width: max(height, x), height: height)
                    Circle().fill(.white).frame(width: knob, height: knob)
                        .shadow(color: T.shadow(0.5), radius: 4, y: 2)
                        .offset(x: x - knob / 2)
                }
                .frame(width: g.size.width, height: g.size.height, alignment: .leading)
            }
            .frame(height: knob)
            HStack {
                num(fmtTime(vm.elapsed), T.Size.meta, weight: .semibold)
                Spacer()
                num("-" + fmtTime(max(0, vm.duration - vm.elapsed)), T.Size.meta, weight: .semibold)
            }
            .foregroundStyle(T.textOnCover)
        }
    }
}

// MARK: - 额度

struct QuotaRing: View {
    let card: QuotaCard
    let diameter: CGFloat
    let line: CGFloat
    let now: Date
    let showUsed: Bool
    /// 一张卡里几圈依次画出来的先后。
    /// 是这家的第几圈，翻页时好对上。
    var index = 0
    /// 数值变了时圆环鼓一下（一个鼓包，过去就停）。
    var bump: Double = 0

    /// 只看比例：重置时间每次刷新会差几秒，不算变化。
    private struct Face: Equatable {
        var fraction: Double, used: Double?, resetsAt: Date?
        static func == (a: Self, b: Self) -> Bool { a.fraction == b.fraction }
    }

    var body: some View {
        let frac = ((showUsed ? card.used : card.remaining) ?? 0) / 100, (c1, c2) = QuotaColors.colors(for: card.id)
        let reset = { (a: Face, b: Face) in QuotaReset.happened(used: (a.used, b.used), at: (a.resetsAt, b.resetsAt)) }
        Rolled(value: Face(fraction: frac, used: card.used, resetsAt: card.resetsAt), big: reset) { a, b, p in
            // 重置：一边补满一边转一圈。
            if p < 1 {
                ring(blend(a.fraction, b.fraction, p)).rotationEffect(.degrees(reset(a, b) ? 360 * p : 0)).scaleEffect(1 + bump * sin(.pi * p)).transition(.identity)
            } else { ring(b.fraction).transition(.identity) }
        }
        .flowSpot(.ring(card.provider, index), .ring(RingLook(line: line, fraction: frac, a: c1, b: c2, card: card.id, used: card.used, resetsAt: card.resetsAt, missing: card.remaining == nil)))
    }

    private func ring(_ frac: Double) -> some View {
        let (c1, c2) = QuotaColors.colors(for: card.id)
        return ZStack {
            if card.remaining == nil {
                Circle().stroke(c1.opacity(0.35), style: StrokeStyle(lineWidth: 3, lineCap: .round, dash: [4, 10]))
            } else {
                ArcRing(fraction: frac, colors: (c1, c2), diameter: diameter, line: line)
                // 「按时间应剩多少」不再画白点（没人看得懂），偏快只靠图例里的小牌。
            }
        }
        .frame(width: diameter, height: diameter)
    }
}

/// 一圈进度：同色淡轨道、渐变弧、弧头带投影的圆点。额度、电脑状态、计时共用。
struct ArcRing: View {
    let fraction: Double
    let colors: (Color, Color)
    let diameter: CGFloat
    let line: CGFloat
    /// 翻页时轨道和弧头圆点的投影淡掉多少；平时都是 1。
    var track = 1.0, dot = 1.0
    var body: some View {
        let (c1, c2) = colors
        let r = diameter / 2
        ZStack {
            Circle().stroke(c1.opacity((T.palette.isLight ? 0.26 : 0.16) * track), lineWidth: line)
            Circle().trim(from: 0, to: max(0.001, fraction))
                .stroke(AngularGradient(colors: [c1, c2], center: .center, startAngle: .degrees(0), endAngle: .degrees(360 * max(0.001, fraction))),
                        style: StrokeStyle(lineWidth: line, lineCap: .round))
                .rotationEffect(.degrees(-90))
                .shadow(color: c1.opacity(0.45), radius: 10)
            let a = (-90 + 360 * fraction) * .pi / 180
            Circle().fill(c2).frame(width: line, height: line)
                .shadow(color: T.shadow(0.55 * dot), radius: 5, x: 3 * cos(a + .pi / 2), y: 3 * sin(a + .pi / 2))
                .offset(x: r * cos(a), y: r * sin(a))
        }
        .frame(width: diameter, height: diameter)
    }
}

/// 卡底的进度条：渐变加光晕。
struct GlowBar: View {
    let fraction: Double
    let colors: (Color, Color)
    var height: CGFloat = 12
    var body: some View {
        GeometryReader { g in
            ZStack(alignment: .leading) {
                Capsule().fill(T.ink(0.10))
                Capsule().fill(LinearGradient(colors: [colors.0, colors.1], startPoint: .leading, endPoint: .trailing))
                    .frame(width: max(height, g.size.width * fraction))
                    .shadow(color: colors.0.opacity(0.45), radius: 8)
            }
        }
        .frame(height: height)
        .pageBar()
    }
}

/// 图例一行：左边竖条、项目名和重置时间（偏快时带小牌），右边彩色大数字。
struct LegendRow: View {
    let card: QuotaCard
    let now: Date
    let showUsed: Bool
    var showNumber = true
    var body: some View {
        let (c1, c2) = QuotaColors.colors(for: card.id)
        HStack(alignment: .center, spacing: 16) {
            Capsule().fill(card.value == .missing ? AnyShapeStyle(c1.opacity(0.35)) : AnyShapeStyle(LinearGradient(colors: [c1, c2], startPoint: .top, endPoint: .bottom)))
                .frame(width: 6, height: 64).pagePop()
            VStack(alignment: .leading, spacing: 4) {
                tx(card.title, T.Size.name).foregroundStyle(card.value == .missing ? T.text2 : T.text).lineLimit(1).minimumScaleFactor(0.86).pageText()
                HStack(spacing: 10) {
                    switch card.value {
                    case .missing:
                        tx(L("暂无数据", "No data"), T.Size.meta, bold: false).foregroundStyle(T.text3)
                    case .balance(_, let unit):
                        tx(unit, T.Size.meta, bold: false).foregroundStyle(T.text2)
                    case .percent:
                        // 字不缩小（最小 24）：放不下时去掉「后重置」，只留时间。
                        let full = TimeText.reset(card.resetsAt, now: now)
                        let short = TimeText.reset(card.resetsAt, now: now, short: true)
                        ViewThatFits(in: .horizontal) {
                            ForEach(Array(Array(Set([full, short])).sorted { $0.count > $1.count }.enumerated()), id: \.offset) { _, text in
                                HStack(spacing: 0) {
                                    ResetLine(line: text, at: card.resetsAt) { tx($0, T.Size.meta, bold: false).foregroundStyle(T.text2).lineLimit(1).fixedSize() }
                                    FastMark(on: card.pace(now: now)?.fast == true)
                                }
                            }
                        }
                    }
                }
                .pageText()
            }
            .layoutPriority(1)
            if showNumber { number(c1, c2).pageText().padding(.leading, 24) }   // 紧跟在名字后面，不推到最右边
        }
    }

    @ViewBuilder private func number(_ c1: Color, _ c2: Color) -> some View {
            switch card.value {
            case .missing: EmptyView()
            case .balance(let amount, _):
                num(amount == amount.rounded() || amount >= 100 ? (Int(exactly: amount.rounded()).map(String.init) ?? "—") : String(format: "%.1f", amount), T.Size.balanceNumber, weight: .heavy)
                    .foregroundStyle(LinearGradient(colors: T.numberColors(c1, c2), startPoint: .top, endPoint: .bottom))
                    .lineLimit(1).minimumScaleFactor(0.6)   // 64×0.6≈38，仍大于最小字号 24
            case .percent:
                HStack(alignment: .lastTextBaseline, spacing: 2) {
                    RollFigure(figure: Figure("\(QuotaNumbers.percent((showUsed ? card.used : card.remaining) ?? 0))", T.Size.bigNumber, weight: .heavy, ink: .fade(T.numberColors(c1, c2)))) { $0 }
                    num("%", T.Size.unit).foregroundStyle(T.unitColor(c1, c2))
                }
                .foregroundStyle(LinearGradient(colors: T.numberColors(c1, c2), startPoint: .top, endPoint: .bottom))
                .fixedSize()
            }
    }
}

/// 圆环正中间的大数字：只写数字不带百分号，横向略加宽（不描边、横向加宽 8%）。
struct RingNumber: View {
    let value: Double
    let c1: Color, c2: Color
    var provider = ""
    private let widen: CGFloat = 1.08
    var body: some View {
        let figure = Figure("\(QuotaNumbers.percent(value))", T.Size.quotaHero, weight: .heavy, ink: .fade(T.numberColors(c1, c2)))
        RollFigure(figure: figure, align: .center) { $0.lineLimit(1).fixedSize() }
            .scaleEffect(x: widen, y: 1)
            .flowSpot(.number(provider), .figure(figure, .center, stretch: widen))
    }
}

/// 多圈圆环正中间的数字（只写数字，颜色跟那一项的圆环）：平时显示最外圈（每周）；别的项剩不到 10% 时，每 10 秒和它慢慢交替。
struct RingCenter: View {
    let main: QuotaCard
    let lows: [QuotaCard]
    let showUsed: Bool
    let width: CGFloat
    /// 出图时固定轮到第几项（REVERIE_RING_PHASE），实机按时间轮换。
    static var fixedPhase: Int? = ProcessInfo.processInfo.environment["REVERIE_RING_PHASE"].flatMap(Int.init)

    var body: some View {
        let all = [main] + lows
        if lows.isEmpty {
            readout(main)       // 没有要轮换的项：不开计时器，不每 10 秒重画
        } else {
            rotating(all)
        }
    }

    private func rotating(_ all: [QuotaCard]) -> some View {
        TimelineView(.periodic(from: .now, by: 10)) { ctx in
            let i = (Self.fixedPhase ?? Int(ctx.date.timeIntervalSinceReferenceDate / 10)) % all.count
            ZStack {
                ForEach(Array(all.enumerated()), id: \.element.id) { j, c in
                    readout(c).opacity(j == i ? 1 : 0)
                }
            }
            .animation(.easeInOut(duration: 1.6), value: i)
            .drawingGroup()     // 交替时的 1.6 秒渐变交给显卡画，不让处理器逐帧重画
        }
    }

    private func readout(_ card: QuotaCard) -> some View {
        let (c1, c2) = QuotaColors.colors(for: card.id)
        return VStack(spacing: 0) {
            if let value = showUsed ? card.used : card.remaining {
                RingNumber(value: value, c1: c1, c2: c2, provider: card.provider)
            } else {
                tx(L("暂无", "None"), T.Size.meta, bold: false).foregroundStyle(T.text3)
            }
        }
        .frame(width: width)
    }
}

/// 「偏快」小牌：来了从小变大，走了收掉。
struct FastMark: View {
    let on: Bool
    var body: some View {
        Rolled(value: on) { a, b, p in
            // 收掉时宽度一起收，同一组里别的字不会最后跳一下。
            if b, a || p == 1 { FastBadge().padding(.leading, 10) }
            else if a || b { Squash(k: b ? p : 1 - p, across: true) { FastBadge().scaleEffect(max(0.0001, b ? p : 1 - p), anchor: .leading).padding(.leading, 10) }.transition(.identity) }
        }
    }
}

struct FastBadge: View {
    var body: some View {
        tx(L("偏快", "Fast"), T.Size.meta).foregroundStyle(Color(hex: 0x1A1206)).fixedSize()
            .padding(.horizontal, 12).padding(.vertical, 1)
            .background(Capsule().fill(Color(hex: 0xFFC04D)))
    }
}

/// 一张卡片只有一项时：一个大圆环，数字在正中间。
struct QuotaHero: View {
    let card: QuotaCard
    let now: Date
    let showUsed: Bool
    var diameter: CGFloat = 240
    var line: CGFloat = 28
    var body: some View {
        let (c1, c2) = QuotaColors.colors(for: card.id)
        ZStack {
            QuotaRing(card: card, diameter: diameter, line: line, now: now, showUsed: showUsed)
            if let value = showUsed ? card.used : card.remaining {
                RingNumber(value: value, c1: c1, c2: c2, provider: card.provider)
                    .frame(width: diameter - line * 2 - 12)
            } else {
                tx(L("暂无数据", "No data"), T.Size.meta, bold: false).foregroundStyle(T.text3)
            }
        }
        .frame(width: diameter + line, height: diameter + line)
    }
}

/// 订阅档位的小牌子（Max / Pro …），用来源自己的配色。
struct PlanBadge: View {
    let text: String
    let provider: String
    var body: some View { ColorBadge(text: text, colors: QuotaColors.provider(provider)) }
}

/// 名字旁边的渐变小牌。
struct ColorBadge: View {
    let text: String
    let colors: (Color, Color)
    var body: some View {
        num(text, T.Size.planBadge, weight: .heavy)
            .foregroundStyle(T.readable(on: colors.1))
            .padding(.horizontal, 12).padding(.vertical, 3)
            .background(Capsule().fill(LinearGradient(colors: [colors.1, colors.0], startPoint: .topLeading, endPoint: .bottomTrailing)))
            .shadow(color: colors.0.opacity(0.35), radius: 8)
            .pagePop()
    }
}

/// 额度卡片下面的周期进度：这个来源最长的那个窗口（通常是每周）已经过了多少，快到重置时间一眼能看出来。
struct CycleBar: View {
    let provider: String
    let cards: [QuotaCard]
    let now: Date
    var body: some View {
        if let card = Self.longest(cards, now: now), case .percent(_, let w?, let r?) = card.value {
            let elapsed = min(1, max(0, 1 - r.timeIntervalSince(now) / (w * 60)))
            let soon = elapsed >= 0.85
            let (c1, c2) = QuotaColors.colors(for: card.id)
            VStack(alignment: .leading, spacing: 10) {
                HStack(alignment: .firstTextBaseline, spacing: 10) {
                    tx((9000...12000).contains(w) ? L("本周已过", "Week elapsed") : ((240...360).contains(w) ? L("这 5 小时已过", "5h window elapsed") : L("本周期已过", "Period elapsed")), T.Size.meta)
                        .foregroundStyle(T.text)
                    RollFigure(figure: Figure("\(QuotaNumbers.percent(elapsed * 100))%", T.Size.meta, ink: .fade(T.numberColors(c1, c2)))) { $0 }
                    Spacer(minLength: 8)
                    ResetLine(line: (soon ? L("快重置了 · ", "Resetting soon · ") : "") + L("还剩 ", "") + TimeText.left(until: r, now: now) + L("", " left"), at: r, align: .trailing) {
                        tx($0, T.Size.meta, bold: false).foregroundStyle(soon ? T.warn : T.text2).lineLimit(1)
                    }
                }
                .pageText()
                RollingValue(value: elapsed, slack: 0.02) { GlowBar(fraction: $0, colors: (c1, c2)) }
            }
        }
    }

    /// 有重置时间、还没过期的项里，窗口最长的那个。
    static func longest(_ cards: [QuotaCard], now: Date) -> QuotaCard? {
        cards.filter { c in
            if case .percent(_, let w, _) = c.value, let r = c.resetsAt { return QuotaNumbers.window(w) != nil && r > now }
            return false
        }
        .max { a, b in
            guard case .percent(_, let wa?, _) = a.value, case .percent(_, let wb?, _) = b.value else { return false }
            return wa < wb
        }
    }
}

// MARK: - 空状态与出错提示

/// 提示上的那个按钮做什么；副屏页面只往外报，真正动手的在 RootView。
enum NoticeAction: Equatable {
    case hide(BoardPageRole), signIn(QuotaProvider), retry, music, choose, recount
}

/// 一句标题说发生了什么，一句话说原因，只给一个按钮。文案都在 GuideCopy.swift。
struct NoticeSpec: Equatable {
    enum Kind { case wait, need, fail }
    var kind: Kind = .need
    var icon = "gauge.with.dots.needle.0percent"
    var title: String
    var why: String? = nil
    var button: String? = nil
    /// 灰按钮：等待和收起。黄按钮只给「点了就能修好」的动作。
    var quiet = false
    var action: NoticeAction? = nil

    var symbol: String {
        switch kind {
        case .wait: "hourglass"
        case .need: icon
        case .fail: "exclamationmark.triangle"
        }
    }

    static var notInstalled: Self { .init(title: Copy.u0_t, why: Copy.u0_w, button: Copy.u0_b, quiet: true, action: .hide(.quota)) }
    static func signedOut(_ p: QuotaProvider) -> Self { .init(title: Copy.u1_t, why: Copy.u1_w, button: Copy.u1_b, action: .signIn(p)) }
    static var reading: Self { .init(kind: .wait, title: Copy.u2_t, why: Copy.u2_w, button: Copy.u2_b, quiet: true, action: .music) }
    static func failed(why: String) -> Self { .init(kind: .fail, title: Copy.u3_t, why: why, button: Copy.u3_b, action: .retry) }
    static var unselected: Self { .init(icon: "slider.horizontal.3", title: Copy.u4_t, why: Copy.u4_w, button: Copy.u4_b, action: .choose) }
    static var counting: Self { .init(kind: .wait, title: Copy.p0_t) }
    static var noRecords: Self { .init(icon: "doc.text.magnifyingglass", title: Copy.p1_t, why: Copy.p1_w, button: Copy.p1_b, quiet: true, action: .hide(.cost)) }
    static var unread: Self { .init(kind: .fail, title: Copy.p2_t, why: Copy.p2_w, button: Copy.p2_b, action: .recount) }
    /// 自己摆的额度积木，这家没装。
    static var absent: Self { .init(title: Copy.s3_no) }
}

/// 空状态、等待和出错的唯一画法。整页用大号，卡片里用小号（不画图标）；卡片太小时依次省掉原因、按钮。
struct Notice: View {
    let spec: NoticeSpec
    var compact = false
    var act: (NoticeAction) -> Void = { _ in }

    var body: some View {
        if compact {
            ViewThatFits(in: .vertical) {
                stack(why: true)
                stack(why: false)
                HStack(spacing: 20) { title; button }
                title
            }
        } else {
            stack(why: true)
        }
    }

    private func stack(why: Bool) -> some View {
        VStack(spacing: 0) {
            if !compact {
                Image(systemName: spec.symbol).font(.system(size: 44, weight: .semibold))
                    .foregroundStyle(spec.kind == .fail ? T.warn : T.text2).padding(.bottom, 20).pagePop()
                    .accessibilityHidden(true)
            }
            title
            if why, let text = spec.why {
                tx(text, compact ? 24 : 28, bold: false).foregroundStyle(T.text2).multilineTextAlignment(.center).lineSpacing(8)
                    .fixedSize(horizontal: false, vertical: true).pageText().padding(.top, compact ? 10 : 14)
            }
            if spec.button != nil { button.padding(.top, compact ? 26 : 32) }
        }
    }

    private var title: some View {
        tx(spec.title, compact ? 32 : T.Size.pageTitle).foregroundStyle(T.text).multilineTextAlignment(.center)
            .fixedSize(horizontal: false, vertical: true).pageText().accessibilityAddTraits(.isHeader)
    }

    @ViewBuilder private var button: some View {
        if let text = spec.button, let action = spec.action {
            Button { act(action) } label: {
                tx(text, 28).foregroundStyle(spec.quiet ? T.text : T.onNotice).lineLimit(1)
                    .padding(.horizontal, 34).frame(height: 64)
                    .background(Capsule().fill(spec.quiet ? T.ink(0.12) : T.noticeFill))
                    .contentShape(Capsule())
            }
            .buttonStyle(PressStyle()).pagePop()
        }
    }
}

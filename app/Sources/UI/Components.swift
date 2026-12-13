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
            .shadow(color: .black.opacity(T.palette.panelShadow), radius: 18, y: 6)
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

// MARK: - 顶栏

/// 右上角：音乐 / 额度 / 设置合成一组。平时隐藏，鼠标移到右上角才出现（chromeVisible 由 AppDelegate 的悬停区控制）。
struct PageSwitch: View {
    let active: Int
    let onSelect: (Int) -> Void
    var names = ["Music", "Usage", "Spend"]
    var maximumTabsWidth: CGFloat? = nil
    var onSettings: (() -> Void)? = nil
    var onQuit: (() -> Void)? = nil

    var body: some View {
        HStack(spacing: 4) {
            if let maximumTabsWidth {
                ViewThatFits(in: .horizontal) {
                    HStack(spacing: 4) { tabs }.fixedSize()
                    ScrollView(.horizontal) { HStack(spacing: 4) { tabs } }
                        .scrollIndicators(.hidden).frame(width: maximumTabsWidth, height: 44)
                }
                .frame(maxWidth: maximumTabsWidth)
            } else {
                tabs
            }
            Rectangle().fill(T.ink(0.12)).frame(width: 1, height: 26).padding(.horizontal, 6)
            // 设置：窗口开在主屏。退出：彻底退出 Reverie（launchd 不会再拉起，下次开机才回来）。
            Button { if let onSettings { onSettings() } else { onSelect(9) } } label: {
                Image(systemName: "gearshape.fill").font(.system(size: 20, weight: .semibold)).foregroundStyle(T.text2)
                    .frame(width: 40, height: 38)
                    .contentShape(Rectangle().inset(by: -16))
            }
            .buttonStyle(PressStyle())
            Button { if let onQuit { onQuit() } else { onSelect(8) } } label: {
                Image(systemName: "power").font(.system(size: 20, weight: .bold)).foregroundStyle(T.text2)
                    .frame(width: 40, height: 38)
                    .contentShape(Rectangle().inset(by: -16))
            }
            .buttonStyle(PressStyle())
            .padding(.trailing, 4)
        }
        .padding(5)
        .background(CapsulePanel())
    }

    private var tabs: some View {
            ForEach(Array(names.enumerated()), id: \.offset) { i, name in
                Button { onSelect(i) } label: {
                    tx(name, T.Size.meta, bold: i == active)
                        .foregroundStyle(i == active ? T.text : T.text2)
                        .padding(.horizontal, 22).padding(.vertical, 7)
                        .background(Capsule().fill(i == active ? T.ink(0.14) : .clear))
                        .contentShape(Rectangle().inset(by: -16))     // 热区扩到 72 高
                }
                .buttonStyle(PressStyle())
            }
    }
}

/// 页面是否显示右上角那组按钮；fixture 出图时默认显示。
private struct ChromeVisibleKey: EnvironmentKey { static let defaultValue = true }
extension EnvironmentValues {
    var chromeVisible: Bool {
        get { self[ChromeVisibleKey.self] }
        set { self[ChromeVisibleKey.self] = newValue }
    }
}

/// 右上角那组按钮：平时隐藏，鼠标移到右上角才出现。
struct HoverNav: View {
    let active: Int
    let onSelect: (Int) -> Void
    var names = ["Music", "Usage", "Spend"]
    var canvasWidth: CGFloat? = nil
    var onSettings: (() -> Void)? = nil
    var onQuit: (() -> Void)? = nil
    @Environment(\.chromeVisible) private var chromeVisible
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    var body: some View {
        PageSwitch(active: active, onSelect: onSelect, names: names,
                   maximumTabsWidth: canvasWidth.map { max(120, min($0 - 142, 620)) },
                   onSettings: onSettings, onQuit: onQuit)
            .opacity(chromeVisible ? 1 : 0)
            .offset(y: chromeVisible || reduceMotion ? 0 : -8)
            .allowsHitTesting(chromeVisible)
            .animation(.easeOut(duration: 0.2), value: chromeVisible)
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topTrailing)
            .padding(.top, 18).padding(.trailing, 48)
    }
}

/// 额度页、消费页的左栏：上面标题和提示，下面时间日期。宽 224，从 x=36 开始。
struct SideRail<Top: View>: View {
    let now: Date
    @ViewBuilder var top: Top
    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            top
            Spacer(minLength: 0)
            num(TimeText.clock(now), T.Size.railClock, weight: .heavy).foregroundStyle(T.text)
            tx(TimeText.date(now), T.Size.meta, bold: false).foregroundStyle(T.text2).padding(.top, 2)
        }
        .frame(width: Stage.railWidth, alignment: .leading)
        .padding(.top, 26).padding(.bottom, 28)
        .frame(maxHeight: .infinity, alignment: .topLeading)
        .padding(.leading, Stage.railX)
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

/// 左栏里的一条分隔线。
struct RailDivider: View {
    var body: some View { Rectangle().fill(T.ink(0.10)).frame(width: 204, height: 1).padding(.vertical, 16) }
}

/// 2304×528 画布的几何常量。
enum Stage {
    static let canvas = BoardCanvas.classicSize
    static let railX: CGFloat = 36
    static let railWidth: CGFloat = 224
    static let cardsX: CGFloat = 272          // 卡片从这里开始
    static let cardsRight: CGFloat = 2280     // 右边和上下一样留 24
    static let cardTop: CGFloat = 24
    static let cardHeight: CGFloat = 480
    static let gap: CGFloat = 16
}

struct ClockLabel: View {
    let now: Date
    var body: some View {
        HStack(alignment: .firstTextBaseline, spacing: 14) {
            num(TimeText.clock(now), T.Size.clock, weight: .heavy).foregroundStyle(T.text)
            tx(TimeText.date(now), T.Size.clockDate, bold: false).foregroundStyle(T.textOnCover)
        }
    }
}

// MARK: - 封面与氛围光

struct CoverView: View {
    let art: NSImage?
    let side: CGFloat
    var radius: CGFloat = 32
    /// 左边两个角不画圆（贴着屏幕左边时，屏幕自己有圆角）。
    var squareLeading = false
    var glow: Color = .clear
    var dimmed = false
    var body: some View {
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
        .frame(width: side, height: side)
        .clipShape(shape)
        .overlay(shape.strokeBorder(T.ink(squareLeading ? 0 : 0.10), lineWidth: 1))
        .overlay(shape.fill(.black.opacity(dimmed ? 0.42 : 0)))
        .shadow(color: T.shadow(0.6), radius: 24, y: 18)
        .shadow(color: glow.opacity(0.28), radius: 60, y: 10)
    }

    private var shape: UnevenRoundedRectangle {
        let l = squareLeading ? 0 : radius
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
    var body: some View {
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
    var body: some View {
        let fill = T.palette.playFill
        let icon = T.palette.isLight ? T.palette.playIcon : T.deep(accent)
        Button(action: action) {
            ZStack {
                Circle().fill(fill)
                    .shadow(color: T.shadow(0.35), radius: 14, y: 6)
                Image(systemName: playing ? "pause.fill" : "play.fill")
                    .font(.system(size: size * 0.38, weight: .bold)).foregroundStyle(icon)
                    .offset(x: playing ? 0 : size * 0.035)     // 三角形光学居中
            }
            .frame(width: size, height: size)
            .opacity(enabled ? 1 : 0.35)
        }
        .buttonStyle(PressStyle())
        .disabled(!enabled)
    }
}

/// 上一首、播放、下一首。按钮都做大（副屏上常点）：普通页 108 / 132，歌词模式 88 / 104。
struct TransportControls: View {
    let vm: MusicVM
    let actions: MusicActions
    var large = true
    var body: some View {
        HStack(spacing: large ? 22 : 12) {
            IconButton(symbol: "backward.fill", size: large ? 108 : 88, icon: large ? 46 : 38, action: actions.prev)
            PlayButton(size: large ? 132 : 104, playing: vm.playing, accent: vm.palette.glow, action: actions.playPause)
            IconButton(symbol: "forward.fill", size: large ? 108 : 88, icon: large ? 46 : 38, action: actions.next)
        }
    }
}

struct ProgressBar: View {
    let vm: MusicVM
    var height: CGFloat = 14
    var body: some View {
        // 圆点比条子高：外框按圆点算高度，条子自己定高，时间数字才不会被圆点压住。
        let knob = height + 10
        VStack(spacing: 10) {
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
    var body: some View {
        let (c1, c2) = QuotaColors.colors(for: card.id)
        let frac = ((showUsed ? card.used : card.remaining) ?? 0) / 100
        let r = diameter / 2
        ZStack {
            if card.remaining == nil {
                Circle().stroke(c1.opacity(0.35), style: StrokeStyle(lineWidth: 3, lineCap: .round, dash: [4, 10]))
            } else {
                Circle().stroke(c1.opacity(T.palette.isLight ? 0.26 : 0.16), lineWidth: line)
                Circle().trim(from: 0, to: max(0.001, frac))
                    .stroke(AngularGradient(colors: [c1, c2], center: .center, startAngle: .degrees(0), endAngle: .degrees(360 * max(0.001, frac))),
                            style: StrokeStyle(lineWidth: line, lineCap: .round))
                    .rotationEffect(.degrees(-90))
                    .shadow(color: c1.opacity(0.45), radius: 10)
                let a = (-90 + 360 * frac) * .pi / 180
                Circle().fill(c2).frame(width: line, height: line)
                    .shadow(color: T.shadow(0.55), radius: 5, x: 3 * cos(a + .pi / 2), y: 3 * sin(a + .pi / 2))
                    .offset(x: r * cos(a), y: r * sin(a))
                // 「按时间应剩多少」不再画白点（没人看得懂），偏快只靠图例里的小牌。
            }
        }
        .frame(width: diameter, height: diameter)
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
                .frame(width: 6, height: 64)
            VStack(alignment: .leading, spacing: 4) {
                tx(card.title, T.Size.name).foregroundStyle(card.value == .missing ? T.text2 : T.text).lineLimit(1).minimumScaleFactor(0.86)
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
                            ForEach(Array(Set([full, short])).sorted { $0.count > $1.count }, id: \.self) { text in
                                HStack(spacing: 10) {
                                    tx(text, T.Size.meta, bold: false).foregroundStyle(T.text2).lineLimit(1).fixedSize()
                                    if card.pace(now: now)?.fast == true { FastBadge() }
                                }
                            }
                        }
                    }
                }
            }
            .layoutPriority(1)
            if showNumber { number(c1, c2).padding(.leading, 24) }   // 紧跟在名字后面，不推到最右边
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
                    num("\(QuotaNumbers.percent((showUsed ? card.used : card.remaining) ?? 0))", T.Size.bigNumber, weight: .heavy)
                    num("%", T.Size.unit).foregroundStyle(T.unitColor(c1, c2))
                }
                .foregroundStyle(LinearGradient(colors: T.numberColors(c1, c2), startPoint: .top, endPoint: .bottom))
                .fixedSize()
            }
    }
}

/// 圆环正中间的大数字：只写数字不带百分号，横向略加宽（主人 2026-12-07 看过描边加粗后嫌太粗，定为不描边、加宽 8%）。
struct RingNumber: View {
    let value: Double
    let c1: Color, c2: Color
    private let widen: CGFloat = 1.08
    var body: some View {
        num("\(QuotaNumbers.percent(value))", T.Size.quotaHero, weight: .heavy)
        .foregroundStyle(LinearGradient(colors: T.numberColors(c1, c2), startPoint: .top, endPoint: .bottom))
        .lineLimit(1).fixedSize()
        .scaleEffect(x: widen, y: 1)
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
                RingNumber(value: value, c1: c1, c2: c2)
            } else {
                tx(L("暂无", "None"), T.Size.meta, bold: false).foregroundStyle(T.text3)
            }
        }
        .frame(width: width)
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
                RingNumber(value: value, c1: c1, c2: c2)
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
    var body: some View {
        let (c1, c2) = QuotaColors.provider(provider)
        num(text, T.Size.planBadge, weight: .heavy)
            .foregroundStyle(T.readable(on: c2))
            .padding(.horizontal, 12).padding(.vertical, 3)
            .background(Capsule().fill(LinearGradient(colors: [c2, c1], startPoint: .topLeading, endPoint: .bottomTrailing)))
            .shadow(color: c1.opacity(0.35), radius: 8)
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
                    num("\(QuotaNumbers.percent(elapsed * 100))%", T.Size.meta, weight: .bold)
                        .foregroundStyle(LinearGradient(colors: T.numberColors(c1, c2), startPoint: .top, endPoint: .bottom))
                    Spacer(minLength: 8)
                    tx((soon ? L("快重置了 · ", "Resetting soon · ") : "") + L("还剩 ", "") + TimeText.left(until: r, now: now) + L("", " left"), T.Size.meta, bold: false)
                        .foregroundStyle(soon ? T.warn : T.text2).lineLimit(1)
                }
                GeometryReader { g in
                    ZStack(alignment: .leading) {
                        Capsule().fill(T.ink(0.10))
                        Capsule().fill(LinearGradient(colors: [c1, c2], startPoint: .leading, endPoint: .trailing))
                            .frame(width: max(12, g.size.width * elapsed))
                            .shadow(color: c1.opacity(0.45), radius: 8)
                    }
                }
                .frame(height: 12)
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


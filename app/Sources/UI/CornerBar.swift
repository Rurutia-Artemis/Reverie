import SwiftUI

// 右上角的栏：音乐 / 额度 / 消费、设置、退出。平时整条收在屏幕上沿外面，鼠标到右上角就往下弹出来。
// 栏的高度按下面那页的字来定：正好盖过卡片头一行，不从字中间切过去。

/// 栏有多大、哪里算「还在栏上」。画布坐标，原点在左上。
struct CornerBarLook: Equatable {
    let canvas: CGSize
    var tall: Bool { canvas.height > canvas.width }
    var wide: Bool { canvas.width / canvas.height > 2.6 }
    /// 带鱼屏盖过额度卡的名字（到 92）和消费卡的金额（到 107）；别的比例盖过卡片头一行。
    /// 4:3 的音乐页歌名排在右上，再深一点才盖得住整行。
    var height: CGFloat { wide ? 114 : tall || canvas.width >= 1100 ? 100 : 126 }
    /// 窄屏（4:3、竖屏）上排得紧一点，左边不压到大时间。
    var tight: Bool { canvas.width < 1100 }
    var right: CGFloat { tall ? 12 : 24 }
    var font: CGFloat { tight ? 34 : 36 }
    var button: CGFloat { 72 }
    var pagePadding: CGFloat { tight ? 21 : 30 }
    var gap: CGFloat { tight ? 2 : 6 }
    var side: CGFloat { tight ? 12 : 20 }
    /// 设置、退出两个图标按钮多宽。
    var icon: CGFloat { tight ? 72 : 84 }
    var symbol: CGFloat { tight ? 31 : 34 }
    var radius: CGFloat { 44 }
    /// 四周留给投影。
    static let shade: CGFloat = 60
    private var reach: CGFloat { min(canvas.width, 800) }

    /// 栏收着时，鼠标进到这里就弹出来。
    var reveal: CGRect { CGRect(x: canvas.width - min(canvas.width, 760), y: 0, width: min(canvas.width, 760), height: 140) }
    /// 栏开着时，鼠标在这里都不收：比栏左边多 140、下边多 130。
    var keep: CGRect {
        let w = min(canvas.width, reach + 140)
        return CGRect(x: canvas.width - w, y: 0, width: w, height: height + 130)
    }
}

/// 栏什么时候出来、什么时候收。只管时间，不碰界面，方便单独测。
final class BarPresence {
    typealias Cancel = () -> Void
    /// 鼠标离开以后再等多久才收。
    static let linger: TimeInterval = 3
    private(set) var visible = false
    var onChange: (Bool) -> Void = { _ in }
    private let after: (TimeInterval, @escaping () -> Void) -> Cancel
    private var pending: Cancel?

    init(after: @escaping (TimeInterval, @escaping () -> Void) -> Cancel = BarPresence.mainQueue) { self.after = after }

    /// 鼠标在哪；空 = 已经离开整块地方。
    func pointer(_ p: CGPoint?, look: CornerBarLook) {
        if let p, visible ? look.keep.contains(p) : look.reveal.contains(p) {
            pending?(); pending = nil
            set(true)
        } else if visible, pending == nil {
            pending = after(Self.linger) { [weak self] in self?.pending = nil; self?.set(false) }
        }
    }
    private func set(_ on: Bool) { if visible != on { visible = on; onChange(on) } }

    static func mainQueue(_ seconds: TimeInterval, _ work: @escaping () -> Void) -> Cancel {
        let item = DispatchWorkItem(block: work)
        DispatchQueue.main.asyncAfter(deadline: .now() + seconds, execute: item)
        return { item.cancel() }
    }
}

/// 按住一秒才退出：点一下、中途松手、手指滑开都不算。
final class HoldToQuit: ObservableObject {
    static let seconds: TimeInterval = 1
    @Published private(set) var holding = false
    private let after: (TimeInterval, @escaping () -> Void) -> BarPresence.Cancel
    private var pending: BarPresence.Cancel?
    /// 这一次按下已经用掉了：滑开再滑回来不接着算，要重新按。
    private var spent = false

    init(after: @escaping (TimeInterval, @escaping () -> Void) -> BarPresence.Cancel = BarPresence.mainQueue) { self.after = after }

    func press(inside: Bool, then quit: @escaping () -> Void) {
        guard inside else { stop(); spent = true; return }
        guard !spent, !holding else { return }
        holding = true
        pending = after(Self.seconds) { [weak self] in
            guard let self, self.holding else { return }
            self.spent = true; self.stop(); quit()
        }
    }
    func release() { stop(); spent = false }
    private func stop() { pending?(); pending = nil; if holding { holding = false } }
}

/// 鼠标在画布上的位置。单独一个对象，挪鼠标时只有栏自己重算。
final class BarPointer: ObservableObject { @Published var at: CGPoint? }

/// 页面是否显示右上角的栏；fixture 出图时默认显示。
private struct ChromeVisibleKey: EnvironmentKey { static let defaultValue = true }
/// 栏正开着：排在它正下方、只会露出半截的那几样先淡掉。
private struct BarOpenKey: EnvironmentKey { static let defaultValue = false }
extension EnvironmentValues {
    var chromeVisible: Bool { get { self[ChromeVisibleKey.self] } set { self[ChromeVisibleKey.self] = newValue } }
    var barOpen: Bool { get { self[BarOpenKey.self] } set { self[BarOpenKey.self] = newValue } }
}
private struct ClearOfBar: ViewModifier {
    let on: Bool
    @Environment(\.barOpen) private var open
    func body(content: Content) -> some View {
        content.opacity(on && open ? 0 : 1).animation(.easeOut(duration: 0.16), value: open)
    }
}
extension View {
    /// 栏下来时让开。
    func clearOfBar(_ on: Bool = true) -> some View { modifier(ClearOfBar(on: on)) }
}

/// 右上角的栏。
struct HoverNav: View {
    let active: Int
    let onSelect: (Int) -> Void
    var names = ["Music", "Usage", "Spend"]
    var canvasSize = Stage.canvas
    var pointer: BarPointer? = nil
    var onSettings: (() -> Void)? = nil
    var onQuit: (() -> Void)? = nil
    @Environment(\.chromeVisible) private var visible
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        let look = CornerBarLook(canvas: canvasSize)
        CornerBar(look: look, active: active, onSelect: onSelect, names: names, pointer: pointer ?? BarPointer(), onSettings: onSettings, onQuit: onQuit)
            .padding(.trailing, look.right)
            .frame(width: canvasSize.width, height: look.height + CornerBarLook.shade, alignment: .topTrailing)
            // 收着时整条连投影都在画布外面，页面一个像素也不变。
            .offset(y: visible || reduceMotion ? 0 : -(look.height + CornerBarLook.shade))
            .opacity(visible || !reduceMotion ? 1 : 0)
            .clipped()
            .allowsHitTesting(visible)
            .accessibilityHidden(!visible)
            .animation(reduceMotion ? .easeOut(duration: 0.15) : .timingCurve(0.2, 0.8, 0.2, 1, duration: 0.24), value: visible)
            .frame(width: canvasSize.width, height: canvasSize.height, alignment: .top)
            .coordinateSpace(.named(CornerBarSpace.name))
    }
}

private struct CornerBar: View {
    enum Spot: Hashable { case page(Int), settings, quit }
    private struct Spots: PreferenceKey {
        static let defaultValue: [Spot: CGRect] = [:]
        static func reduce(value: inout [Spot: CGRect], nextValue: () -> [Spot: CGRect]) { value.merge(nextValue()) { $1 } }
    }

    let look: CornerBarLook
    let active: Int
    let onSelect: (Int) -> Void
    let names: [String]
    @ObservedObject var pointer: BarPointer
    let onSettings: (() -> Void)?
    let onQuit: (() -> Void)?
    @StateObject private var hold = HoldToQuit()
    @SwiftUI.State private var spots: [Spot: CGRect] = [:]
    @Environment(\.barFixture) private var fixture

    /// 鼠标正压在哪个按钮上；指针坐标是画布的，栏从画布右上角往左排。
    private var hovered: Spot? {
        if let fixture { return fixture.hover }
        guard let p = pointer.at else { return nil }
        return spots.first { $0.value.contains(p) }?.key
    }
    private var asking: Bool { hovered == .quit || hold.holding }
    private var light: Bool { T.palette.isLight }
    private var ink: Color { light ? .white : Color(hex: 0xF5F5F7) }

    var body: some View {
        HStack(spacing: look.gap) {
            ViewThatFits(in: .horizontal) {
                HStack(spacing: look.gap) { pages }.fixedSize()
                ScrollView(.horizontal) { HStack(spacing: look.gap) { pages } }.scrollIndicators(.hidden).frame(height: look.button)
            }
            .frame(maxWidth: look.canvas.width - 2 * look.right - 2 * look.side - 2 * look.icon - 60, alignment: .trailing)
            .fixedSize(horizontal: true, vertical: false)
            Rectangle().fill(ink.opacity(0.16)).frame(width: 1, height: 36).padding(.horizontal, look.tight ? 4 : 8)
            if !asking { settings.transition(.opacity) }
            quit.padding(.leading, look.tight ? 2 : 10)
        }
        .animation(.timingCurve(0.2, 0.8, 0.2, 1, duration: 0.2), value: asking)
        .padding(.horizontal, look.side)
        .frame(height: look.height)
        .background(
            UnevenRoundedRectangle(bottomLeadingRadius: look.radius, bottomTrailingRadius: look.radius, style: .continuous)
                .fill(light ? Color(hex: 0x1D1D1F) : Color(hex: 0x34353D))
                .shadow(color: light ? Color(hex: 0x3D1526, 0.30) : .black.opacity(0.55), radius: 20, y: 8)
        )
        .contentShape(Rectangle())
        .onPreferenceChange(Spots.self) { spots = $0 }
    }

    private func report(_ spot: Spot) -> some View {
        // 栏收在画布上面时坐标也跟着上去，不会误中。
        GeometryReader { g in Color.clear.preference(key: Spots.self, value: [spot: g.frame(in: .named(CornerBarSpace.name))]) }
    }
    private func wash(_ spot: Spot) -> Color { hovered == spot ? ink.opacity(light ? 0.16 : 0.13) : .clear }

    private var pages: some View {
        ForEach(Array(names.enumerated()), id: \.offset) { i, name in
            let on = i == active
            Button { onSelect(i) } label: {
                tx(name, look.font, bold: on).lineLimit(1).fixedSize()
                    .foregroundStyle(on ? Color(hex: 0x1D1D1F) : ink.opacity(hovered == .page(i) ? 1 : 0.68))
                    .padding(.horizontal, look.pagePadding).frame(height: look.button)
                    .background(Capsule().fill(on ? (light ? Color(hex: 0xFFF7F9) : Color(hex: 0xF5F5F7)) : wash(.page(i))))
                    .contentShape(Rectangle().inset(by: -14))
            }
            .buttonStyle(PressStyle())
            .background(report(.page(i)))
            .accessibilityAddTraits(on ? .isSelected : [])
        }
    }

    /// 设置：窗口开在主屏。
    private var settings: some View {
        Button { onSettings?() } label: {
            Image(systemName: "gearshape.fill").font(.system(size: look.symbol, weight: .semibold))
                .foregroundStyle(ink.opacity(hovered == .settings ? 1 : 0.68))
                .frame(width: look.icon, height: look.button)
                .background(Capsule().fill(wash(.settings)))
                .contentShape(Rectangle().inset(by: -14))
        }
        .buttonStyle(PressStyle())
        .background(report(.settings))
        .accessibilityLabel(L("设置", "Settings"))
    }

    /// 退出：彻底退出（launchd 不会再拉起，下次开机才回来）。按住一秒，红圈走满才退；点一下没反应。
    private var quit: some View {
        let holding = fixture?.hold ?? (hold.holding ? 1 : 0)
        return HStack(spacing: 2) {
            if asking {
                tx(look.tight ? L("按住", "Hold") : L("按住退出", "Hold to quit"), look.tight ? 28 : 30).foregroundStyle(ink).lineLimit(1).fixedSize()
                    .padding(.leading, look.tight ? 12 : 22).transition(.opacity)
            }
            ZStack {
                Circle().stroke(ink.opacity(asking ? 0.20 : 0), lineWidth: 5).frame(width: 60, height: 60)
                Circle().trim(from: 0, to: holding).stroke(Color(hex: 0xFF6482), style: StrokeStyle(lineWidth: 5, lineCap: .round))
                    .rotationEffect(.degrees(-90)).frame(width: 60, height: 60)
                    .animation(hold.holding ? .linear(duration: HoldToQuit.seconds) : .easeOut(duration: 0.18), value: hold.holding)
                Image(systemName: "power").font(.system(size: look.symbol - 4, weight: .bold)).foregroundStyle(ink.opacity(asking ? 1 : 0.68))
            }
            .frame(width: look.icon, height: look.button)
        }
        .background(Capsule().fill(wash(.quit)))
        .contentShape(Rectangle().inset(by: -14))
        .background(GeometryReader { g in
            Color.clear.contentShape(Rectangle()).preference(key: Spots.self, value: [.quit: g.frame(in: .named(CornerBarSpace.name))])
        })
        .gesture(DragGesture(minimumDistance: 0, coordinateSpace: .named(CornerBarSpace.name))
            .onChanged { v in hold.press(inside: (spots[.quit] ?? .zero).insetBy(dx: -24, dy: -24).contains(v.location)) { onQuit?() } }
            .onEnded { _ in hold.release() })
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(L("退出 Reverie", "Quit Reverie"))
        .accessibilityHint(L("按住一秒", "Hold for one second"))
        .accessibilityAction(named: L("退出", "Quit")) { onQuit?() }
    }
}

enum CornerBarSpace { static let name = "corner-bar" }

/// 出图时把栏定在某个样子上：鼠标停在哪、退出按住了多久。
struct BarFixture: Equatable {
    fileprivate var hover: CornerBar.Spot?
    fileprivate var hold: Double?
    /// open / hover / settings / ask / hold
    static func named(_ name: String) -> BarFixture {
        switch name {
        case "hover": BarFixture(hover: .page(1))
        case "settings": BarFixture(hover: .settings)
        case "ask": BarFixture(hover: .quit, hold: 0)
        case "hold": BarFixture(hover: .quit, hold: 0.62)
        default: BarFixture()
        }
    }
}
private struct BarFixtureKey: EnvironmentKey { static let defaultValue: BarFixture? = nil }
extension EnvironmentValues { var barFixture: BarFixture? { get { self[BarFixtureKey.self] } set { self[BarFixtureKey.self] = newValue } } }

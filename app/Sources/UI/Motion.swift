import SwiftUI

/// 副屏动效的开关、时长和共用件。规矩见 docs/design.md「动效」：
/// 只在内容变化时动；离屏出图、工作台缩绘和快照永远是 `.still`，直接画终态。
enum MotionLevel {
    /// 不动，直接终态（环境默认值，所以 ImageRenderer 出图不会停在动画起点）。
    case still
    /// 系统开了「减弱动态效果」：只留淡入淡出，不位移、不缩放、不滚数字。
    case gentle
    case full
}

private struct MotionLevelKey: EnvironmentKey { static let defaultValue = MotionLevel.still }
extension EnvironmentValues {
    var motion: MotionLevel {
        get { self[MotionLevelKey.self] }
        set { self[MotionLevelKey.self] = newValue }
    }
}

enum Motion {
    /// 换歌：封面、背景交叠。
    static var cover: Animation { paced(.timingCurve(0.45, 0, 0.2, 1, duration: 0.7)) }
    static var backdrop: Animation { paced(.timingCurve(0.45, 0, 0.2, 1, duration: 1.1)) }
    /// 歌名、歌手进场；旧的那份退场更快。
    static var title: Animation { paced(.timingCurve(0.23, 1, 0.32, 1, duration: 0.45)) }
    static var leave: Animation { paced(.easeOut(duration: 0.16)) }
    /// 歌词上滚一行：没有回弹。
    static var lyric: Animation { paced(.spring(duration: 0.55, bounce: 0)) }
    /// 进页时圆环画出、柱子长起。
    static var enter: Animation { paced(.timingCurve(0.23, 1, 0.32, 1, duration: 0.7)) }
    /// 已经在画面上的数值从旧值走到新值（Huemo MAGIC-animated-circular-progress-bar 的曲线）。
    static var value: Animation { paced(.timingCurve(0.25, 0.1, 0.25, 1, duration: 0.4)) }
    /// 播放、暂停：图标变形和封面明暗。
    static var toggle: Animation { paced(.timingCurve(0.23, 1, 0.32, 1, duration: 0.28)) }
    /// 工作台：积木吸附到位、让位。
    static var snap: Animation { paced(.spring(duration: 0.3, bounce: 0.12)) }

    /// 大变化（换歌、开始和停止播放）：临界阻尼，不过头、不回弹，约 1.2 秒停住；中途改目标会带着速度接着走。
    static let bigSeconds = 1.05
    static var big: Animation { paced(.spring(duration: bigSeconds, bounce: 0)) }
    /// 小变化（换分钟、晚到的歌词）：同一条曲线，0.9 秒内停住。
    static var small: Animation { paced(.spring(duration: 0.75, bounce: 0)) }

    /// 整体放慢几倍。应用里永远是 1，只有录像工具（scripts/motion-reel.sh）会调大，好逐帧看。
    nonisolated(unsafe) static var pace = 1.0
    private static func paced(_ a: Animation) -> Animation { pace == 1 ? a : a.speed(1 / pace) }
}

extension Animation {
    /// 晚一点开始；和 `Motion` 的时长一起放慢。
    func lag(_ seconds: Double) -> Animation { delay(seconds * Motion.pace) }
}

/// 进页动画放不放：键盘翻页、换主题换字体引起的重建都不放，只有点击、滑动、菜单翻页和数据第一次到才放。
enum MotionGate {
    nonisolated(unsafe) private static var quietUntil = Date.distantPast
    nonisolated(unsafe) private static var last: (look: String, page: String)?

    static var quiet: Bool { Date() < quietUntil }

    nonisolated(unsafe) private static var dataQuietUntil = Date.distantPast
    nonisolated(unsafe) private static var periodUntil = Date.distantPast
    /// 刚唤醒：睡着时攒下的变化直接显示结果，不补播。给一轮刷新留够时间。
    static var dataQuiet: Bool { Date() < dataQuietUntil }
    static func woke() { dataQuietUntil = Date().addingTimeInterval(90) }
    /// 人刚按了换周期：多出来的行也跟着翻进来。
    static var changingPeriod: Bool { Date() < periodUntil }
    static func periodTapped() { dataQuietUntil = .distantPast; periodUntil = Date().addingTimeInterval(0.3) }
    static func hush() { quietUntil = Date().addingTimeInterval(0.4) }

    /// 根视图每次重算时报一次：页没变、外观变了，就是换主题换字体的重建。
    static func note(look: String, page: String) {
        if let last, last.page == page, last.look != look { hush() }
        last = (look, page)
    }
}

/// 会走的数值：旧值走到新值，`content` 按中间值逐帧重画。
/// 混搭页翻进来时从 0 走到当前值；三个主页面的进场由 `PageFlow` 管，第一次打开直接是终态。
struct RollingValue<Content: View>: View {
    let value: Double
    var delay: Double = 0
    var big = false
    var small: Animation = Motion.small
    /// 变化不到这么多就直接换，不动（一直在慢慢走的进度条用）。
    var slack = 0.0
    @ViewBuilder let content: (Double) -> Content

    var body: some View {
        Rolled(value: value, big: { _, _ in big }, small: small, same: { abs($0 - $1) < slack }) { a, b, p in Arriving(delay: delay) { content(blend(a, b, p) * $0) } }
    }
}

/// 混搭页翻进来时从 0 到 1 走一次；别的时候一直是 1。
struct Arriving<Content: View>: View {
    var delay: Double = 0
    @ViewBuilder let content: (Double) -> Content
    @Environment(\.motion) private var motion
    @Environment(\.pageFlow) private var page
    @SwiftUI.State private var arrived = false

    var body: some View {
        Enter(k: motion == .full && page.simple && page.weight < 0.5 && !arrived ? 0 : 1, content: content)
            .onAppear {
                guard !arrived else { return }
                if motion == .full, page.simple { withAnimation(Motion.enter.lag(delay)) { arrived = true } } else { arrived = true }
            }
    }

    private struct Enter: View, Animatable {
        var k: Double
        let content: (Double) -> Content
        var animatableData: Double { get { k } set { k = newValue } }
        var body: some View { content(k) }
    }
}

/// 整块内容换掉时，旧的留在底下，新的盖在上面淡进来，完全盖住后再撤旧的——中间不会露底、不会变暗。
struct Crossfade<Value: Equatable, Content: View>: View {
    let value: Value
    let animation: Animation
    @ViewBuilder let content: (Value) -> Content
    @Environment(\.motion) private var motion
    @SwiftUI.State private var outgoing: Value?
    @SwiftUI.State private var shown = 1.0
    @SwiftUI.State private var round = 0

    var body: some View {
        ZStack {
            if let outgoing { content(outgoing) }
            content(value).opacity(shown)
        }
        .onChange(of: value) { old, _ in
            guard motion != .still else { return }
            outgoing = old
            shown = 0
            round += 1
            let mine = round
            // 先让「新内容全透明」落一帧，再开始淡入；同一次更新里写 0 又写 1 不会产生动画。
            DispatchQueue.main.async {
                withAnimation(animation) { shown = 1 } completion: { if round == mine { outgoing = nil } }
            }
        }
    }
}

/// 换内容：旧的很快淡掉，新的淡入（文字块再从下面 `rise` 的位置上来）。两份叠在一起，不撑开版面。
struct Swap<Key: Hashable, Content: View>: View {
    let key: Key
    var rise: CGFloat = 0
    var alignment: Alignment = .topLeading
    @ViewBuilder let content: Content
    @Environment(\.motion) private var motion

    var body: some View {
        ZStack(alignment: alignment) {
            content.id(key).transition(transition)
        }
        .animation(motion == .still ? nil : Motion.title, value: key)
    }

    private var transition: AnyTransition {
        guard motion != .still else { return .identity }
        let rise = motion == .full ? rise : 0
        return .asymmetric(
            insertion: .opacity.combined(with: .offset(y: rise)).animation(Motion.title.lag(0.08)),
            removal: .opacity.animation(Motion.leave))
    }
}

import SwiftUI

/// 音乐页的大动作：开始 / 停止播放、换歌。
/// 画面只由两个数决定——`scene`（0 整屏时钟，1 播放页）和 `pos`（一卷歌里走到第几首）。
/// 两个数各由一根临界阻尼弹簧带着走，所以随时能打断、倒回；停下来以后是整数，页面就是原来的样子，没有任何逐帧重画。

// MARK: - 一帧的样子

struct SongFlow: Equatable {
    var scene = 1.0
    /// 翻页时这一页的字露出多少（`PageFlow.text`）；不翻页是 1。
    var page = 1.0
    /// 旧歌到新歌走了多少。
    var q = 0.0
    /// 1 往后换（新的从下面上来），-1 往回换（从上面下来）。
    var dir = 1.0
    /// 晚到的歌词自己进场走了多少。
    var late = 1.0
    var textMoves = false
    var coverMoves = false
    /// 颜色从这里散开（封面中心），最远要走到哪。
    var center = CGPoint.zero
    var reach: CGFloat = 1
    /// 小时间在封面下面的版式：封面从屏幕上沿进来，把时钟往下赶；其余从左边进来。
    var fromTop = false
    /// 封面下边缘停在哪。
    var coverEdge: CGFloat = 0

    static let rest = SongFlow()
    var busy: Bool { scene < 1 || page < 1 || q > 0 || late < 1 }

    init() {}
    init(size: CGSize, center: CGPoint) {
        self.center = center
        reach = [CGPoint.zero, CGPoint(x: size.width, y: 0), CGPoint(x: 0, y: size.height), CGPoint(x: size.width, y: size.height)]
            .map { hypot($0.x - center.x, $0.y - center.y) }.max() ?? 1
    }

    // 换歌：颜色的前沿从封面往外走，走到哪里哪里的字换成新的

    /// 屏幕小，前沿也窄一些。
    private var k: Double { min(1, max(0.45, reach / 2057)) }
    var soft: Double { 430 * k }
    /// 前沿外圈半径。q 到 0.98 时已经整个走出画面。
    var front: Double { blend(120 * k, reach + 503, unit((q - 0.05) / 0.93)) }
    private var edge: Double { front - soft * 0.35 }
    func passed(_ d: Double) -> Double { smooth((edge - d) / (330 * k)) }
    /// 前沿经过时顶一下：一个鼓包，过去就回到 0，不来回抖。
    func nudge(_ d: Double) -> Double {
        guard coverMoves, q > 0, q < 1 else { return 0 }
        let x = edge - d
        return exp(-x * x / ((x < 0 ? 36_000 : 60_000) * k * k)) * smooth(q / 0.1) * smooth((1 - q) / 0.16)
    }
    /// 向上顶起时，位移和放大都要算进字框上方实际剩下的空间。
    func textNudge(_ d: Double, amplitude: CGFloat, scale: CGFloat, height: CGFloat, headroom: CGFloat) -> Double {
        let bump = nudge(d)
        guard dir > 0 else { return bump }
        return min(bump, max(0, headroom - 3) / (amplitude + scale * height / 2))
    }
    /// 前沿亮边的浓度。
    var crest: Double { coverMoves ? 0.62 * sin(.pi * unit(q * 1.02)) : 0 }

    /// 封面：先收一点再走，走完放平。
    var coverTravel: Double { 1 - pow(1 - unit(q / 0.86), 1.7) }
    var coverLift: Double { let c = coverTravel; return pow(4 * c * (1 - c), 0.6) }
    /// 进度条和时间从旧歌走到新歌。
    var meter: Double { smooth(q / 0.9) }

    // 开始 / 停止播放

    /// 弹簧剩下的一点尾巴不画：到这里画面上已经没有东西在动。
    static func settled(_ s: Double) -> Double { s > 1 - tail ? 1 : s < tail ? 0 : s }
    private static let tail = 0.008

    /// 靠近整屏时钟那一头收得比弹簧快：停止播放时数字利落地落到位，不在最后一点上慢慢爬。
    var clockShrink: Double {
        let x = unit((scene - Self.tail) / (0.94 - Self.tail))
        return 1 - pow(1 - x * x / (x + 0.04) * 1.04, 1.5)
    }
    /// 封面从屏幕外推进来，1 到位。
    var coverPush: Double { 1 - pow(1 - unit(scene / 0.92), 1.6) }
    /// 封面离自己的位置还差多远；颜色跟着封面的中心一起进来，不会自己先冒出一团。
    var coverShift: CGSize {
        guard scene < 1 else { return .zero }
        return fromTop ? CGSize(width: 0, height: -(coverEdge + 70) * (1 - coverPush)) : CGSize(width: -(center.x * 2 + 70) * (1 - coverPush), height: 0)
    }
    var sceneFront: Double { (reach + 500) * pow(unit(scene / 0.84), 1.25) }
    /// 小时间到位之后歌名才出来，不和正在缩小的大数字叠在一起。
    func entered(_ d: Double) -> Double { smooth((scene - 0.80 - 0.08 * unit(d / reach)) / 0.11) }
    var barGrow: Double { smooth((scene - 0.62) / 0.35) }
    func popped(_ d: Double) -> Double { smooth((scene - 0.72 - 0.08 * unit(d / reach)) / 0.18) }

    func distance(_ p: CGPoint) -> Double { hypot(p.x - center.x, p.y - center.y) }
}

/// 同一处的两份内容里，这一份是新来的、要走的，还是两首歌共用的。
enum FlowRole { case steady, arriving, leaving }

private struct FlowKey: EnvironmentKey { static let defaultValue = SongFlow.rest }
private struct FlowOriginKey: EnvironmentKey { static let defaultValue = CGPoint.zero }
private struct FlowRoleKey: EnvironmentKey { static let defaultValue = FlowRole.steady }
extension EnvironmentValues {
    var songFlow: SongFlow { get { self[FlowKey.self] } set { self[FlowKey.self] = newValue } }
    /// 这一块文字左边缘、竖直中线在画布上的位置；用来算前沿什么时候走到。
    var flowOrigin: CGPoint { get { self[FlowOriginKey.self] } set { self[FlowOriginKey.self] = newValue } }
    var flowRole: FlowRole { get { self[FlowRoleKey.self] } set { self[FlowRoleKey.self] = newValue } }
}

// MARK: - 一卷歌

/// 画面上的一首歌。
struct SongFace: Identifiable {
    let id: Int
    var vm: MusicVM
    var role = FlowRole.steady
}

/// 这一帧要画的东西。
struct FlowStageState {
    var flow: SongFlow
    /// 正在显示（或正在进来）的这首。
    var vm: MusicVM
    var faces: [SongFace]
    var from: MusicVM? { faces.count > 1 ? faces[0].vm : nil }
    /// 歌名没变（封面晚到）时，文字只画一份。
    var textFaces: [SongFace] { flow.textMoves ? faces : [steady] }
    /// 只在扫过新旧歌名的最后一个位置、旧字全翻走后，把控制权交给新播放器。
    func transportIdentity(titleDistances: [TrackIdentity: Double]) -> TrackIdentity? {
        guard flow.textMoves, let old = from?.identity, let new = vm.identity, old.source != new.source else {
            return vm.identity
        }
        guard let outgoing = titleDistances[old], let incoming = titleDistances[new],
              flow.passed(max(outgoing, incoming)) >= 1 else { return old }
        return new
    }
    var coverFaces: [SongFace] { flow.coverMoves ? faces : [steady] }
    private var steady: SongFace { var f = faces[faces.count - 1]; f.role = .steady; return f }

    static func rest(_ vm: MusicVM, size: CGSize = Stage.canvas, center: CGPoint = .zero) -> Self {
        var flow = SongFlow(size: size, center: center)
        flow.scene = 1
        return Self(flow: flow, vm: vm, faces: [SongFace(id: 0, vm: vm)])
    }
}

/// 决定什么时候换、往哪边换。只在主线程用；自己不触发重画，由 `MusicFlowStage` 的两个弹簧值带动。
final class SongDeck {
    /// 新歌最多等封面这么久；到点歌名先换，封面来了再走一次封面那部分。
    static let patience: TimeInterval = 0.6

    private(set) var faces: [Int: MusicVM] = [:]
    private(set) var target = 0
    /// 这一次移动从哪里出发，决定往回走时是「倒着放」还是「往上翻」。
    private var origin = 0
    private var sawIdle = false
    private(set) var latest = MusicVM()
    /// 弹簧现在走到哪（每帧由页面写回来）。
    var position = 0.0
    var sceneAt = 0.0
    private var trail: [TrackIdentity] = []
    private var hint: (dir: Int, at: Date)?
    private(set) var waitingSince: Date?
    var round = 0

    var current: MusicVM? { faces[target] }

    func note(direction: Int) { hint = (direction, Date()) }

    func send(_ command: Controls.Command, to identity: TrackIdentity?, using actions: MusicActions) {
        guard let identity, actions.send(command, identity) else { return }
        switch command {
        case .previous: note(direction: -1)
        case .next: note(direction: 1)
        case .playPause: break
        }
    }

    /// 每次刷新都报一次现在的真实状态：还是同一首就更新画面上这份，不是就先不动，等 `next`。
    func absorb(_ live: MusicVM) {
        latest = live
        guard live.phase == .track else { sawIdle = true; faces[target]?.now = live.now; return }
        // 打开页面时已经在放：直接显示。从整屏时钟开始的第一首要先等封面，由 `next` 决定。
        guard let shown = current else { if !sawIdle { faces[target] = live; remember(live.identity, direction: 1) }; return }
        if live.identity != shown.identity || (shown.coverPending && !live.coverPending) { faces[target]?.now = live.now; return }
        var vm = live
        if live.coverPending && !shown.coverPending { keepCover(of: shown, in: &vm); vm.coverPending = false }   // 刚切回来的歌，封面手里就有
        faces[target] = vm
    }

    enum Step: Equatable { case none, wait(TimeInterval), go }
    /// 现在该不该换。
    func next(at now: Date) -> Step {
        guard latest.phase == .track else { waitingSince = nil; return .none }
        if let shown = current, shown.identity == latest.identity, !(shown.coverPending && !latest.coverPending) { waitingSince = nil; return .none }
        if !latest.coverPending || cached(latest) != nil { return .go }
        // 连着跳歌也从第一次算起，歌名不会一直不换。
        let since = waitingSince ?? now
        waitingSince = since
        let left = Self.patience - now.timeIntervalSince(since)
        return left > 0.01 ? .wait(left) : .go
    }

    /// 把最新的歌放上来。`resting` 为真（整屏时钟停着）时直接换掉，不用翻。
    func commit(resting: Bool) {
        waitingSince = nil
        var vm = latest
        if vm.coverPending, let old = cached(vm) { keepCover(of: old, in: &vm); vm.coverPending = false }
        let same = current?.identity == vm.identity
        let direction = same ? (target >= origin ? 1 : -1) : heading(to: vm.identity)
        remember(vm.identity, direction: direction)
        guard !resting, current != nil else { faces[target] = vm; return }
        if abs(position - position.rounded()) < 0.02 { origin = Int(position.rounded()) }
        let visible = Int(position.rounded(.down))...Int(position.rounded(.up))
        var i = visible.contains(target) ? target + direction : target      // 还没露面的那首直接换掉，不排队
        while visible.contains(i), faces[i]?.identity != vm.identity { i += direction }
        faces[i] = vm
        target = i
    }

    /// 停稳了：只留画面上这首。
    func settle() {
        origin = target
        faces = faces.filter { $0.key == target }
    }

    func frame(position p: Double, scene: Double, late: Double, size: CGSize, center: CGPoint) -> FlowStageState {
        position = p; sceneAt = scene
        var flow = SongFlow(size: size, center: center)
        flow.scene = SongFlow.settled(scene)
        flow.late = late > 0.9985 ? 1 : late
        let forward = p >= Double(origin)
        var a = Int(forward ? p.rounded(.down) : p.rounded(.up)), q = abs(p - Double(a))
        flow.dir = forward ? 1 : -1
        if q > 0.9985 { a += forward ? 1 : -1; q = 0 } else if q < 0.0015 { q = 0 }
        let b = a + (forward ? 1 : -1)
        let fallback = current ?? latest
        guard q > 0, let from = faces[a], let to = faces[b] else {
            let vm = faces[a] ?? fallback
            return FlowStageState(flow: flow, vm: vm, faces: [SongFace(id: a, vm: vm)])
        }
        flow.q = q
        flow.textMoves = from.identity != to.identity
        flow.coverMoves = from.artwork !== to.artwork
        // 要走的画在前面（底下）；倒回去时也一样，只是 q 往回走。
        return FlowStageState(flow: flow, vm: to, faces: [SongFace(id: a, vm: from, role: .leaving), SongFace(id: b, vm: to, role: .arriving)])
    }

    private func cached(_ vm: MusicVM) -> MusicVM? { faces.values.first { $0.identity == vm.identity && !$0.coverPending && $0.artwork != nil } }
    private func keepCover(of old: MusicVM, in vm: inout MusicVM) { vm.artwork = old.artwork; vm.palette = old.palette; vm.backdrop = old.backdrop }

    /// 按过上一首，或换回的正是刚才那首，就往回翻。
    private func heading(to id: TrackIdentity?) -> Int {
        if let hint, Date().timeIntervalSince(hint.at) < 3 { self.hint = nil; return hint.dir }
        return trail.count > 1 && trail[trail.count - 2] == id ? -1 : 1
    }
    private func remember(_ id: TrackIdentity?, direction: Int) {
        guard let id, trail.last != id else { return }
        if direction < 0, !trail.isEmpty { trail.removeLast(); if trail.last != id { trail.append(id) } } else { trail.append(id) }
        if trail.count > 20 { trail.removeFirst() }
    }
}

// MARK: - 舞台

/// 离屏逐帧出图时直接指定这一帧，不等真实时间。
struct FlowProbe {
    var from: MusicVM?
    var q = 0.0, dir = 1.0, scene = 1.0, late = 1.0
}
private struct FlowProbeKey: EnvironmentKey { static let defaultValue: FlowProbe? = nil }
extension EnvironmentValues {
    var flowProbe: FlowProbe? { get { self[FlowProbeKey.self] } set { self[FlowProbeKey.self] = newValue } }
}

/// 音乐页外面这一层：收真实播放状态，决定何时换，把每一帧交给 `content` 画。
struct MusicFlowStage<Content: View>: View {
    let live: MusicVM
    let size: CGSize
    /// 封面中心，颜色从这里散开。
    let center: CGPoint
    /// 没放歌时这一页是整屏时钟；混搭页不是，开始和停止不做整屏过渡。
    let clockPage: Bool
    /// 小时间在封面下面时给出封面下边缘，封面就从上沿进来。
    let coverAbove: CGFloat?
    @ViewBuilder let content: (FlowStageState, SongDeck) -> Content
    @Environment(\.motion) private var motion
    @Environment(\.flowProbe) private var probe
    @Environment(\.pageFlow) private var page
    @SwiftUI.State private var deck = SongDeck()
    @SwiftUI.State private var position = 0.0
    @SwiftUI.State private var scene: Double
    @SwiftUI.State private var late = 1.0
    @SwiftUI.State private var gentleTrackShown = false

    init(live: MusicVM, size: CGSize, center: CGPoint, clockPage: Bool, coverAbove: CGFloat? = nil, @ViewBuilder content: @escaping (FlowStageState, SongDeck) -> Content) {
        self.coverAbove = coverAbove
        self.live = live; self.size = size; self.center = center; self.clockPage = clockPage; self.content = content
        _scene = SwiftUI.State(initialValue: live.phase == .track || !clockPage ? 1 : 0)
    }

    private struct Trigger: Equatable { var phase: MusicVM.Phase; var identity: TrackIdentity?; var pending: Bool }

    var body: some View {
        if let probe {
            draw(probed(probe))
        } else if motion != .full {
            // 从整屏时钟开始时等封面和底色就绪；已经在播放页就不退回时钟。
            let ready = !live.coverPending || live.backdrop != nil
            let showTrack = !clockPage || live.phase == .track && (motion == .still || gentleTrackShown || ready)
            draw(resting(showTrack: showTrack))
                .id(showTrack)
                .transition(motion == .still ? .identity : .opacity)
                .animation(motion == .still ? nil : .easeOut(duration: 0.35), value: showTrack)
                .onChange(of: showTrack, initial: true) { gentleTrackShown = showTrack }
        } else {
            let _ = deck.absorb(live)
            Frames(position: position, scene: scene, late: late) { p, s, l in
                draw(clockPage || live.phase == .track ? deck.frame(position: p, scene: s, late: l, size: size, center: center) : resting(showTrack: true))
            }
            .onChange(of: Trigger(phase: live.phase, identity: live.identity, pending: live.coverPending), initial: true) { react() }
            // 翻页途中先不换歌、不开始也不停，翻完马上接上。
            .onChange(of: page.staged) { _, moving in if !moving { react() } }
            .onChange(of: RightKey(live)) { old, new in
                // 歌已经换好、歌词才到：歌词自己进来，别的不动。
                guard old.identity == new.identity, old.waiting, !new.waiting else { return }
                late = 0
                DispatchQueue.main.async { withAnimation(Motion.small) { late = 1 } }
            }
        }
    }

    private struct RightKey: Equatable {
        var identity: TrackIdentity?; var waiting: Bool
        init(_ vm: MusicVM) { identity = vm.identity; waiting = vm.lyrics.isEmpty && vm.lyricsPending }
    }

    private func draw(_ state: FlowStageState) -> some View {
        var s = state
        s.flow.page = page.text
        if let coverAbove { s.flow.fromTop = true; s.flow.coverEdge = coverAbove }
        return content(s, deck).environment(\.songFlow, s.flow)
    }

    private func resting(showTrack: Bool) -> FlowStageState {
        var s = FlowStageState.rest(live, size: size, center: center)
        s.flow.scene = showTrack ? 1 : 0
        return s
    }

    private func probed(_ p: FlowProbe) -> FlowStageState {
        var s = FlowStageState.rest(live, size: size, center: center)
        s.flow.scene = p.scene; s.flow.late = p.late; s.flow.dir = p.dir
        if let from = p.from, p.q > 0, p.q < 1 {
            s.flow.q = p.q
            s.flow.textMoves = from.identity != live.identity
            s.flow.coverMoves = from.artwork !== live.artwork
            s.faces = [SongFace(id: -1, vm: from, role: .leaving), SongFace(id: 0, vm: live, role: .arriving)]
        }
        return s
    }

    private func react() {
        guard !page.staged else { return }
        guard deck.latest.phase == .track else {
            _ = deck.next(at: Date())
            if clockPage { move { scene = 0 } }
            return
        }
        switch deck.next(at: Date()) {
        case .none:
            if scene != 1 { move { scene = 1 } }
        case .wait(let seconds):
            DispatchQueue.main.asyncAfter(deadline: .now() + seconds * Motion.pace) { react() }
        case .go:
            deck.commit(resting: clockPage && deck.sceneAt < 0.0015)
            move { position = Double(deck.target); scene = 1 }
        }
    }

    private func move(_ change: () -> Void) {
        deck.round += 1
        let mine = deck.round
        withAnimation(Motion.big, completionCriteria: .removed) { change() } completion: { if deck.round == mine { deck.settle() } }
    }

    private struct Frames<Inner: View>: View, Animatable {
        var position: Double, scene: Double, late: Double
        let content: (Double, Double, Double) -> Inner
        var animatableData: AnimatablePair<Double, AnimatablePair<Double, Double>> {
            get { .init(position, .init(scene, late)) }
            set { position = newValue.first; scene = newValue.second.first; late = newValue.second.second }
        }
        var body: some View { content(position, scene, late) }
    }
}

// MARK: - 各种东西怎么跟着动

extension View {
    /// 一段文字：换歌时逐字上下翻，开始播放时逐字翻出来，前沿经过时顶一下。始终是实心字，不靠变淡。
    /// `lead` 是这段文字里离块左边多远（歌词行、时间行右端的数字）。
    func flowText(nudge: CGFloat = 32, dx: CGFloat = 0, dy: CGFloat = 0, titleHeadroom: CGFloat? = nil) -> some View {
        modifier(FlowText(amp: nudge, dx: dx, dy: dy, titleHeadroom: titleHeadroom))
    }
    /// 一个按钮：前沿经过时顶一下；开始播放时从小变大。
    func flowPop() -> some View { modifier(FlowPop()) }
    /// 律动条：来的时候从中线长开，走的时候收回中线。
    func flowGrow() -> some View { modifier(FlowGrow()) }
    @ViewBuilder func flowOrigin(_ x: CGFloat, _ y: CGFloat) -> some View { environment(\.flowOrigin, CGPoint(x: x, y: y)) }
}

private struct FlowText: ViewModifier {
    let amp: CGFloat, dx: CGFloat, dy: CGFloat
    let titleHeadroom: CGFloat?
    @Environment(\.songFlow) private var flow
    @Environment(\.flowOrigin) private var origin
    @Environment(\.flowRole) private var role
    @Environment(\.flowLate) private var late

    func body(content: Content) -> some View {
        if !flow.busy {
            content.transition(.identity)
        } else if flow.page < 1, flow.scene == 1, flow.q == 0, flow.late == 1 {
            // 单纯翻页按原排版整行翻；重画字形会把该截断的字缩进去，落定时跳一下。
            content.modifier(Flip(show: flow.page, up: false))
                .background {
                    if PageAudit.on {
                        GeometryReader { PageAudit.see(.fixed, $0.frame(in: .named(PageAudit.space)), show: flow.page, name: "song") }
                    }
                }
                .transition(.identity)
        } else if #available(macOS 15, *) {
            // 逐字画时系统不再按行高缩字，所以排版仍由原来那份（不画）决定，逐字的那份按它的宽度等比缩，字号不跳。
            content.hidden().overlay(alignment: .topLeading) {
                GeometryReader { g in
                    if PageAudit.on, flow.page < 1 { PageAudit.see(.fixed, g.frame(in: .named(PageAudit.space)), show: flow.page, name: "song") }
                    content.fixedSize().textRenderer(FlowGlyphs(
                        flow: flow, role: role, origin: CGPoint(x: origin.x + dx, y: origin.y + dy),
                        amp: amp, late: late ? flow.late : 1, room: g.size.width,
                        headroom: g.frame(in: .named(FlowSpace.name)).minY, titleHeadroom: titleHeadroom
                    ))
                }
            }
            .transition(.identity)
        } else {
            // macOS 14 不能逐字画：整行一起翻。
            let d = flow.distance(CGPoint(x: origin.x + dx + 200, y: origin.y + dy)), show = Self.shown(flow, role, d) * (late ? smooth(flow.late) : 1)
            content.visualEffect { v, g in v.offset(y: (1 - show) * (role == .leaving ? -1 : 1) * flow.dir * g.size.height * 1.1) }
                .clipped().transition(.identity)
        }
    }

    /// 这一处现在露出多少（1 完整，0 完全翻走）。
    static func shown(_ flow: SongFlow, _ role: FlowRole, _ d: Double) -> Double {
        let enter = (flow.scene < 1 ? flow.entered(d) : 1) * flow.page
        switch role {
        case .steady: return enter
        case .leaving: return enter * (1 - flow.passed(d))
        case .arriving: return enter * (flow.q > 0 && flow.textMoves ? flow.passed(d) : 1)
        }
    }
}

/// 晚到的歌词只让歌词自己逐字进来，用单独的环境开关，免得歌名也跟着翻一遍。
private struct FlowLateKey: EnvironmentKey { static let defaultValue = false }
extension EnvironmentValues { var flowLate: Bool { get { self[FlowLateKey.self] } set { self[FlowLateKey.self] = newValue } } }

@available(macOS 15, *)
private struct FlowGlyphs: TextRenderer {
    let flow: SongFlow, role: FlowRole, origin: CGPoint, amp: CGFloat, late: Double, room: CGFloat
    let headroom: CGFloat, titleHeadroom: CGFloat?
    var displayPadding: EdgeInsets { EdgeInsets(top: 80, leading: 20, bottom: 80, trailing: 40) }

    func draw(layout: Text.Layout, in ctx: inout GraphicsContext) {
        for line in layout {
            let full = line.typographicBounds.rect, fit = full.width > room + 0.5 ? room / full.width : 1
            // 绕这一行的顶边缩：行顶不在 0，绕 0 缩会整行偏上，停稳时往下跳一截。
            let shrink = CGAffineTransform(translationX: 0, y: full.minY * (1 - fit)).scaledBy(x: fit, y: fit), row = full.applying(shrink)
            for run in line {
                for slice in run {
                    let r = slice.typographicBounds.rect.applying(shrink)
                    let d = flow.distance(CGPoint(x: origin.x + r.midX, y: origin.y))
                    let show = FlowText.shown(flow, role, d) * (late < 1 ? smooth(late * 1.6 - 0.6 * unit(r.midX / 960)) : 1)
                    if show <= 0.002 { continue }
                    let scale: CGFloat = amp > 40 ? 0.17 : amp > 32 ? 0.12 : 0.07
                    let f = flow.textNudge(d, amplitude: amp, scale: scale, height: r.height, headroom: headroom)
                    var c = ctx
                    if let titleHeadroom, flow.textMoves {
                        // 先确定不动的上边界，再顶起和翻字；不让字越过上面时间日期所在的行。
                        c.clip(to: Path(CGRect(x: row.minX - 20, y: row.minY - titleHeadroom, width: row.width + 60, height: row.height + titleHeadroom + 80)))
                    }
                    if abs(f) > 0.002 {
                        let s = 1 + scale * f
                        c.translateBy(x: r.midX, y: r.midY - flow.dir * f * amp)
                        c.scaleBy(x: s, y: s)
                        c.translateBy(x: -r.midX, y: -r.midY)
                    }
                    if show < 0.998 {
                        // 翻的时候只在自己这一行里露出来，不盖到上下行。
                        c.clip(to: Path(CGRect(x: r.minX - 6, y: row.minY, width: r.width + 12, height: row.height)))
                        c.translateBy(x: 0, y: (1 - show) * (role == .leaving ? -1 : 1) * flow.dir * row.height * 1.05)
                    }
                    c.concatenate(shrink)
                    c.draw(slice)
                }
            }
        }
    }
}

private struct FlowPop: ViewModifier {
    @Environment(\.songFlow) private var flow
    func body(content: Content) -> some View {
        content.visualEffect { [flow] v, g in
            let r = g.frame(in: .named(FlowSpace.name)), d = flow.distance(CGPoint(x: r.midX, y: r.midY))
            let f = flow.nudge(d), s = (flow.scene < 1 ? flow.popped(d) : 1) * flow.page
            return v.scaleEffect(max(0.0001, s * (1 + 0.2 * f))).offset(y: -flow.dir * f * 40)
        }
    }
}

private struct FlowGrow: ViewModifier {
    @Environment(\.songFlow) private var flow
    @Environment(\.flowOrigin) private var origin
    @Environment(\.flowRole) private var role
    @Environment(\.flowLate) private var late
    func body(content: Content) -> some View {
        let d = flow.distance(CGPoint(x: origin.x + 300, y: origin.y))
        content.scaleEffect(y: max(0.0001, FlowText.shown(flow, role, d) * (late ? smooth(flow.late) : 1)))
    }
}

/// 画布坐标系的名字。
enum FlowSpace { static let name = "music-canvas" }

/// 几份内容左对齐叠着放。和 ZStack 的差别：每份都按外面给的尺寸排，只有一份时和直接放没有区别
///（ZStack 会按算出来的尺寸再排一遍，会缩字的行就小了一截）。
struct Overlap: Layout {
    /// 0 顶对齐，0.5 竖直居中。
    let vertical: CGFloat
    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        subviews.reduce(.zero) { let s = $1.sizeThatFits(proposal); return CGSize(width: max($0.width, s.width), height: max($0.height, s.height)) }
    }
    func placeSubviews(in b: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        for v in subviews { v.place(at: CGPoint(x: b.minX, y: b.minY + b.height * vertical), anchor: UnitPoint(x: 0, y: vertical), proposal: proposal) }
    }
}

// MARK: - 背景和封面

/// 背景：新歌的颜色从封面往外盖过旧的，前沿带一道亮边。开始播放时同样从封面盖过整屏时钟。
struct FlowBackground: View {
    let faces: [SongFace]
    let flow: SongFlow
    let size: CGSize
    var center = UnitPoint(x: 0.12, y: 0.5)
    var additionalShade: Double = 0

    private var pivot: UnitPoint { UnitPoint(x: flow.center.x / size.width, y: flow.center.y / size.height) }

    var body: some View {
        ZStack {
            ForEach(faces) { face in
                let base = CoverBackground(backdrop: face.vm.backdrop, palette: face.vm.palette, center: center, size: size, additionalShade: additionalShade)
                switch face.role {
                case .steady: base.transition(.identity)
                case .leaving: base.scaleEffect(1 + 0.3 * flow.coverTravel, anchor: pivot).transition(.identity)
                case .arriving:
                    base.scaleEffect(1 + 0.45 * (1 - flow.coverTravel), anchor: pivot).mask { disc(flow.front) }
                        .overlay { ring(face.vm.palette.glow) }.transition(.identity)
                }
            }
        }
        .frame(width: size.width, height: size.height)
        .clipped()
        .modifier(SceneMask(flow: flow))
    }

    private func disc(_ r: Double) -> some View { FlowDisc(radius: r, soft: flow.soft, center: pivot) }

    private func ring(_ glow: Color) -> some View {
        let hot = NSColor(glow).usingColorSpace(.sRGB)?.blended(withFraction: 0.35, of: .white).map { Color(nsColor: $0) } ?? glow
        let r = flow.front + flow.soft * 0.13, w = flow.soft * 0.93
        return RadialGradient(stops: [.init(color: hot.opacity(0), location: 0), .init(color: hot.opacity(flow.crest), location: 0.62), .init(color: hot.opacity(0), location: 1)],
                              center: pivot, startRadius: max(0, r - w), endRadius: max(1, r))
            .blendMode(T.palette.isLight ? .softLight : .screen)
    }
}

/// 中间实、边上渐隐的圆。
private struct FlowDisc: View {
    let radius: Double, soft: Double, center: UnitPoint
    var body: some View {
        RadialGradient(stops: (0...6).map { .init(color: .black.opacity(1 - smooth(Double($0) / 6)), location: Double($0) / 6) },
                       center: center, startRadius: max(0, radius - soft), endRadius: max(0.1, radius))
    }
}

/// 播放页的底从封面那里盖过整屏时钟；停着时什么也不加。
private struct SceneMask: ViewModifier {
    let flow: SongFlow
    func body(content: Content) -> some View {
        if flow.scene < 1 {
            GeometryReader { g in
                content.mask {
                    FlowDisc(radius: flow.sceneFront, soft: min(flow.soft, flow.sceneFront), center: UnitPoint(x: (flow.center.x + flow.coverShift.width) / g.size.width, y: (flow.center.y + flow.coverShift.height) / g.size.height))
                }
            }.transition(.identity)
        } else {
            content.transition(.identity)
        }
    }
}

/// 封面换歌怎么走：整高的竖着翻过去；横跨整宽的左右推；夹在别的积木中间的只在自己框里滑。
struct FlowCover<Cover: View>: View {
    enum Path: Equatable { case vertical(CGFloat), horizontal(CGFloat), inside(CGFloat) }
    let faces: [SongFace]
    let flow: SongFlow
    let path: Path
    /// 封面右边缘在画布上的位置：开始播放时从屏幕左边外面推到这里。
    let right: CGFloat
    @ViewBuilder let cover: (MusicVM, CGFloat?) -> Cover

    static func path(cell: CGRect, canvas: CGSize) -> Path {
        if cell.height >= canvas.height * 0.8 { return .vertical(canvas.height + 12) }
        if cell.width >= canvas.width * 0.8 { return .horizontal(canvas.width) }
        return .inside(min(cell.width, cell.height) + 12)
    }

    var body: some View {
        let moving = faces.count > 1
        ZStack {
            ForEach(faces) { face in
                let away: Double = face.role == .leaving ? -flow.dir * flow.coverTravel : face.role == .arriving ? flow.dir * (1 - flow.coverTravel) : 0
                cover(face.vm, moving && isVertical ? 32 * min(1, flow.coverLift * 1.6) : nil)
                    .modifier(Push(path: path, away: away, lift: moving ? flow.coverLift : 0))
                    .transition(.identity)
            }
        }
        .modifier(Window(on: moving && isInside, glow: glow))
        .offset(x: flow.scene < 1 && !flow.fromTop ? -(right + 70) * (1 - flow.coverPush) : 0, y: flow.fromTop ? flow.coverShift.height : 0)
    }

    private var glow: Color {
        guard let a = faces.first?.vm.palette.glow, let b = faces.last?.vm.palette.glow else { return .clear }
        return NSColor(a).usingColorSpace(.sRGB).flatMap { x in NSColor(b).usingColorSpace(.sRGB).flatMap { x.blended(withFraction: flow.meter, of: $0) } }.map { Color(nsColor: $0) } ?? b
    }
    private var isVertical: Bool { if case .vertical = path { true } else { false } }
    private var isInside: Bool { if case .inside = path { true } else { false } }

    private struct Push: ViewModifier {
        let path: Path, away: Double, lift: Double
        func body(content: Content) -> some View {
            switch path {
            case .vertical(let h):
                let y = away * h, depth = 1500 / (1500 + abs(y) * 0.25)
                content.scaleEffect((1 - 0.13 * lift) * depth)
                    .rotation3DEffect(.degrees(max(-1, min(1, -y / h)) * 52), axis: (x: 1, y: 0, z: 0), perspective: 0.35)
                    .offset(x: 24 * lift, y: y)
            case .horizontal(let w): content.scaleEffect(1 - 0.06 * lift).offset(x: away * w)
            case .inside(let h): content.offset(y: away * h)
            }
        }
    }

    /// 只在自己的框里露出来；框的投影和停着时一样，不会断。
    private struct Window: ViewModifier {
        let on: Bool, glow: Color
        func body(content: Content) -> some View {
            let shape = RoundedRectangle(cornerRadius: 32, style: .continuous)
            if on {
                content.clipShape(shape)
                    .background { shape.fill(glow).shadow(color: T.shadow(0.6), radius: 24, y: 18).shadow(color: glow.opacity(0.28), radius: 60, y: 10) }
                    .transition(.identity)
            } else { content.transition(.identity) }
        }
    }
}

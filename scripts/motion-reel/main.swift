// 动效录像：把真实页面放进一个藏在桌面底下的窗口，用示例数据驱动，边播边画自己的窗口，存成视频。
// 固定图验的是停下来的样子，动起来的样子只能录。不联网、不读账号和本机记录、不抢焦点。
// 用法见 scripts/motion-reel.sh。
import AppKit
import AVFoundation
import SwiftUI

@MainActor final class Reel: ObservableObject {
    enum Page { case blank, music, quota, cost, board, turn }
    /// 换主题时加一，整块重建。
    @Published var look = 0
    /// `turn`：真的翻页舞台，现在翻到哪一页（music / clock / quota / cost / board）。
    @Published var current = "music"
    @Published var todayCost = 54.2
    @Published var page = Page.blank
    @Published var music = MusicVM()
    @Published var quota = Fixtures.quota(.quotaDesign)
    @Published var cost = Fixtures.cost(month: false)
    private var anchor = Date(), base = 0.0
    /// 放慢几倍录，成片再按原速排时间：机器忙的时候也能录满帧。
    static var pace = 1.0

    struct Song { let title, artist, album: String; let art: NSImage?; let palette: AlbumPalette; let backdrop: CoverBackdrop?; let duration: Double; let lyrics: [LyricLine] }
    static let gap = 2.4
    static func lines(_ s: [String]) -> [LyricLine] { s.enumerated().map { LyricLine(time: 40 + Double($0.offset) * gap, text: $0.element) } }

    lazy var first = song("海边的第七个夏天", "林间 Lin Jian", "Slow Tide", Fixtures.cover, 246,
                          ["潮水退去的时候", "我还站在原来的地方", "风把第七个夏天吹得很远", "远到听不见你的回答", "只剩下海和灯塔", "灯塔替我数着日子", "一天亮一次"])
    lazy var second = song("没有地图的森林", "麦田 Field Notes", "Green Hours", Self.forest(), 198,
                           ["把指南针留在车里", "我们从雾最浓的地方进去", "树叶一片一片翻过光", "谁也没有问要走多久", "天黑以前总会听见河", "河会告诉我们方向"])

    lazy var third = song("夜班电车", "白桦 Birch", "Last Train", Self.night(), 221,
                          ["末班车还亮着灯", "窗外的城市往后退", "我数着熟悉的站名", "没有人在这一站下车", "门开了又关上"])

    private func song(_ title: String, _ artist: String, _ album: String, _ art: NSImage?, _ duration: Double, _ lyrics: [String]) -> Song {
        Song(title: title, artist: artist, album: album, art: art, palette: art.flatMap { AlbumPaletteExtractor.extract($0) } ?? Fixtures.palette,
             backdrop: art.flatMap(CoverBackdrop.make), duration: duration, lyrics: Self.lines(lyrics))
    }

    static func forest() -> NSImage? {
        let art = ZStack {
            LinearGradient(colors: [Color(hex: 0xF3E3B4), Color(hex: 0xA9C39A)], startPoint: .top, endPoint: .center)
            Circle().fill(Color(hex: 0xF08A4B)).frame(width: 250).offset(x: 190, y: -210)
            ForEach(0..<4, id: \.self) { i in
                Ellipse().fill([Color(hex: 0x6E9B73), Color(hex: 0x3F7A5C), Color(hex: 0x225946), Color(hex: 0x123A31)][i])
                    .frame(width: 1300, height: 900).offset(x: [-260, 300, -180, 220][i], y: 330 + CGFloat(i) * 120)
            }
            Text("GREEN HOURS").font(.system(size: 46, weight: .semibold, design: .serif)).tracking(12)
                .foregroundStyle(Color(hex: 0x1B3B30)).offset(y: -420)
        }.frame(width: 1024, height: 1024).clipped()
        return ImageRenderer(content: art).nsImage
    }

    static func night() -> NSImage? {
        let art = ZStack {
            LinearGradient(colors: [Color(hex: 0x2A1E5C), Color(hex: 0x7B3F8C), Color(hex: 0xE0709A)], startPoint: .top, endPoint: .bottom)
            Circle().fill(Color(hex: 0xF6E9FF)).frame(width: 170).offset(x: -220, y: -200)
            ForEach(0..<6, id: \.self) { i in Rectangle().fill(Color(hex: 0x160F33)).frame(width: 150, height: 260 + CGFloat(i * 67 % 190)).offset(x: CGFloat(i) * 175 - 437, y: 360) }
        }.frame(width: 1024, height: 1024).clipped()
        return ImageRenderer(content: art).nsImage
    }

    func show(_ s: Song, at t: Double) {
        music.phase = .track; music.playing = true
        music.sourceName = L("网易云音乐", "NetEase Cloud Music")
        music.title = s.title; music.artist = s.artist; music.album = s.album; music.duration = s.duration
        music.artwork = s.art; music.palette = s.palette; music.backdrop = s.backdrop; music.lyrics = s.lyrics
        music.identity = TrackIdentity(source: "reel", key: s.title)
        seek(t)
    }
    /// 真换歌时三样东西是先后到的：歌名先到，封面慢一点，歌词最后。
    func change(to s: Song, cover: Double = 0.30, lyrics: Double = 0.75) {
        music.phase = .track; music.playing = true; music.coverPending = true
        music.title = s.title; music.artist = s.artist; music.album = s.album; music.duration = s.duration
        music.identity = TrackIdentity(source: "reel", key: s.title)
        music.lyrics = []; music.lyricsPending = true
        seek(38.6)
        let id = music.identity
        after(cover) { guard self.music.identity == id else { return }; self.music.coverPending = false; self.music.artwork = s.art; self.music.palette = s.palette; self.music.backdrop = s.backdrop }
        after(lyrics) { guard self.music.identity == id else { return }; self.music.lyrics = s.lyrics; self.music.lyricsPending = false; self.tick() }
    }
    /// 停止播放，回到整屏时钟。
    func stop() { music = MusicVM(); music.now = Fixtures.clock(.clockDusk) }
    func setPlaying(_ on: Bool) { tick(); music.playing = on; base = music.elapsed; anchor = Date() }
    private func seek(_ t: Double) { base = t; anchor = Date(); tick() }
    func tick() {
        guard music.phase == .track else { return }
        if music.playing { music.elapsed = base + Date().timeIntervalSince(anchor) / Self.pace }
        let line = LyricClock.index(in: music.lyrics, elapsed: music.elapsed)
        if line != music.currentLine { music.currentLine = line }
    }
    func after(_ s: Double, _ f: @escaping @MainActor () -> Void) {
        DispatchQueue.main.asyncAfter(deadline: .now() + s * Self.pace) { MainActor.assumeIsolated(f) }
    }
}

struct ReelView: View {
    @ObservedObject var reel: Reel
    let size: CGSize
    let level: MotionLevel
    var body: some View {
        ZStack {
            switch reel.page {
            case .blank: Color.black
            case .music: let _ = (T.palette = Reel.palette.forMusic); MusicStill(vm: reel.music, size: size)
            case .quota: let _ = (T.palette = Reel.palette); QuotaPage(vm: reel.quota, onSelectPage: { _ in }, todayCost: 54.2)
            case .cost: let _ = (T.palette = Reel.palette); CostPage(vm: reel.cost, style: Fixtures.costStyle, onSelectPage: { _ in })
            case .board: let _ = (T.palette = Reel.palette.forMusic); board
            case .turn: let _ = (T.palette = Reel.palette.onScreen); TurnStill(music: reel.music, quota: reel.quota, cost: reel.cost, today: reel.todayCost, current: reel.current, size: size).id(reel.look)
            }
        }
        .frame(width: size.width, height: size.height)
        .environment(\.motion, level)
        .environment(\.chromeVisible, false)
    }

    /// 「一屏混搭」：同一套积木，画布按 `size` 的比例选。
    private var board: some View {
        let canvas = BoardCanvas(screen: size), layout = BoardLayout.official(.allInOne, profile: canvas.profile)
        return GridBoardView(page: layout.pages[0], engine: MagneticGridEngine(grid: layout.grid, canvas: canvas.size),
                             data: BoardRenderData(now: Fixtures.now, music: reel.music, quota: { config in
            var vm = reel.quota
            if let ids = config?.quotaIDs(global: vm.cards.map(\.id)) { vm.cards = ids.compactMap { id in vm.cards.first { $0.id == id } } }
            return vm
        }, cost: { _ in reel.cost }, todayCost: 54.2))
            .frame(width: canvas.size.width, height: canvas.size.height)
            .scaleEffect(min(size.width / canvas.size.width, size.height / canvas.size.height))
    }
}
extension Reel { static var palette = T.palette }

/// 每隔 1/60 秒把窗口的图层画一张，按真实时间写进 ProRes 中间片（脚本再转成 mp4）。
/// 不走系统截图：不要「屏幕录制」权限，锁屏、显示器睡着时也能录。
@MainActor final class Recorder {
    private let writer: AVAssetWriter, input: AVAssetWriterInput, adaptor: AVAssetWriterInputPixelBufferAdaptor
    private let size: CGSize, layer: CALayer
    private var start: Date?, frames = 0, timer: Timer?

    init(to path: String, layer: CALayer, size: CGSize) throws {
        try? FileManager.default.removeItem(atPath: path)
        self.layer = layer; self.size = size
        writer = try AVAssetWriter(outputURL: URL(fileURLWithPath: path), fileType: .mov)
        input = AVAssetWriterInput(mediaType: .video, outputSettings: [
            AVVideoCodecKey: AVVideoCodecType.proRes422, AVVideoWidthKey: Int(size.width), AVVideoHeightKey: Int(size.height)])
        input.expectsMediaDataInRealTime = true
        adaptor = AVAssetWriterInputPixelBufferAdaptor(assetWriterInput: input, sourcePixelBufferAttributes: [
            kCVPixelBufferPixelFormatTypeKey as String: kCVPixelFormatType_32BGRA,
            kCVPixelBufferWidthKey as String: Int(size.width), kCVPixelBufferHeightKey as String: Int(size.height)])
        writer.add(input)
    }

    /// 设了就抓这个窗口（只读自己的窗口，不要录屏权限）；没设就直接画图层，锁屏时也能录。
    var window: NSWindow?
    private typealias Grab = @convention(c) (CGRect, UInt32, UInt32, UInt32) -> Unmanaged<CGImage>?
    private static let grab: Grab? = dlsym(UnsafeMutableRawPointer(bitPattern: -2), "CGWindowListCreateImage").map { unsafeBitCast($0, to: Grab.self) }

    func run() {
        writer.startWriting(); writer.startSession(atSourceTime: .zero)
        start = Date()
        let timer = Timer(timeInterval: 1 / 60, repeats: true) { [weak self] _ in MainActor.assumeIsolated { self?.shoot() } }
        RunLoop.main.add(timer, forMode: .common)
        self.timer = timer
    }

    private func shoot() {
        guard let start, let pool = adaptor.pixelBufferPool, input.isReadyForMoreMediaData else { return }
        var made: CVPixelBuffer?
        CVPixelBufferPoolCreatePixelBuffer(nil, pool, &made)
        guard let buffer = made else { return }
        let at = Date().timeIntervalSince(start) / Reel.pace
        CVPixelBufferLockBaseAddress(buffer, [])
        if let ctx = CGContext(data: CVPixelBufferGetBaseAddress(buffer), width: Int(size.width), height: Int(size.height), bitsPerComponent: 8,
                               bytesPerRow: CVPixelBufferGetBytesPerRow(buffer), space: CGColorSpace(name: CGColorSpace.sRGB)!,
                               bitmapInfo: CGImageAlphaInfo.premultipliedFirst.rawValue | CGBitmapInfo.byteOrder32Little.rawValue) {
            if let window, let image = Self.grab?(.null, 8, UInt32(window.windowNumber), 1)?.takeRetainedValue() {
                // 抓自己窗口合成好的样子（8 = 只要这个窗口，1 = 不带窗口阴影）；封面翻动是三维变换，图层直接画画不出来。
                ctx.draw(image, in: CGRect(origin: .zero, size: size))
            } else {
                // 图层是从上往下排的，画布是从下往上。
                ctx.translateBy(x: 0, y: size.height); ctx.scaleBy(x: 1, y: -1)
                (layer.presentation() ?? layer).render(in: ctx)
            }
        }
        CVPixelBufferUnlockBaseAddress(buffer, [])
        if adaptor.append(buffer, withPresentationTime: CMTime(seconds: at, preferredTimescale: 6000)) { frames += 1 }
    }

    func finish() async {
        timer?.invalidate(); input.markAsFinished()
        await writer.finishWriting()
        print("抓到 \(frames) 帧，平均 \(Int(Double(frames) / Date().timeIntervalSince(start ?? Date()) * Reel.pace)) 帧 / 秒")
    }
}

func reelsTurn(_ s: String) -> Bool { ["turn", "use", "reset", "reset-flip", "period", "period-back", "period-flip", "spend", "board-turn", "gaps"].contains(s) || s.hasPrefix("go:") }

@MainActor func run() {
    let env = ProcessInfo.processInfo.environment
    let scene = env["REEL"] ?? "music", out = env["REEL_OUT"] ?? "/tmp/reel.mov"
    if let t = env["REVERIE_THEME"].flatMap(Backdrop.init(rawValue:)) { T.palette = t.resolved(systemIsDark: true); Reel.palette = T.palette }
    if let l = env["REVERIE_LANG"].flatMap(Lang.init(rawValue:)) { Lang.current = l }
    CostParse.timeZone = CostParse.tokyo; TimeText.timeZone = TimeText.tokyo
    if env["REEL_FRAMES"] == "measure" { measure(); return }
    if let kind = env["REEL_FRAMES"], kind.hasPrefix("turn") { turnSheet(kind, to: out); return }
    if let kind = env["REEL_FRAMES"] { contactSheet(kind, to: out); return }
    Reel.pace = env["REEL_PACE"].flatMap(Double.init) ?? 4; Motion.pace = Reel.pace
    let app = NSApplication.shared
    app.setActivationPolicy(.prohibited)
    let reel = Reel(), size = BoardCanvas.snapshotSize(env["REEL_SIZE"])
    let level: MotionLevel = env["REEL_MOTION"] == "gentle" ? .gentle : .full
    let host = NSHostingView(rootView: ReelView(reel: reel, size: size, level: level))
    let frame = NSRect(origin: .zero, size: size)
    let window = NSWindow(contentRect: frame, styleMask: .borderless, backing: .buffered, defer: false)
    window.contentView = host
    window.level = NSWindow.Level(rawValue: Int(CGWindowLevelForKey(.desktopWindow)) - 1)     // 在壁纸下面，看不见
    window.ignoresMouseEvents = true
    window.collectionBehavior = [.canJoinAllSpaces, .stationary, .ignoresCycle]
    window.orderFrontRegardless()
    let recorder = try! Recorder(to: out, layer: host.layer!, size: size)
    if scene == "flow" || reelsTurn(scene), env["REEL_LAYER"] == nil { recorder.window = window }
    let clock = Timer.scheduledTimer(withTimeInterval: 0.05, repeats: true) { _ in MainActor.assumeIsolated { reel.tick() } }

    var length = 6.0
    switch scene {
    case "music":
        length = ProcessInfo.processInfo.environment["REEL_SECONDS"].flatMap(Double.init) ?? 17
        reel.show(reel.first, at: 38.5); reel.page = .music
        _ = reel.second
        reel.after(7.0) { reel.change(to: reel.second) }
        reel.after(13.4) { reel.setPlaying(false) }
        reel.after(14.8) { reel.setPlaying(true) }
    case "flow":       // 真窗口里走一遍：开始、换歌、封面迟到、上一首、连跳、停到一半又开始、停
        length = 19
        _ = reel.second; _ = reel.third
        reel.stop(); reel.page = .music
        reel.after(0.8) { reel.change(to: reel.first) }
        reel.after(4.0) { reel.change(to: reel.second) }
        reel.after(7.0) { reel.change(to: reel.third, cover: 1.6, lyrics: 2.0) }
        reel.after(10.5) { reel.change(to: reel.second, cover: 0.1, lyrics: 0.2) }
        reel.after(12.5) { reel.change(to: reel.first, cover: 0.1) }
        reel.after(12.9) { reel.change(to: reel.third, cover: 0.1) }
        reel.after(15.2) { reel.stop() }
        reel.after(15.6) { reel.change(to: reel.third, cover: 0.05, lyrics: 0.1) }
        reel.after(17.2) { reel.stop() }
    case "quota":
        length = 6.5
        reel.after(1.0) { reel.page = .quota }
        reel.after(4.0) { reel.quota = Reel.used(reel.quota) }
    case "board":
        length = 10
        reel.show(reel.first, at: 40.5)
        _ = reel.second
        reel.after(0.8) { reel.page = .board }
        reel.after(5.5) { reel.change(to: reel.second) }
    case "cost":
        length = 8
        reel.after(1.0) { reel.page = .cost }
        reel.after(3.6) { reel.cost = Fixtures.cost(month: true) }
        reel.after(6.0) { reel.cost = Fixtures.cost(month: false) }
    case "turn":       // 真翻页舞台走一遍：音乐→额度→消费→音乐、打断、停播后的整屏时钟，再用额度、重置、换周期、花钱
        length = 30
        reel.show(reel.first, at: 40.5); reel.page = .turn
        for (t, id) in [(1.0, "quota"), (3.0, "cost"), (5.0, "music"), (7.0, "cost"), (9.0, "quota"), (9.35, "music"), (9.7, "quota"), (23.0, "music")] { reel.after(t) { reel.current = id } }
        reel.after(11.5) { reel.quota = Reel.used(reel.quota) }
        reel.after(13.0) { reel.quota = Reel.reset(reel.quota) }
        reel.after(15.0) { reel.current = "cost" }
        reel.after(17.0) { reel.cost = Fixtures.cost(month: true) }
        reel.after(19.0) { reel.cost = Fixtures.cost(month: false) }
        reel.after(21.0) { reel.cost = Reel.spent(reel.cost); reel.todayCost += 10.9 }
        reel.after(25.0) { reel.stop() }
        reel.after(27.0) { reel.current = "quota" }
    case let go where go.hasPrefix("go:"):   // go:甲:乙[:丙…]：真翻页舞台，每隔 REEL_GAP 秒按下一页，像连按键盘
        let ids = go.split(separator: ":").dropFirst().map(String.init)
        length = 2.6 + turnGap * Double(ids.count - 2)
        if ids.contains("clock") { reel.stop() } else { reel.show(reel.first, at: 40.5) }
        reel.current = TurnStill.id(ids[0]); reel.page = .turn
        for (i, id) in ids.enumerated().dropFirst() { reel.after(0.8 + turnGap * Double(i - 1)) { reel.current = TurnStill.id(id) } }
    case "gaps":       // 奶黄、淡粉翻页，混搭页互翻，键盘按一下和连按，一条走完
        length = 33
        reel.show(reel.first, at: 40.5); reel.page = .turn
        func theme(_ t: Double, _ p: Palette) { reel.after(t) { Reel.palette = p; reel.current = "music"; reel.look += 1 } }
        Reel.palette = .butter
        var t = 1.0
        func go(_ ids: [String], gap: Double = 2) { for id in ids { reel.after(t) { reel.current = id }; t += gap } }
        go(["quota", "music"])
        reel.after(t) { reel.stop() }; t += 1.8
        go(["quota"])
        theme(t, .pink); reel.after(t) { reel.show(reel.first, at: 40.5) }; t += 1
        go(["cost", "music"])
        theme(t, .night); t += 1
        go(["board", "board2", "board"]); go(["board2", "board"], gap: 0.35); t += 1.6
        go(["desk", "desk2"])
        t += 0.4; go(["music"])
        go(["quota", "cost", "board", "board2", "desk"], gap: 0.16)
    case "use", "reset", "reset-flip", "period", "period-back", "period-flip", "spend", "board-turn":
        length = 2.6
        reel.show(reel.first, at: 40.5); reel.page = .turn
        reel.current = ["use", "reset", "reset-flip"].contains(scene) ? "quota" : scene == "board-turn" ? "music" : "cost"
        if scene == "period-back" { reel.cost = Fixtures.cost(month: true) }
        reel.after(0.8) {
            switch scene {
            case "use": reel.quota = Reel.used(reel.quota)
            case "reset", "reset-flip": reel.quota = Reel.reset(reel.quota)
            case "period", "period-flip": reel.cost = Fixtures.cost(month: true)
            case "period-back": reel.cost = Fixtures.cost(month: false)
            case "spend": reel.cost = Reel.spent(reel.cost); reel.todayCost += 10.9
            default: reel.current = "board"
            }
        }
        if scene == "period-flip" { reel.after(1.15) { reel.cost = Fixtures.cost(month: false) } }
        if scene == "reset-flip" { reel.after(1.15) { reel.quota = Reel.used(reel.quota) } }
    default: print("REEL=music|flow|quota|cost|board|turn|use|reset|reset-flip|period|period-back|period-flip|spend|board-turn|gaps|go:<页>:<页>…"); exit(2)
    }
    reel.after(0.3) { recorder.run() }
    reel.after(length) { Task { await recorder.finish(); exit(0) } }
    withExtendedLifetime((clock, window)) { app.run() }
}

// MARK: - 逐帧出图

/// 不等真实时间：按弹簧算出每一刻走到哪，离屏把那一帧画出来，拼成一张联系表（宽不超过 1600）。
/// REEL_FRAMES=start|stop|start-flip|stop-flip|song|song-back|song-flip|song-skip|title-first，REEL_SIZE 换比例，REEL_STEP 每帧隔多少秒。
@MainActor func contactSheet(_ kind: String, to path: String) {
    let env = ProcessInfo.processInfo.environment
    let size = BoardCanvas.snapshotSize(env["REEL_SIZE"]), step = env["REEL_STEP"].flatMap(Double.init) ?? 0.08
    let reel = Reel()
    reel.show(reel.first, at: 38.5); let a = reel.music
    reel.show(reel.second, at: 0); let b = reel.music
    reel.show(reel.third, at: 0); let c = reel.music
    let spring = Spring(duration: Motion.bigSeconds, bounce: 0)
    /// 目标在这些时刻改变；带着速度接着走，和 SwiftUI 的弹簧一样。
    func run(from: Double, _ goals: [(at: Double, to: Double)], seconds: Double) -> [Double] {
        var x = from, v = 0.0, out: [Double] = [], t = 0.0, target = from
        let dt = 1.0 / 240
        while t <= seconds {
            for g in goals where abs(g.at - t) < dt / 2 { target = g.to }
            if out.count < Int(t / step + 1e-6) + 1 { out.append(x) }
            spring.update(value: &x, velocity: &v, target: target, deltaTime: dt)
            t += dt
        }
        return out
    }
    let idle = Fixtures.music(.clockDusk)
    var frames: [(MusicVM, FlowProbe)] = []
    func scene(_ values: [Double]) { frames = values.map { p in
        var vm = a; vm.now = idle.now
        let p = SongFlow.settled(p)
        if p == 0 { vm.phase = .idle }
        return (vm, FlowProbe(scene: p))
    } }
    func songs(_ values: [Double], _ list: [Int: MusicVM], dir: Double = 1) { frames = values.map { p in
        let i = dir > 0 ? Int(p.rounded(.down)) : Int(p.rounded(.up)), q = abs(p - Double(i)), n = i + Int(dir)
        guard q > 0.0015, let to = list[n], let from = list[i] else { return (list[i]!, FlowProbe()) }
        if q > 0.9985 { return (to, FlowProbe()) }
        return (to, FlowProbe(from: from, q: q, dir: dir))
    } }
    switch kind {
    case "start": scene(run(from: 0, [(0, 1)], seconds: 1.3))
    case "stop": scene(run(from: 1, [(0, 0)], seconds: 1.3))
    case "start-flip": scene(run(from: 0, [(0, 1), (0.4, 0)], seconds: 1.6))
    case "stop-flip": scene(run(from: 1, [(0, 0), (0.4, 1)], seconds: 1.6))
    case "song": songs(run(from: 0, [(0, 1)], seconds: 1.3), [0: a, 1: b])
    case "song-back": songs(run(from: 0, [(0, -1)], seconds: 1.3), [0: b, -1: a], dir: -1)
    case "song-flip": songs(run(from: 0, [(0, 1), (0.4, 0)], seconds: 1.6), [0: a, 1: b])
    case "song-skip": songs(run(from: 0, [(0, 1), (0.35, 2)], seconds: 1.8), [0: a, 1: b, 2: c])
    case "title-first":        // 封面迟到：歌名先换，封面后走
        var early = b; early.artwork = a.artwork; early.palette = a.palette; early.backdrop = a.backdrop
        songs(run(from: 0, [(0, 1), (0.9, 2)], seconds: 2.0), [0: a, 1: early, 2: b])
    default: print("REEL_FRAMES 不认识：\(kind)"); exit(2)
    }
    T.palette = Reel.palette.forMusic
    sheet(kind, frames.map { vm, probe in AnyView(MusicStill(vm: vm, size: size).environment(\.flowProbe, probe).environment(\.chromeVisible, false)) }, size: size, step: step, to: path)
}

/// 一组画面拼成一张联系表。
@MainActor func sheet(_ kind: String, _ frames: [AnyView], size: CGSize, step: Double, to path: String) {
    let wide = size.width / size.height > 2, columns = wide ? 2 : size.width > size.height ? 4 : 6
    let cellW = (1600 - CGFloat(columns - 1) * 6) / CGFloat(columns), k = cellW / size.width
    let cellH = (size.height * k).rounded(), rows = (frames.count + columns - 1) / columns
    let head = 40
    let sheet = CGContext(data: nil, width: 1600, height: rows * Int(cellH + 6) + head, bitsPerComponent: 8, bytesPerRow: 0,
                          space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
    sheet.interpolationQuality = .high
    let single = ProcessInfo.processInfo.environment["REEL_SINGLE"].flatMap(Int.init)
    for (i, frame) in frames.enumerated() {
        if let single, single != i { continue }
        let r = ImageRenderer(content: frame)
        r.scale = 1
        guard let image = r.cgImage else { print("没画出第 \(i) 帧"); exit(1) }
        if single != nil { save(image, path); return }
        sheet.draw(image, in: CGRect(x: CGFloat(i % columns) * (cellW + 6), y: CGFloat(rows - 1 - i / columns) * (cellH + 6) + 6, width: cellW, height: cellH))
    }
    let title = ImageRenderer(content: Text(verbatim: "\(kind)   \(Int(size.width))×\(Int(size.height))   每帧隔 \(String(format: "%.3f", step)) 秒，从左到右、从上到下；第一帧是触发那一刻")
        .font(.system(size: 20, weight: .medium)).foregroundStyle(.white).frame(width: 1580, height: CGFloat(head), alignment: .leading))
    if let image = title.cgImage { sheet.draw(image, in: CGRect(x: 10, y: rows * Int(cellH + 6), width: 1580, height: head)) }
    save(sheet.makeImage()!, path)
    print("\(kind)：\(frames.count) 帧")
}

/// 翻页逐帧。kind = turn:起点:终点[:接着去哪…]，页名 music clock quota cost board board2 desk desk2；每隔 REEL_GAP（0.32）秒按下一页。
@MainActor func turnSheet(_ kind: String, to path: String) {
    let env = ProcessInfo.processInfo.environment
    let size = BoardCanvas.snapshotSize(env["REEL_SIZE"]), step = env["REEL_STEP"].flatMap(Double.init) ?? 0.08
    let names = kind.split(separator: ":").dropFirst().map(String.init)
    if kind.hasPrefix("turn-measure") { turnMeasure(size, names); return }
    let made = turnFrames(names, size: size, step: step, seconds: 1.3 + turnGap * Double(max(0, names.count - 2)))
    sheet(names.joined(separator: " → "), made.map { AnyView($0) }, size: size, step: step, to: path)
}
@MainActor func turnFrames(_ names: [String], size: CGSize, step: Double, seconds: Double) -> [TurnStill] {
    turnWeights(names, step: step, seconds: seconds).map { turnStill($0, names, size) }
}
@MainActor func turnStill(_ w: PageWeights, _ names: [String], _ size: CGSize) -> TurnStill {
    let reel = Reel()
    reel.show(reel.first, at: 42.5); reel.tick()
    var music = reel.music
    music.now = Fixtures.now
    if names.contains("clock") { music = Fixtures.music(.clockDusk); music.now = Fixtures.now }
    T.palette = Reel.palette.onScreen
    return TurnStill(music: music, quota: reel.quota, cost: reel.cost, today: 54.2, current: TurnStill.id(names.last!), size: size, probe: w)
}
/// 一页接一页按下去，隔多久按一下。
let turnGap = ProcessInfo.processInfo.environment["REEL_GAP"].flatMap(Double.init) ?? 0.32
func turnWeights(_ names: [String], step: Double, seconds: Double) -> [PageWeights] {
    let spring = Spring(duration: Motion.bigSeconds, bounce: 0), ids = names.map(TurnStill.id)
    var x = PageWeights.only(ids[0]), v = PageWeights.zero, out: [PageWeights] = [], t = 0.0, target = PageWeights.only(ids[1])
    let dt = 1.0 / 240
    while t <= seconds {
        for (i, id) in ids.enumerated().dropFirst(2) where abs(t - turnGap * Double(i - 1)) < dt / 2 { target = .only(id) }
        if out.count < Int(t / step + 1e-6) + 1 { out.append(x) }
        spring.update(value: &x, velocity: &v, target: target, deltaTime: dt)
        t += dt
    }
    return out
}
@MainActor private func save(_ v: TurnStill, _ path: String) {
    let r = ImageRenderer(content: v); r.scale = 1
    guard let image = r.cgImage, let to = CGImageDestinationCreateWithURL(URL(fileURLWithPath: path) as CFURL, "public.png" as CFString, 1, nil) else { return }
    CGImageDestinationAddImage(to, image, nil); CGImageDestinationFinalize(to)
}
/// 翻页量两件事：从触发到最后一个像素变化多久；一路上走着的字、圆环、封面，离别的字、圆环、封面最近多远。
/// `only`：只量这一对（turn-measure:board:board2）；混搭页还看两页的字有没有同时露在一处。
@MainActor func turnMeasure(_ size: CGSize, _ only: [String]) {
    let w = Int(size.width), h = Int(size.height)
    func pixels(_ v: TurnStill) -> [UInt8] {
        let r = ImageRenderer(content: v); r.scale = 1
        var px = [UInt8](repeating: 0, count: w * h * 4)
        px.withUnsafeMutableBytes { b in
            CGContext(data: b.baseAddress, width: w, height: h, bitsPerComponent: 8, bytesPerRow: w * 4, space: CGColorSpace(name: CGColorSpace.sRGB)!,
                      bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!.draw(r.cgImage!, in: CGRect(origin: .zero, size: size))
        }
        return px
    }
    let official = [["music", "quota"], ["quota", "music"], ["music", "cost"], ["cost", "music"], ["quota", "cost"], ["cost", "quota"], ["clock", "quota"], ["quota", "clock"], ["clock", "cost"], ["cost", "clock"]]
    for names in only.isEmpty ? official : [only] {
        let loose = names.contains(where: TurnStill.custom.contains)
        let all = turnWeights(names, step: 1.0 / 60, seconds: 1.4), end = pixels(turnStill(all.last!, names, size))
        var last = 0, seen = 0, jump = 0
        for i in stride(from: all.count - 1, through: 0, by: -1) {
            let now = pixels(turnStill(all[i], names, size))
            var most = 0, far = 0
            for k in 0..<now.count { let d = abs(Int(now[k]) - Int(end[k])); most = max(most, d); if d > 40 { far += 1 } }
            if last == 0, most > 3 {
                last = i + 1; jump = far / 3
                if let dir = ProcessInfo.processInfo.environment["REEL_LAND"] { for (n, w) in [("a", all[i]), ("b", all.last!)] { save(turnStill(w, names, size), "\(dir)/land-\(names.joined(separator: "-"))-\(Int(size.width))-\(n).png") } }
            }
            if seen == 0, most > 40 { seen = i + 1 }
            if seen > 0 { break }
        }
        // 每一对东西各记最近的一次；同一段字报了两遍的（盒子重合）不算。
        var gaps: [String: (d: CGFloat, at: Double)] = [:], rest: [String: CGFloat] = [:]
        var home = CGRect.null, homes: [CGRect] = []
        PageAudit.on = true
        func tag(_ t: PageAudit.Item) -> String { if case .cover = t.kind { return "cover" }; return t.name.isEmpty || loose && t.name == "song" ? "字 \(Int(t.home.minX)),\(Int(t.home.maxY)) 宽\(Int(t.home.width))" : t.name }
        for i in (loose ? [1, 99] + Array(2..<99) : names[1] == "music" ? Array((1..<100).reversed()) : Array(1..<100)) {
            PageAudit.items = []
            let a = Double(i) / 100
            _ = ImageRenderer(content: turnStill(PageWeights(w: [TurnStill.id(names[0]): 1 - a, TurnStill.id(names[1]): a]), names, size)).cgImage
            // 音乐页的小时间由路上那层画，原处那份是藏着的。
            let start = PageAudit.items.first { $0.name == "clock" }.map(\.box) ?? .null
            if i == (names[0] == "music" ? 1 : 99) || home.isNull { home = start }
            homes += PageAudit.items.filter { ($0.name == "clock" || $0.name == "date") && (i == 1 || i == 99) }.map(\.home)
            let items = PageAudit.items.filter { t in
                // 缩放后的同一个框可能差几个浮点尾数；这里只去掉隐藏的原时钟，不改变间距判定。
                let originalClock = abs(t.box.width - home.width) < 0.001 && abs(t.box.minX - home.minX) < 2
                let sharedClock = loose && homes.contains { abs($0.minX - t.home.minX) < 2 && abs($0.width - t.home.width) < 2 }
                return t.name != "song" || !(originalClock || sharedClock)
            }
            for (x, item) in items.enumerated() where !isShape(item.kind) { for (y, other) in items.enumerated() where x != y && (!loose || isShape(other.kind) || x < y) {
                if !isShape(other.kind) { if case .moving = item.kind {} else if !loose { continue }; if !loose, case .moving = other.kind, y < x { continue }; if abs(item.box.midX - other.box.midX) < 3, abs(item.box.maxY - other.box.maxY) < 3 { continue } }
                if loose, abs(item.home.minX - other.home.minX) < 1, abs(item.home.maxY - other.home.maxY) < 1 { continue }     // 同一段字报了两遍
                let d = distance(item.box, other)
                let label = "\(tag(item)) / \(tag(other))"
                if i == 1 || i == 99 { rest[label] = min(d, rest[label] ?? .infinity) }
                if d < gaps[label]?.d ?? .infinity { gaps[label] = (d, a) }
            } }
        }
        // 停着时本来就这么近的（同一个圆环里的数字）不算路上的事。
        let near = gaps.filter { $0.value.d < (rest[$0.key] ?? .infinity) - 1.5 }.sorted { $0.value.d < $1.value.d }.prefix(7).map { "\(Int($0.value.d)) @\($0.value.at) \($0.key)" }
        PageAudit.on = false
        print("\(w)×\(h) \(names.joined(separator: "→"))：停住 \(String(format: "%.2f", Double(last) / 60)) 秒（看得出的到 \(String(format: "%.2f", Double(seen) / 60)) 秒，落定那一下差 \(jump) 像素）；最近：\n    \(near.joined(separator: "\n    "))")
    }
}
private func isShape(_ k: PageAudit.Kind) -> Bool { switch k { case .ring, .cover: true; default: false } }
/// 字框到另一样东西的距离；压上了是负数。圆环里面的空心不算。
private func distance(_ a: CGRect, _ o: PageAudit.Item) -> CGFloat {
    if case .ring(let line) = o.kind {
        let c = CGPoint(x: o.box.midX, y: o.box.midY), r = o.box.width / 2
        let near = hypot(max(0, a.minX - c.x, c.x - a.maxX), max(0, a.minY - c.y, c.y - a.maxY)), far = hypot(max(abs(a.minX - c.x), abs(a.maxX - c.x)), max(abs(a.minY - c.y), abs(a.maxY - c.y)))
        return max(near - r - line / 2, r - line / 2 - far)
    }
    let b: CGRect = { if case .cover = o.kind { return o.box.insetBy(dx: 0, dy: 0) } else { return o.box } }()
    let dx = max(a.minX - b.maxX, b.minX - a.maxX), dy = max(a.minY - b.maxY, b.minY - a.maxY)
    return dx > 0 && dy > 0 ? hypot(dx, dy) : max(dx, dy)
}
/// 三个官方页加一页混搭，放进真的翻页舞台。
struct TurnStill: View {
    let music: MusicVM, quota: QuotaVM, cost: CostVM, today: Double, current: String, size: CGSize
    var probe: PageWeights? = nil
    static func id(_ s: String) -> String { s == "clock" ? "music" : s }
    static let custom = ["board", "board2", "desk", "desk2"]
    /// 自由版式：`board2` 和 `board` 有同样的内容但摆法不同；`desk`、`desk2` 一样的都没有。
    static func boards(_ grid: MagneticGrid) -> [BoardPage] {
        func put(_ kind: WidgetKind, _ x: Double, _ y: Double, _ w: Double, _ h: Double, _ provider: QuotaProvider? = nil) -> BoardWidget {
            func at(_ v: Double, _ n: Int) -> Int { Int((v * Double(n)).rounded()) }
            var config = WidgetConfig(); config.provider = provider ?? .claude
            let c = at(x, grid.columns), r = at(y, grid.rows)
            return BoardWidget(id: "\(kind.rawValue)-\(x)-\(y)", kind: kind, surface: kind.isMusic || kind == .clock || kind == .statusOverview ? .transparent : .card,
                               slot: GridSlot(col: c, row: r, colSpan: max(1, at(x + w, grid.columns) - c), rowSpan: max(1, at(y + h, grid.rows) - r)), config: config)
        }
        let wide = grid.rows == 2, a = wide ? 5.0 / 17 : 1.0 / 3, b = wide ? 9.0 / 17 : 2.0 / 3
        return [BoardPage(id: "board2", widgets: [put(.quotaProvider, 0, 0, a, wide ? 1 : 0.5, .codex), put(.quotaProvider, 0, wide ? 1 : 0.5, a, 0.5, .claude)].filter { $0.slot.row < grid.rows }
                            + [put(.musicCover, a, 0, b - a, wide ? 1 : 0.5), put(.musicControls, b, 0, 1 - b, 0.5), put(.musicLyrics, b, 0.5, 1 - b, wide ? 0.5 : 0.25)]
                            + (wide ? [] : [put(.costOverview, a, 0.5, b - a, 0.5), put(.clock, b, 0.75, 1 - b, 0.25)])),
                BoardPage(id: "desk", widgets: [put(.systemStatus, 0, 0, wide ? 0.35 : 0.5, wide ? 1 : 0.5), put(.weather, wide ? 0.35 : 0.5, 0, wide ? 0.3 : 0.5, wide ? 1 : 0.5), put(.focusTimer, wide ? 0.65 : 0, wide ? 0 : 0.5, wide ? 0.35 : 1, wide ? 1 : 0.5)]),
                BoardPage(id: "desk2", widgets: [put(.monthCalendar, 0, 0, wide ? 0.4 : 0.5, 1), put(.resetCountdown, wide ? 0.4 : 0.5, 0, wide ? 0.3 : 0.5, wide ? 1 : 0.5), put(.costDetail, wide ? 0.7 : 0.5, wide ? 0 : 0.5, wide ? 0.3 : 0.5, wide ? 1 : 0.5)])]
    }

    var body: some View {
        let canvas = BoardCanvas(screen: size), layout = BoardLayout.official(.auto, profile: canvas.profile), mixed = BoardLayout.official(.allInOne, profile: canvas.profile).pages[0]
        var pages = layout.pages
        for i in pages.indices { pages[i].id = pages[i].role.rawValue }
        var board = mixed; board.id = "board"; board.role = .mixed
        let grid = BoardLayout.official(.allInOne, profile: canvas.profile).grid
        let all = pages + [board] + Self.boards(grid)
        return PageFlowStage(pages: all.map(\.face), current: Self.id(current), size: canvas.size) { id in
            let page = all.first { $0.id == id }!
            if canvas.isClassicSize, page.role != .mixed {
                switch page.role {
                case .music: MusicPage(vm: music, actions: MusicActions(), onSelectPage: { _ in }, coverStyle: Fixtures.coverStyle)
                case .quota: QuotaPage(vm: quota, onSelectPage: { _ in }, todayCost: today)
                default: CostPage(vm: cost, style: Fixtures.costStyle, onSelectPage: { _ in })
                }
            } else {
                GridBoardView(page: page, engine: MagneticGridEngine(grid: page.role == .mixed ? grid : layout.grid, canvas: canvas.size),
                              data: BoardRenderData(now: music.now, music: music, quota: { config in
                    var vm = quota
                    if let ids = config?.quotaIDs(global: vm.cards.map(\.id)) { vm.cards = ids.compactMap { id in vm.cards.first { $0.id == id } } }
                    return vm
                }, cost: { _ in cost }, costStyle: Fixtures.costStyle, coverStyle: Fixtures.coverStyle, todayCost: today))
            }
        } back: { id in PageBackdrop(kind: !canvas.isClassicSize || Self.custom.contains(id) ? .board : id == "cost" ? .cost : .quota) }
            .environment(\.pageProbe, probe).environment(\.chromeVisible, false)
            .scaleEffect(min(size.width / canvas.size.width, size.height / canvas.size.height)).frame(width: size.width, height: size.height)
    }
}
private func save(_ image: CGImage, _ path: String) {
    try! NSBitmapImageRep(cgImage: image).representation(using: .png, properties: [:])!.write(to: URL(fileURLWithPath: path))
}

private func dump(_ px: [UInt8], _ w: Int, _ h: Int, _ path: String) {
    var px = px
    px.withUnsafeMutableBytes { b in
        save(CGContext(data: b.baseAddress, width: w, height: h, bitsPerComponent: 8, bytesPerRow: w * 4, space: CGColorSpace(name: CGColorSpace.sRGB)!,
                       bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!.makeImage()!, path)
    }
}

/// 量两件事：从触发到最后一个像素变化用了多久；封面和它那几列里的白字（时钟、日期）最近时隔多远。
@MainActor func measure() {
    let size = BoardCanvas.snapshotSize(ProcessInfo.processInfo.environment["REEL_SIZE"]), w = Int(size.width), h = Int(size.height)
    T.palette = Reel.palette.forMusic
    let reel = Reel()
    reel.show(reel.first, at: 38.5); var song = reel.music
    func shot(_ p: Double, _ vm: MusicVM) -> [UInt8] {
        var vm = vm; let p = SongFlow.settled(p)
        if p == 0 { vm.phase = .idle }
        let r = ImageRenderer(content: MusicStill(vm: vm, size: size).environment(\.flowProbe, FlowProbe(scene: p)).environment(\.chromeVisible, false))
        r.scale = 1
        var px = [UInt8](repeating: 0, count: w * h * 4)
        px.withUnsafeMutableBytes { b in
            CGContext(data: b.baseAddress, width: w, height: h, bitsPerComponent: 8, bytesPerRow: w * 4, space: CGColorSpace(name: CGColorSpace.sRGB)!,
                      bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!.draw(r.cgImage!, in: CGRect(origin: .zero, size: size))
        }
        return px
    }
    song.now = Fixtures.clock(.clockDusk)
    let spring = Spring(duration: Motion.bigSeconds, bounce: 0)
    for (name, from, to) in [("start", 0.0, 1.0), ("stop", 1.0, 0.0)] {
        let end = shot(to, song)
        var last = -1, seen = -1
        for i in stride(from: 102, through: 24, by: -1) {
            let p = from + (to - from) * spring.value(target: 1.0, time: Double(i) / 60)
            let now = shot(p, song), d = zip(now, end).reduce(0) { max($0, abs(Int($1.0) - Int($1.1))) }
            if last < 0, d > 3 { last = i }     // 渐变每次渲染自己就有 1–2 级抖动
            if seen < 0, d > 40 { seen = i }
            if seen >= 0 { break }
        }
        // 落定那一下：弹簧值刚到阈值外的画面，和停稳的画面差多少像素
        let edge = shot(to == 1 ? 0.9918 : 0.0082, song)
        print("\(w)×\(h) \(name)：落定时差得明显的像素 \(zip(edge, end).filter { abs(Int($0) - Int($1)) > 40 }.count / 3)")
        if let dir = ProcessInfo.processInfo.environment["REEL_DUMP"] { dump(edge, w, h, dir + "/\(name)-edge-\(w).png"); dump(end, w, h, dir + "/\(name)-end-\(w).png") }
        print("\(w)×\(h) \(name)：最后一个像素变化在触发后 \(String(format: "%.2f", Double(last + 1) / 60)) 秒（差得明显的到 \(String(format: "%.2f", Double(seen + 1) / 60)) 秒）")
    }
    // 封面涂成纯洋红，白天的天空里只有数字和日期是中性亮色
    song.now = Fixtures.clock(.clockDay); song.backdrop = nil; song.palette = .neutral
    song.artwork = ImageRenderer(content: Color(.sRGB, red: 1, green: 0, blue: 1).frame(width: 1024, height: 1024)).nsImage
    var least = (gap: Int.max, at: 0.0), below = (gap: Int.max, at: 0.0)
    for i in 1..<100 {
        let p = Double(i) / 100, px = shot(p, song)
        var x0 = w, x1 = -1, y0 = h, y1 = -1
        for y in 0..<h { for x in 0..<w { let k = (y * w + x) * 4; if px[k] > 220, px[k + 1] < 40, px[k + 2] > 220 { x0 = min(x0, x); x1 = max(x1, x); y0 = min(y0, y); y1 = max(y1, y) } } }
        if x1 < 0 { continue }
        for y in 0..<h { for x in 0..<w {
            let k = (y * w + x) * 4, a = Int(px[k]), b = Int(px[k + 1]), c = Int(px[k + 2])
            guard min(a, b, c) > 150, max(a, b, c) - min(a, b, c) < 12 else { continue }
            let dx = max(0, x0 - x, x - x1), dy = max(0, y0 - y, y - y1), d = max(dx, dy)
            if d < least.gap { least = (d, p) }
            if dx < 24, y - y1 < below.gap { below = (y - y1, p) }
        } }
    }
    print("\(w)×\(h) 封面和白字最近 \(least.gap) 像素（scene \(least.at)）" + (below.gap == .max ? "；封面正下方没有字" : "；封面正下方的字离它最近 \(below.gap) 像素（scene \(below.at)），负数是压上了"))
}

/// 音乐页在任意比例下的样子：带鱼屏原版页，其他比例官方版式。
struct MusicStill: View {
    let vm: MusicVM, size: CGSize
    var body: some View {
        let canvas = BoardCanvas(screen: size), layout = BoardLayout.official(.auto, profile: canvas.profile)
        if canvas.isClassicSize {
            MusicPage(vm: vm, actions: MusicActions(), onSelectPage: { _ in }, coverStyle: Fixtures.coverStyle)
        } else {
            GridBoardView(page: layout.pages[0], engine: MagneticGridEngine(grid: layout.grid, canvas: canvas.size),
                          data: BoardRenderData(now: vm.now, music: vm, quota: { _ in Fixtures.quota(.quotaDesign) }, cost: { _ in Fixtures.cost(month: false) }))
        }
    }
}

extension Reel {
    /// 又用掉一些额度：每张百分比卡多用 9 个点。
    static func used(_ vm: QuotaVM) -> QuotaVM {
        var vm = vm
        vm.cards = vm.cards.map { card in
            guard case let .percent(used, window, reset) = card.value else { return card }
            return QuotaCard(id: card.id, provider: card.provider, title: card.title, value: .percent(used: min(100, used + 9), windowMinutes: window, resetsAt: reset))
        }
        return vm
    }
    /// Claude 那几项重置：用量归零，下次重置往后挪一周。
    static func reset(_ vm: QuotaVM) -> QuotaVM {
        var vm = vm
        vm.cards = vm.cards.map { card in
            guard card.provider == "Claude", case let .percent(_, window, reset) = card.value else { return card }
            return QuotaCard(id: card.id, provider: card.provider, title: card.title, value: .percent(used: 0, windowMinutes: window, resetsAt: reset.map { $0.addingTimeInterval(4.9 * 86400) }))
        }
        return vm
    }
    /// Claude 又花了 10.9。
    static func spent(_ vm: CostVM) -> CostVM {
        var vm = vm
        guard let i = vm.providers.firstIndex(where: { $0.name == "Claude" }) else { return vm }
        let p = vm.providers[i], m = p.models[0]
        var daily = p.daily; daily[daily.count - 1] += 10.9
        vm.providers[i] = CostVM.Provider(name: p.name, models: [CostVM.Model(id: m.id, name: m.name, usd: m.usd + 10.9, tokens: m.tokens, colors: m.colors)] + p.models.dropFirst(), daily: daily)
        return vm
    }
}
MainActor.assumeIsolated { run() }

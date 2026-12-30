// 动效录像：把真实页面放进一个藏在桌面底下的窗口，用示例数据驱动，边播边画自己的窗口，存成视频。
// 固定图验的是停下来的样子，动起来的样子只能录。不联网、不读账号和本机记录、不抢焦点。
// 用法见 scripts/motion-reel.sh。
import AppKit
import AVFoundation
import SwiftUI

@MainActor final class Reel: ObservableObject {
    enum Page { case blank, music, quota, cost, board }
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

@MainActor func run() {
    let env = ProcessInfo.processInfo.environment
    let scene = env["REEL"] ?? "music", out = env["REEL_OUT"] ?? "/tmp/reel.mov"
    if let t = env["REVERIE_THEME"].flatMap(Backdrop.init(rawValue:)) { T.palette = t.resolved(systemIsDark: true); Reel.palette = T.palette }
    if let l = env["REVERIE_LANG"].flatMap(Lang.init(rawValue:)) { Lang.current = l }
    CostParse.timeZone = CostParse.tokyo; TimeText.timeZone = TimeText.tokyo
    if env["REEL_FRAMES"] == "measure" { measure(); return }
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
    if scene == "flow" { recorder.window = window }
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
    default: print("REEL=music|flow|quota|cost|board"); exit(2)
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
    let wide = size.width / size.height > 2, columns = wide ? 2 : size.width > size.height ? 4 : 6
    let cellW = (1600 - CGFloat(columns - 1) * 6) / CGFloat(columns), k = cellW / size.width
    let cellH = (size.height * k).rounded(), rows = (frames.count + columns - 1) / columns
    let head = 40
    let sheet = CGContext(data: nil, width: 1600, height: rows * Int(cellH + 6) + head, bitsPerComponent: 8, bytesPerRow: 0,
                          space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
    sheet.interpolationQuality = .high
    let single = env["REEL_SINGLE"].flatMap(Int.init)
    for (i, (vm, probe)) in frames.enumerated() {
        if let single, single != i { continue }
        let r = ImageRenderer(content: MusicStill(vm: vm, size: size).environment(\.flowProbe, probe).environment(\.chromeVisible, false))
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
}
MainActor.assumeIsolated { run() }

import SwiftUI
import AppKit
import Darwin

/// 播放数据：读 mediaremote-adapter 的 stream 与定期 get，经 PlaybackReducer 归并；
/// 换歌时查网易云高清封面与歌词。
final class NowPlayingStore: ObservableObject {
    @Published private(set) var state: PlaybackState = .idle
    @Published private(set) var artwork: NSImage?
    @Published private(set) var palette: AlbumPalette = .neutral
    @Published private(set) var backdrop: CoverBackdrop?
    @Published private(set) var lyrics: [LyricLine] = []
    @Published private(set) var lyricsPending = false
    /// 这首歌的封面和配色还没备齐。查不到封面时到期也算齐，用空封面。
    @Published private(set) var coverPending = false
    /// 画面上还是上一首的封面：换歌后先留着，新封面和配色备好再一起换，中间不闪空封面。
    private var hold = CoverHold()
    /// 已经拿到、正在取色的新封面。
    private var incoming: NSImage?
    /// 歌词查不到又没有明确结果时，最多空这么久就换成律动条。
    static let lyricsWait: TimeInterval = 4

    private var reducer: PlaybackReducer
    private let sendControl: (Controls.Command, TrackIdentity) -> Void
    private var identity: TrackIdentity?
    @Published private(set) var albumYear: Int?
    @Published private(set) var trackNo: Int?
    private static let removeLegacyLikesFiles: Void = {
        // 只清旧版留下的三个临时副本，新版不会在这里建库。
        let name = ["reverie", "ne", "store"].joined(separator: "_") + ".sqlite3"
        let folder = URL(fileURLWithPath: NSTemporaryDirectory(), isDirectory: true)
        for suffix in ["", "-wal", "-shm"] {
            try? FileManager.default.removeItem(at: folder.appendingPathComponent(name + suffix))
        }
    }()
    private var process: Process?
    private var streamPipe: Pipe?
    private var stoppingStream = false
    private var streamGeneration: UUID?
    private var lastStreamData = Date.distantPast
    private var timers: [Timer] = []
    private var pollInFlight: UUID?
    private var backdropGeneration = UUID()

    /// liveStream = false 时只轮询 get（快照调试用，不碰别的实例的 stream）。
    convenience init(allowed: [String]) {
        self.init(reducer: PlaybackReducer(allowed: Set(allowed)))
    }

    init(reducer: PlaybackReducer, sendControl: @escaping (Controls.Command, TrackIdentity) -> Void = { command, _ in Controls.send(command) }) {
        self.reducer = reducer
        self.sendControl = sendControl
    }

    func start(liveStream: Bool = true) {
        _ = Self.removeLegacyLikesFiles
        poll(withArtwork: true)
        if liveStream { startProcess() }
        // stream 活跃时跳过兜底轮询；否则每 5 秒 get 一次。
        timers.append(Timer.scheduledTimer(withTimeInterval: 5, repeats: true) { [weak self] _ in
            guard let self, Date().timeIntervalSince(self.lastStreamData) > 10 else { return }
            self.poll(withArtwork: false)
        })
    }

    func stop() {
        timers.forEach { $0.invalidate() }; timers = []
        stoppingStream = true
        streamPipe?.fileHandleForReading.readabilityHandler = nil
        process?.terminationHandler = nil
        if process?.isRunning == true { process?.terminate() }
        process = nil
        streamPipe = nil
        streamGeneration = nil
        pollInFlight = nil
        lastStreamData = .distantPast
    }

    func setAllowed(_ allowed: [String]) {
        apply(reducer.setAllowed(Set(allowed), now: Date().timeIntervalSince1970))
    }

    // MARK: 界面数据

    func vm(now: Date) -> MusicVM {
        var vm = MusicVM()
        vm.now = now
        switch state {
        case .idle:
            vm.phase = .idle
        case .otherApp(let bundleID):
            vm.phase = .otherApp(name: SourceCatalog.displayName(for: bundleID))
        case .track(let t):
            vm.phase = .track
            vm.identity = t.identity
            vm.title = t.title
            vm.artist = t.artist
            vm.album = t.album
            vm.albumYear = albumYear
            vm.trackNo = trackNo
            vm.sourceName = SourceCatalog.displayName(for: t.sourceBundleID)
            vm.sourceDot = t.sourceBundleID == SourceFilterLogic.appleMusicBundleID ? Color(hex: 0xFA2D48)
                : t.sourceBundleID == SourceCatalog.neteaseBundleID ? Color(hex: 0xE83A3A) : Color(hex: 0x8E8E93)
            vm.elapsed = t.currentElapsed(now: now.timeIntervalSince1970)
            vm.duration = t.duration
            vm.playing = t.playing
            vm.artwork = artwork
            vm.coverPending = coverPending
            vm.palette = palette
            vm.backdrop = backdrop
            vm.lyrics = lyrics
            vm.lyricsPending = lyricsPending
            vm.currentLine = LyricClock.index(in: lyrics, elapsed: vm.elapsed)
        }
        return vm
    }

    /// 界面接下来要重画的歌词换句时刻；没在放、没歌词时为空。
    func lyricSwitches(after now: Date) -> [Date] {
        guard case .track(let t) = state, t.playing, !lyrics.isEmpty else { return [] }
        return LyricClock.switches(in: lyrics, elapsed: t.currentElapsed(now: now.timeIntervalSince1970), rate: t.playbackRate, now: now)
    }

    // MARK: 操作（点击时再核对一次当前歌曲，避免控制到别的来源）

    /// 本机按钮对准画面已经显示的播放器，点击时取该播放器的实时身份；远程仍须逐首精确匹配。
    @discardableResult func control(_ command: Controls.Command, expected: TrackIdentity?, sameSource: Bool = false) -> Bool {
        guard let expected, case .track(let live) = reducer.state,
              sameSource ? live.identity.source == expected.source : reducer.canControl(expected) else { return false }
        sendControl(command, live.identity)
        return true
    }

    // MARK: 归并结果

    private func apply(_ r: ReduceResult) {
        state = r.state
        if case .track(let t) = r.state {
            if r.identityChanged || identity != t.identity {
                identity = t.identity
                coverPending = true
                holdCover()
                lyrics = []
                lyricsPending = true
                albumYear = nil
                trackNo = nil
                fetchResources(for: t)
                let token = t.identity
                DispatchQueue.main.asyncAfter(deadline: .now() + Self.lyricsWait) { [weak self] in
                    if let self, self.identity == token, self.lyricsPending { self.lyricsPending = false }
                }
            }
        } else if r.identityChanged {
            identity = nil
            coverPending = false
            clearCover()
            lyrics = []
            lyricsPending = false
        }
        if let b64 = r.artworkBase64, let raw = Data(base64Encoded: b64), let img = NSImage(data: raw), identity != nil {
            // 系统给的是缩略图；高清图到了会覆盖它。
            let current = incoming ?? (hold.isStale ? nil : artwork)
            if current == nil || (current?.size.width ?? 0) < img.size.width { setArtwork(img) }
        }
    }

    private func clearCover() {
        artwork = nil
        palette = .neutral
        backdrop = nil
        incoming = nil
        hold.end()
    }

    /// 换歌：上一首的封面和背景先留在画面上，等新封面；到期还没来就换成空封面，来了还在取色就先换图。
    private func holdCover() {
        if artwork == nil {
            clearCover()
            let token = identity
            DispatchQueue.main.asyncAfter(deadline: .now() + CoverHold.limit) { [weak self] in
                if let self, self.identity == token, self.coverPending { self.coverPending = false }
            }
            return
        }
        incoming = nil
        DispatchQueue.main.asyncAfter(deadline: .now() + hold.begin(at: ProcessInfo.processInfo.systemUptime)) { [weak self] in
            guard let self, self.hold.isOver(at: ProcessInfo.processInfo.systemUptime) else { return }
            self.coverPending = false
            guard let img = self.incoming else { self.clearCover(); return }
            self.artwork = img
            self.incoming = nil
            self.hold.end()
        }
    }

    /// 封面色浓淡改了：用当前封面重做背景。
    func rebuildBackdrop() {
        guard let img = incoming ?? artwork else { return }
        scheduleArtwork(img, updatePalette: false)
    }

    /// 画面上没有封面就先显示；已有封面（上一首的，或这首的小图）等新图的配色和背景算好，一起换。
    private func setArtwork(_ img: NSImage) {
        incoming = img
        if artwork == nil { artwork = img }
        scheduleArtwork(img, updatePalette: true)
    }

    private func scheduleArtwork(_ img: NSImage, updatePalette: Bool) {
        let token = identity
        let generation = UUID()
        backdropGeneration = generation
        DispatchQueue.global(qos: .utility).async { [weak self] in
            let p = updatePalette ? AlbumPaletteExtractor.extract(img) ?? .neutral : nil
            let b = CoverBackdrop.make(from: img)
            DispatchQueue.main.async {
                guard let self, self.identity == token, (self.incoming ?? self.artwork) === img else { return }
                if let p {
                    if self.artwork !== img { self.artwork = img }
                    self.incoming = nil
                    self.hold.end()
                    self.palette = p
                }
                if self.backdropGeneration == generation { self.backdrop = b }
                if p != nil, self.coverPending { self.coverPending = false }
            }
        }
    }

    private func fetchResources(for t: TrackState) {
        let token = t.identity
        NeteaseService.match(title: t.title, artist: t.artist) { [weak self] m in
            guard let m else {
                DispatchQueue.main.async { if self?.identity == token { self?.lyricsPending = false } }
                return
            }
            DispatchQueue.main.async {
                guard let self, self.identity == token else { return }
                self.albumYear = m.year
                self.trackNo = m.trackNo
            }
            NeteaseService.lyrics(id: m.id) { lines in
                DispatchQueue.main.async {
                    guard let self, self.identity == token else { return }
                    self.lyrics = lines
                    self.lyricsPending = false
                }
            }
            if let url = m.picURL {
                NeteaseService.image(url) { img in
                    guard let img else { return }
                    DispatchQueue.main.async { if self?.identity == token { self?.setArtwork(img) } }
                }
            }
        }
    }

    // MARK: 适配器进程

    private func poll(withArtwork: Bool) {
        guard pollInFlight == nil else { return }
        let generation = UUID()
        pollInFlight = generation
        let started = Date()
        DispatchQueue.global().async { [weak self] in
            let p = Process()
            p.executableURL = URL(fileURLWithPath: Config.perl)
            p.arguments = [Config.script, Config.framework, "get"] + (withArtwork ? [] : ["--no-artwork"])
            p.standardError = FileHandle.nullDevice
            p.standardInput = FileHandle.nullDevice
            let output = try? BoundedProcess.read(p, timeout: 8, maxBytes: 8 << 20)
            let data = output?.data ?? Data()
            let ok = output?.status == 0
            // 只有合法的 JSON null 才表示「没在播」；执行失败、空输出、坏 JSON 一律丢弃，保留当前状态。
            let text = String(data: data, encoding: .utf8)?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
            let parsed: [String: Any]?? = !ok || text.isEmpty ? nil
                : text == "null" ? .some(nil)
                : (try? JSONSerialization.jsonObject(with: data) as? [String: Any]).map { .some($0) } ?? nil
            DispatchQueue.main.async {
                guard let self, self.pollInFlight == generation else { return }
                self.pollInFlight = nil
                guard let value = parsed else { return }
                // 查询期间 stream 已经送来更新的状态：这份 get 结果过时，丢弃。
                guard self.lastStreamData < started else { return }
                var r = self.reducer
                let result = r.reduceGet(value, now: Date().timeIntervalSince1970)
                self.reducer = r
                self.apply(result)
            }
        }
    }

    private func startProcess() {
        streamPipe?.fileHandleForReading.readabilityHandler = nil
        process?.terminationHandler = nil
        if process?.isRunning == true { process?.terminate() }
        process = nil
        streamPipe = nil
        terminateExistingAdapterStreams()
        stoppingStream = false

        let p = Process()
        p.executableURL = URL(fileURLWithPath: Config.perl)
        p.arguments = [Config.script, Config.framework, "stream"]
        let pipe = Pipe()
        p.standardOutput = pipe
        p.standardError = FileHandle.nullDevice
        let generation = UUID()
        let stream = MediaStreamBuffer()
        streamGeneration = generation
        pipe.fileHandleForReading.readabilityHandler = { [weak self] h in
            let bytes = h.availableData
            guard !bytes.isEmpty else { h.readabilityHandler = nil; return }
            for line in stream.consume(bytes) {
                guard let object = (try? JSONSerialization.jsonObject(with: line)) as? [String: Any] else { continue }
                DispatchQueue.main.async { [weak self] in
                    guard let self, self.streamGeneration == generation else { return }
                    self.lastStreamData = Date()
                    var reducer = self.reducer
                    let result = reducer.reduceStream(line: object, now: Date().timeIntervalSince1970)
                    self.reducer = reducer
                    self.apply(result)
                }
            }
        }
        p.terminationHandler = { [weak self] _ in
            DispatchQueue.main.async {
                guard let self, !self.stoppingStream, self.streamGeneration == generation else { return }
                self.process = nil
                self.streamPipe = nil
                DispatchQueue.main.asyncAfter(deadline: .now() + 2) { [weak self] in
                    guard let self, !self.stoppingStream, self.streamGeneration == generation else { return }
                    self.startProcess()
                }
            }
        }
        do {
            try p.run()
            process = p
            streamPipe = pipe
        } catch {
            NSLog("spawn failed: \(error)")
        }
    }

    /// 只有拿到单实例锁的进程才会调用：清掉上次崩溃残留的 stream。
    private func terminateExistingAdapterStreams() {
        let p = Process()
        p.executableURL = URL(fileURLWithPath: "/usr/bin/pgrep")
        // 认所有 Reverie 自带适配器的 stream（不论从 /Applications 还是开发目录启动的），别的程序的适配器不碰。
        p.arguments = ["-u", String(getuid()), "-f", "/Reverie[^ ]*/mediaremote-adapter/bin/mediaremote-adapter\\.pl .* stream"]
        let pipe = Pipe()
        p.standardOutput = pipe
        p.standardError = FileHandle.nullDevice
        do { try p.run() } catch { return }
        let pgrepPID = p.processIdentifier
        let data = pipe.fileHandleForReading.readDataToEndOfFile()
        p.waitUntilExit()
        let ownPID = getpid()
        let currentChildPID = process?.processIdentifier ?? -1
        for line in (String(data: data, encoding: .utf8) ?? "").split(whereSeparator: \.isNewline) {
            guard let pid = pid_t(line.trimmingCharacters(in: .whitespaces)) else { continue }
            guard pid != ownPID, pid != currentChildPID, pid != pgrepPID else { continue }
            kill(pid, SIGTERM)
        }
    }

}

enum SourceCatalog {
    static let neteaseBundleID = "com.netease.163music"

    private static let known: [(bundleID: String, fallbackName: String)] = [
        (neteaseBundleID, "网易云音乐"),
        ("com.apple.Music", "Apple Music"),
        ("com.spotify.client", "Spotify"),
        ("com.tencent.QQMusicMac", "QQ音乐")
    ]
    private static let knownNames = Dictionary(uniqueKeysWithValues: known)

    static func defaultChoices() -> [SourceApp] {
        known.map { SourceApp(bundleID: $0.bundleID, name: $0.fallbackName) }
            .sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
    }

    static func displayName(for bundleID: String, fallback: String? = nil) -> String {
        if let knownName = knownNames[bundleID] {
            return knownName
        }
        if let url = NSWorkspace.shared.urlForApplication(withBundleIdentifier: bundleID),
           let bundle = Bundle(url: url),
           let name = bundle.object(forInfoDictionaryKey: "CFBundleDisplayName") as? String
                ?? bundle.object(forInfoDictionaryKey: "CFBundleName") as? String,
           !name.isEmpty {
            return name
        }
        return fallback ?? bundleID
    }
}

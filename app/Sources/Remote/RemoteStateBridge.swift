import SwiftUI
import AppKit
import Combine

/// 只把现有 VM 转成协议，不参与三页的渲染或改变 Store 的业务行为。
final class RemoteStateBridge {
    let server: RemoteServer
    private let settings: SettingsStore
    private let music: NowPlayingStore
    private let quota: QuotaStore
    private let cost: CostStore
    private let fixture: Bool
    private let fixtureAnchor = Date().timeIntervalSince1970
    private var bag = Set<AnyCancellable>()
    private var timer: Timer?
    private var scheduled = false
    private var artworkKey: String?
    private var lastCover: NSImage?
    private var lastBackdrop: NSImage?
    private var coverJPEG: String?
    private var backdropPNG: String?

    init(settings: SettingsStore, music: NowPlayingStore, quota: QuotaStore, cost: CostStore, fixture: Bool = false) {
        self.settings = settings; self.music = music; self.quota = quota; self.cost = cost; self.fixture = fixture
        server = RemoteServer(settings: settings)
        server.snapshot = { [weak self] in self?.messages() ?? [] }
        server.onCommand = { [weak self] in self?.command($0) }
        settings.$remoteEnabled.removeDuplicates().sink { [weak self] enabled in
            DispatchQueue.main.async { self?.setEnabled(enabled) }
        }.store(in: &bag)
        settings.$remoteDevices.dropFirst().sink { [weak self] _ in
            DispatchQueue.main.async { self?.server.devicesChanged() }
        }.store(in: &bag)
        // objectWillChange 在赋值前触发；下一轮主队列取已更新的数据。
        for publisher in [settings.objectWillChange, music.objectWillChange, quota.objectWillChange, cost.objectWillChange] {
            publisher.sink { [weak self] _ in self?.schedule() }.store(in: &bag)
        }
    }
    private func setEnabled(_ enabled: Bool) {
        if enabled {
            server.start(); server.publish(messages())
            if timer == nil {
                timer = Timer.scheduledTimer(withTimeInterval: 30, repeats: true) { [weak self] _ in self?.schedule() }
            }
        } else { stop() }
    }
    func stop() { timer?.invalidate(); timer = nil; server.stop() }
    private func schedule() {
        guard settings.remoteEnabled, !scheduled else { return }
        scheduled = true
        DispatchQueue.main.async { [weak self] in
            guard let self else { return }
            self.scheduled = false
            self.server.publish(self.messages())
        }
    }
    static func trackKey(_ identity: TrackIdentity?) -> String? {
        guard let identity, let data = try? JSONEncoder().encode([identity.source, identity.key]) else { return nil }
        return data.base64EncodedString()
    }
    private func command(_ c: RemoteCommand) {
        // Period selection is independent of music / track identity. Fixture settings are in memory.
        if c.action == .setCostPeriod {
            guard let raw = c.period?.rawValue, let period = CostPeriod(rawValue: raw) else { return }
            settings.costPeriod = period
            schedule()
            return
        }
        if fixture {
            let key = Self.trackKey(TrackIdentity(source: "fixture", key: "music-playing"))
            guard c.trackKey == key else { NSLog("Remote cmd ignored track mismatch action=%@", c.action.rawValue); return }
            NSLog("Remote test cmd received action=%@ (no playback side effects)", c.action.rawValue)
            return
        }
        let identity = music.vm(now: Date()).identity
        guard Self.trackKey(identity) == c.trackKey else { return }
        // Store 会再经 reducer.canControl 校验来源和歌曲。
        switch c.action {
        case .playPause: music.control(.playPause, expected: identity)
        case .next: music.control(.next, expected: identity)
        case .prev: music.control(.previous, expected: identity)
        case .like: break // 兼容旧客户端，Mac 不再处理收藏
        case .setCostPeriod: break // handled before track identity checks
        }
    }
    private func messages() -> [RemoteMessage] {
        let now = fixture ? Fixtures.now : Date(timeIntervalSince1970: floor(Date().timeIntervalSince1970 / 60) * 60)
        var m = fixture ? MusicVM() : music.vm(now: now)
        if fixture {
            // 无 ImageRenderer / WindowServer 的固定数据，用于与正在运行的 App 并行验证。
            m.phase = .track; m.identity = TrackIdentity(source: "fixture", key: "music-playing")
            m.title = "海边的第七个夏天"; m.artist = "林间 Lin Jian"; m.album = "Slow Tide"
            m.albumYear = 2024; m.trackNo = 3; m.sourceName = "网易云音乐"
            m.elapsed = 94; m.duration = 246; m.playing = true
            m.palette = Fixtures.palette; m.lyrics = Fixtures.lyrics
        }
        let key = Self.trackKey(m.identity)
        let p = T.palette.plain(music: settings.activeBoardPage.hasMusic), light = p.isLight
        let colors: [String: Color] = ["bg": p.bg, "text": light ? p.text : T.customText, "text2": p.text2, "text3": p.text3,
            "panelTop": p.panelTop, "panelBottom": p.panelBottom, "capsuleTop": p.capsuleTop, "capsuleBottom": p.capsuleBottom,
            "ink": p.ink, "warn": p.warn, "playFill": p.playFill, "playIcon": p.playIcon, "bottomShade": p.bottomShade,
            "like": T.like, "textOnCover": (light ? p.text : T.customText).opacity(light ? 0.62 : 0.68)]
        let appearance = RemoteAppearance(palette: RemotePalette(name: p.name, isLight: p.isLight, colors: colors.mapValues(Self.hex),
            inkScale: p.inkScale, glowWarm: p.glowWarm, glowCool: p.glowCool, albumGlow: p.albumGlow, shadow: p.shadow, panelShadow: p.panelShadow),
            coverTint: settings.coverTint.rawValue, musicMiddle: settings.musicMiddle.rawValue,
            lyricsTranslation: settings.lyricsTranslation, lyricsMode: settings.lyricsMode, idleShowsQuota: settings.idleShowsQuota,
            fontScheme: settings.fontScheme.rawValue, fontWeightAdjust: settings.fontWeightAdjust, fontBevel: settings.fontBevel,
            japaneseFont: settings.japaneseFont)
        var elapsed = 0.0, elapsedAt = 0.0, rate = 0.0
        if fixture { elapsed = m.elapsed; elapsedAt = fixtureAnchor; rate = 1 }
        else if case .track(let t) = music.state { elapsed = t.elapsedAtSync; elapsedAt = t.syncWall; rate = t.playbackRate }
        let phase: String, other: String?
        switch m.phase {
        case .idle: phase = "idle"; other = nil
        case .otherApp(let name): phase = "otherApp"; other = name
        case .track: phase = "track"; other = nil
        }
        var albumColors = ["glow": Self.hex(m.palette.glow), "glow2": Self.hex(m.palette.glow2),
                           "progressStart": Self.hex(m.palette.progressStart), "progressEnd": Self.hex(m.palette.progressEnd)]
        if let c = m.palette.accent2 { albumColors["accent2"] = Self.hex(c) }
        let musicMessage = RemoteMusic(phase: phase, otherAppName: other, title: m.title, artist: m.artist, album: m.album,
            albumYear: m.albumYear, trackNo: m.trackNo, sourceName: m.sourceName, sourceDot: Self.hex(m.sourceDot),
            elapsed: elapsed, elapsedAt: elapsedAt, playing: m.playing, playbackRate: rate, duration: m.duration,
            liked: fixture ? true : nil, trackKey: key, palette: albumColors)
        let lyrics = RemoteLyrics(trackKey: key, lines: m.lyrics.map { .init(t: $0.time, text: $0.text, tr: $0.translation) })
        // 空闲时清空资源；新曲缩略图、高清图、重算后的背景各按实际变化推送。
        let cover = key == nil ? nil : m.artwork
        let back = key == nil ? nil : m.backdrop
        if key != artworkKey || cover !== lastCover {
            coverJPEG = cover.flatMap(Self.jpeg)
            lastCover = cover
        }
        if key != artworkKey || back?.image !== lastBackdrop {
            backdropPNG = back?.image.tiffRepresentation.flatMap(NSBitmapImageRep.init(data:))?
                .representation(using: .png, properties: [:])?.base64EncodedString()
            lastBackdrop = back?.image
        }
        artworkKey = key
        let artwork = RemoteArtwork(trackKey: key, coverJPEG: coverJPEG, backdropPNG: backdropPNG, backdropLuminance: back?.luminance)
        let q = fixture ? Fixtures.quota(.quotaDesign) : quota.vm(selected: settings.quotaSelected, titles: settings.quotaTitles,
                                                                 showUsed: settings.quotaShowUsed, now: now)
        var status = "ok", reason: String?
        if case .unavailable(let text) = q.status { status = "unavailable"; reason = text }
        let remoteProviders = Self.remoteProviders
        // 安卓端最多收 6 张卡（旧总上限），多了会拒收整条消息；Mac 上每家 4 项可能超过，这里截到 6。
        let cards = q.cards.filter { remoteProviders.contains($0.provider) }.prefix(Self.remoteQuotaLimit).map { card -> RemoteQuota.Card in
            var c = RemoteQuota.Card(id: card.id, provider: card.provider, title: card.title, kind: "missing", colors: [])
            let colors = QuotaColors.colors(for: card.id)
            c.colors = [Self.hex(colors.0), Self.hex(colors.1)]
            switch card.value {
            case .percent(let used, let window, let reset): c.kind = "percent"; c.used = used; c.windowMinutes = window; c.resetsAt = reset?.timeIntervalSince1970
            case .balance(let amount, let unit): c.kind = "balance"; c.amount = amount; c.unit = unit
            case .missing: break
            }
            return c
        }
        let qUpdated = fixture ? now.addingTimeInterval(-120).timeIntervalSince1970 : quota.snapshot?.generatedAt?.timeIntervalSince1970
        var providerUpdated: [String: Double] = [:]
        if fixture { providerUpdated = ["Claude": qUpdated!, "Codex": qUpdated!] }
        else { for (provider, date) in quota.snapshot?.updatedAt ?? [:] { providerUpdated[QuotaStore.providerName(provider)] = date.timeIntervalSince1970 } }
        providerUpdated = providerUpdated.filter { remoteProviders.contains($0.key) }
        let quotaMessage = RemoteQuota(status: status, reason: reason, cards: cards, updatedMinutes: q.updatedMinutes,
            updatedAt: qUpdated, providerUpdatedAt: providerUpdated, staleAfter: quota.staleAfter,
            stale: q.stale.filter { remoteProviders.contains($0.key) },
            problems: q.problems.filter { remoteProviders.contains($0.key) }, plans: q.plans.filter { remoteProviders.contains($0.key) }, showUsed: q.showUsed, now: now.timeIntervalSince1970)
        let costMessage = fixture
            ? Self.costMessage(Fixtures.cost(), days: Array(20260919...20260925), updatedAt: now.addingTimeInterval(-120))
            : Self.costMessage(cost.result(at: now), period: settings.costPeriod, now: now)
        return [.appearance(appearance), .music(musicMessage), .lyrics(lyrics), .artwork(artwork), .quota(quotaMessage), .cost(costMessage)]
    }
    /// 手机的消费消息：和副屏同一份数完的结果，没有就发「正在统计」。
    static func costMessage(_ result: SpendResult?, period: CostPeriod, now: Date) -> RemoteCost {
        costMessage(CostVM.make(result, period: period, now: now), days: result?.period(period).summary.days ?? [], updatedAt: result?.finishedAt)
    }
    private static func costMessage(_ c: CostVM, days: [Int], updatedAt: Date?) -> RemoteCost {
        let sent = c.providers.filter { remoteProviders.contains($0.name) }
        // 协议没有「不知道」的写法。要发的哪一天、哪个合计在 Mac 上会写「—」，或有记录没读到，整条就按「正在统计」发，不发假的 0 和偏低的金额。
        let unread = sent.isEmpty ? c.unread : sent.contains(where: \.spend.unread)
        let unknown = sent.contains { $0.known == nil || $0.days.contains { $0.known == nil } }
        let counting = c.scanning || unread || unknown
        return RemoteCost(providers: counting ? [] : sent.map { provider in
            RemoteCost.Provider(name: provider.name, models: provider.models.map { model in
                RemoteCost.Model(id: model.id, name: model.name, usd: model.usd, tokens: model.tokens,
                                 colors: [hex(model.colors.0), hex(model.colors.1)])
            }, daily: provider.daily, total: provider.total)
        }, period: c.period.rawValue, days: counting || sent.isEmpty ? [] : days, dayLabels: counting || sent.isEmpty ? [] : c.dayLabels,
            updatedMinutes: counting ? nil : c.updatedMinutes, updatedAt: counting ? nil : updatedAt?.timeIntervalSince1970,
            scanning: counting, now: c.now.timeIntervalSince1970)
    }
    /// 安卓客户端（协议没变）只认 Claude / Codex，收到别的来源会按协议错误断开；Antigravity 只在 Mac 上显示。
    private static let remoteProviders: Set<String> = ["Claude", "Codex"]
    static let remoteQuotaLimit = 6

    private static func hex(_ color: Color) -> String {
        let n = NSColor(color).usingColorSpace(.sRGB) ?? .black
        func byte(_ x: CGFloat) -> Int { Int((max(0, min(1, x)) * 255).rounded()) }
        return String(format: "#%02X%02X%02X%02X", byte(n.redComponent), byte(n.greenComponent), byte(n.blueComponent), byte(n.alphaComponent))
    }
    private static func jpeg(_ image: NSImage) -> String? {
        guard let source = image.cgImage(forProposedRect: nil, context: nil, hints: nil) else { return nil }
        let scale = min(1, 640 / Double(max(source.width, source.height)))
        let width = max(1, Int(Double(source.width) * scale)), height = max(1, Int(Double(source.height) * scale))
        guard let context = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0,
            space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue) else { return nil }
        context.interpolationQuality = .high
        context.draw(source, in: CGRect(x: 0, y: 0, width: width, height: height))
        guard let cg = context.makeImage() else { return nil }
        return NSBitmapImageRep(cgImage: cg).representation(using: .jpeg, properties: [.compressionFactor: 0.85])?.base64EncodedString()
    }
}

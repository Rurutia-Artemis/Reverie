import SwiftUI
import AppKit

/// 副屏上的根视图：只看设置（翻页）；三页各自订阅自己的数据、按需刷新。
struct RootView: View {
    @ObservedObject var settings: SettingsStore
    let music: NowPlayingStore
    let quota: QuotaStore
    let cost: CostStore
    var spectrum: AudioSpectrum? = nil
    var fixedNow: Date? = nil
    var openSettings: () -> Void = {}
    var openUsageSettings: () -> Void = {}
    var quit: () -> Void = {}
    @ObservedObject var chrome = ChromeState()
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @Environment(\.colorScheme) private var scheme

    static let canvas = Stage.canvas

    var body: some View {
        GeometryReader { g in
            let canvas = BoardCanvas(screen: g.size)
            let layout = settings.shownLayout(for: canvas.profile)
            let index = settings.boardIndex(in: layout)
            let page = layout.pages[index]
            let _ = MotionGate.note(look: settings.renderKey, page: page.id)
            let scale = min(g.size.width / canvas.size.width, g.size.height / canvas.size.height)
            ZStack {
                ground(music: page.hasMusic)
                surface(page, layout: layout, index: index, canvas: canvas)
                    .frame(width: canvas.size.width, height: canvas.size.height)
                    .scaleEffect(scale)
                    .frame(width: g.size.width, height: g.size.height)
            }
        }
        .id(settings.renderKey)
        .environment(\.motion, fixedNow != nil ? .still : reduceMotion ? .gentle : .full)
    }

    /// 画布比例和屏幕对不上时露在四周的底色；奶黄、淡粉翻进翻出音乐页时跟着走过去。
    @ViewBuilder private func ground(music: Bool) -> some View {
        if T.palette.woven {
            let motion: MotionLevel = fixedNow != nil ? .still : reduceMotion ? .gentle : .full
            ZStack {
                T.bg.environment(\.colorScheme, .light)
                T.bg.environment(\.colorScheme, .dark).opacity(music ? 1 : 0)
            }
            .animation(motion == .still ? nil : motion == .full ? Motion.big : .easeOut(duration: 0.25), value: music)
        } else { T.bg }
    }

    private func surface(_ page: BoardPage, layout: BoardLayout, index: Int, canvas: BoardCanvas) -> some View {
        let select = { (i: Int) in
            withAnimation(.easeOut(duration: 0.25)) { settings.selectBoardPage(i, in: layout) }
        }
        return ZStack {
            PageFlowStage(pages: layout.pages.map(\.face), current: page.id, size: canvas.size) { id in
                let page = layout.pages.first { $0.id == id } ?? page
                if page.rendersClassic(on: canvas) {
                    classic(page.role)
                        .environment(\.chromeVisible, false)
                } else {
                    BoardGridHost(settings: settings, music: music, quota: quota, cost: cost, page: page,
                                  engine: MagneticGridEngine(grid: layout.grid, canvas: canvas.size),
                                  spectrum: spectrum ?? AudioSpectrum.idle, fixedNow: fixedNow, act: act)
                }
            } back: { id in
                let page = layout.pages.first { $0.id == id } ?? page
                PageBackdrop(kind: !page.rendersClassic(on: canvas) ? .board : page.role == .cost ? .cost : .quota)
            }
            HoverNav(active: index, onSelect: select, names: layout.pages.enumerated().map { $0.element.title(at: $0.offset) },
                     canvasSize: canvas.size, pointer: chrome.pointer, onSettings: openSettings, onQuit: quit)
                .environment(\.colorScheme, T.palette.pageScheme(music: page.hasMusic, else: scheme))
        }
        .environment(\.chromeVisible, chrome.visible)
        .environment(\.barOpen, chrome.visible)
        .environment(\.timeCardFrame, settings.timeCardFrame)
    }

    /// 副屏提示上的按钮。登录只打开终端窗口，由用户自己完成。
    private func act(_ action: NoticeAction) {
        switch action {
        case .hide(let role): withAnimation(.easeOut(duration: 0.25)) { settings.hidePage(role) }
        case .signIn(let provider): if LoginLauncher.open(provider) { quota.refreshSoon() }
        case .retry: quota.refreshNow()
        case .music: withAnimation(.easeOut(duration: 0.25)) { settings.selectBoardPage(role: .music) }
        case .choose: openUsageSettings()
        case .recount: cost.rescan()
        }
    }

    @ViewBuilder private func classic(_ role: BoardPageRole) -> some View {
        let select: (Int) -> Void = { value in
            if let legacy = Page(rawValue: value) { withAnimation(.easeOut(duration: 0.25)) { settings.selectBoardPage(role: legacy.boardRole) } }
        }
        switch role {
        case .music:
            MusicHost(settings: settings, music: music, spectrum: spectrum ?? AudioSpectrum.idle, fixedNow: fixedNow, onSelect: select)
        case .quota:
            QuotaHost(settings: settings, quota: quota, cost: cost, fixedNow: fixedNow, onSelect: select, act: act)
        case .cost:
            CostHost(settings: settings, cost: cost, fixedNow: fixedNow, onSelect: select, act: act)
        case .mixed:
            EmptyView()
        }
    }
}

/// 按固定间隔重画，外加指定的几个时刻（歌词换句）。
private struct PlaybackSchedule: TimelineSchedule {
    let interval: TimeInterval
    let extra: [Date]

    func entries(from start: Date, mode: Mode) -> AnyIterator<Date> {
        var tick = start
        var rest = extra.filter { $0 > start }.sorted()[...]
        return AnyIterator {
            if let next = rest.first, next < tick { rest = rest.dropFirst(); return next }
            defer { tick = tick.addingTimeInterval(interval) }
            return tick
        }
    }
}

/// 音乐页：每秒刷新一次（时钟、进度），歌词按换句时刻另外刷新。
private struct MusicHost: View {
    @ObservedObject var settings: SettingsStore
    @ObservedObject var music: NowPlayingStore
    let spectrum: AudioSpectrum      // 不在这里订阅：交给律动条自己订阅（LiveBeat），免得整页每秒重算 30 次
    let fixedNow: Date?
    let onSelect: (Int) -> Void

    var body: some View {
        TimelineView(PlaybackSchedule(interval: 1, extra: music.lyricSwitches(after: .now))) { ctx in
            let vm = music.vm(now: fixedNow ?? ctx.date)
            MusicPage(vm: vm, actions: musicActions(music: music, settings: settings), onSelectPage: onSelect, showTranslation: settings.lyricsTranslation, coverStyle: settings.coverStyle,
                      showBeat: settings.musicRight == .visualizer, spectrum: fixedNow == nil ? spectrum : nil)
        }
    }
}

/// 额度页：倒计时与「更新于」按分钟变化，20 秒刷新一次就够。
private struct QuotaHost: View {
    @ObservedObject var settings: SettingsStore
    @ObservedObject var quota: QuotaStore
    @ObservedObject var cost: CostStore
    let fixedNow: Date?
    let onSelect: (Int) -> Void
    let act: (NoticeAction) -> Void

    var body: some View {
        TimelineView(.periodic(from: .now, by: 20)) { ctx in
            let now = fixedNow ?? ctx.date
            let spend = spendVM(cost, period: settings.costPeriod, now: now)
            QuotaPage(vm: quota.vm(selected: settings.quotaSelected, titles: settings.quotaTitles, showUsed: settings.quotaShowUsed, now: now),
                      onSelectPage: onSelect, spend: spend,
                      onLogin: { signIn($0, quota) }, act: act)
        }
    }
}

/// 消费页：数字按天变化，一分钟刷一次就够。
private struct CostHost: View {
    @ObservedObject var settings: SettingsStore
    @ObservedObject var cost: CostStore
    let fixedNow: Date?
    let onSelect: (Int) -> Void
    let act: (NoticeAction) -> Void

    var body: some View {
        TimelineView(.periodic(from: .now, by: 60)) { ctx in
            let now = fixedNow ?? ctx.date
            CostPage(vm: spendVM(cost, period: settings.costPeriod, now: now), style: settings.costStyle, onSelectPage: onSelect, onPeriod: { settings.costPeriod = $0 }, act: act)
        }
    }
}


private struct BoardGridHost: View {
    @ObservedObject var settings: SettingsStore
    @ObservedObject var music: NowPlayingStore
    @ObservedObject var quota: QuotaStore
    @ObservedObject var cost: CostStore
    let page: BoardPage
    let engine: MagneticGridEngine
    let spectrum: AudioSpectrum
    let fixedNow: Date?
    let act: (NoticeAction) -> Void

    var body: some View {
        let needsPlayback = page.widgets.contains { $0.kind.isMusic }
        let interval: TimeInterval = needsPlayback ? 1 : 20
        TimelineView(PlaybackSchedule(interval: interval, extra: needsPlayback ? music.lyricSwitches(after: .now) : [])) { ctx in
            let now = fixedNow ?? ctx.date
            let vm = needsPlayback ? music.vm(now: now) : MusicVM()
            let data = BoardRenderData(
                now: now, music: vm, actions: musicActions(music: music, settings: settings),
                spectrum: fixedNow == nil ? spectrum : nil, useBeat: settings.musicRight == .visualizer,
                translate: settings.lyricsTranslation, quota: { config in
                    let ids = config?.quotaIDs(global: settings.quotaSelected) ?? settings.quotaSelected
                    var limits = quota.vm(selected: ids, titles: settings.quotaTitles, showUsed: settings.quotaShowUsed, now: now)
                    if let provider = config?.provider, let problem = quota.snapshot?.problems[provider] {
                        let name = QuotaStore.providerName(provider)
                        if problem.needsUser || limits.cards.isEmpty { limits.problems[name] = QuotaStore.shortText(problem) }
                    }
                    return limits
                }, cost: { period in
                    spendVM(cost, period: period ?? settings.costPeriod, now: now)
                }, costStyle: settings.costStyle, coverStyle: settings.coverStyle,
                showCost: { withAnimation(.easeOut(duration: 0.25)) { settings.selectBoardPage(role: .cost) } }, setPeriod: { settings.costPeriod = $0 }, login: { signIn($0, quota) },
                live: fixedNow == nil, act: act
            )
            let shown = page.settled(data: data, canvas: engine.canvas)
            GridBoardView(page: shown.page, engine: engine, data: data, notice: shown.notice)
        }
    }
}

private func musicActions(music: NowPlayingStore, settings: SettingsStore) -> MusicActions {
    MusicActions(send: { music.control($0, expected: $1, sameSource: true) },
                 toggleLyrics: { settings.lyricsTranslation.toggle() })
}

private func signIn(_ name: String, _ quota: QuotaStore) {
    if let p = QuotaProvider.allCases.first(where: { QuotaStore.providerName($0) == name }), LoginLauncher.open(p) { quota.refreshSoon() }
}

/// 三页和积木的消费数据都从这里来：只有整轮数完的结果，没有就是「正在统计」。
private func spendVM(_ cost: CostStore, period: CostPeriod, now: Date) -> CostVM {
    CostVM.make(cost.result(at: now), period: period, now: now)
}

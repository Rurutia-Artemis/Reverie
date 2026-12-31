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
    var quit: () -> Void = {}
    @ObservedObject var chrome = ChromeState()
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @Environment(\.colorScheme) private var scheme

    static let canvas = Stage.canvas

    var body: some View {
        GeometryReader { g in
            let canvas = BoardCanvas(screen: g.size)
            let layout = settings.board.layout(for: canvas.profile)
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
                                  spectrum: spectrum ?? AudioSpectrum.idle, fixedNow: fixedNow)
                }
            } back: { id in
                let page = layout.pages.first { $0.id == id } ?? page
                PageBackdrop(kind: !page.rendersClassic(on: canvas) ? .board : page.role == .cost ? .cost : .quota)
            }
            HoverNav(active: index, onSelect: select, names: layout.pages.enumerated().map { $0.element.title(at: $0.offset) },
                     canvasWidth: canvas.size.width, onSettings: openSettings, onQuit: quit)
                .environment(\.colorScheme, T.palette.pageScheme(music: page.hasMusic, else: scheme))
        }
        .environment(\.chromeVisible, chrome.visible)
    }

    @ViewBuilder private func classic(_ role: BoardPageRole) -> some View {
        let select: (Int) -> Void = { value in
            if let legacy = Page(rawValue: value) { withAnimation(.easeOut(duration: 0.25)) { settings.selectBoardPage(role: legacy.boardRole) } }
        }
        switch role {
        case .music:
            MusicHost(settings: settings, music: music, spectrum: spectrum ?? AudioSpectrum.idle, fixedNow: fixedNow, onSelect: select)
        case .quota:
            QuotaHost(settings: settings, quota: quota, cost: cost, fixedNow: fixedNow, onSelect: select)
        case .cost:
            CostHost(settings: settings, cost: cost, fixedNow: fixedNow, onSelect: select)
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
            MusicPage(vm: vm, actions: actions(for: vm), onSelectPage: onSelect, showTranslation: settings.lyricsTranslation, coverStyle: settings.coverStyle,
                      showBeat: settings.musicRight == .visualizer, spectrum: fixedNow == nil ? spectrum : nil)
        }
    }

    /// 按钮带着「界面上显示的这首歌」，和当前播放对不上就不执行。
    private func actions(for vm: MusicVM) -> MusicActions {
        musicActions(vm: vm, music: music, settings: settings)
    }
}

/// 额度页：倒计时与「更新于」按分钟变化，20 秒刷新一次就够。
private struct QuotaHost: View {
    @ObservedObject var settings: SettingsStore
    @ObservedObject var quota: QuotaStore
    @ObservedObject var cost: CostStore
    let fixedNow: Date?
    let onSelect: (Int) -> Void

    var body: some View {
        TimelineView(.periodic(from: .now, by: 20)) { ctx in
            QuotaPage(vm: quota.vm(selected: settings.quotaSelected, titles: settings.quotaTitles,
                                   showUsed: settings.quotaShowUsed, now: fixedNow ?? ctx.date),
                      onSelectPage: onSelect, todayCost: cost.totals?.current(at: fixedNow ?? ctx.date)?.today,
                      onLogin: { name in
                          if let p = QuotaProvider.allCases.first(where: { QuotaStore.providerName($0) == name }), LoginLauncher.open(p) { quota.refreshSoon() }
                      })
        }
    }
}

/// 消费页：数字按天变化，一分钟刷一次就够。
private struct CostHost: View {
    @ObservedObject var settings: SettingsStore
    @ObservedObject var cost: CostStore
    let fixedNow: Date?
    let onSelect: (Int) -> Void

    var body: some View {
        TimelineView(.periodic(from: .now, by: 60)) { ctx in
            let now = fixedNow ?? ctx.date
            CostPage(vm: spendVM(cost, period: settings.costPeriod, now: now), style: settings.costStyle, onSelectPage: onSelect, onPeriod: { settings.costPeriod = $0 })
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

    var body: some View {
        let needsPlayback = page.widgets.contains { $0.kind.isMusic }
        let interval: TimeInterval = needsPlayback ? 1 : 20
        TimelineView(PlaybackSchedule(interval: interval, extra: needsPlayback ? music.lyricSwitches(after: .now) : [])) { ctx in
            let now = fixedNow ?? ctx.date
            let vm = needsPlayback ? music.vm(now: now) : MusicVM()
            GridBoardView(page: page, engine: engine, data: BoardRenderData(
                now: now, music: vm, actions: musicActions(vm: vm, music: music, settings: settings),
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
                }, costStyle: settings.costStyle, coverStyle: settings.coverStyle, todayCost: cost.totals?.current(at: now)?.today,
                showCost: { withAnimation(.easeOut(duration: 0.25)) { settings.selectBoardPage(role: .cost) } }, setPeriod: { settings.costPeriod = $0 },
                live: fixedNow == nil
            ))
        }
    }
}

private func musicActions(vm: MusicVM, music: NowPlayingStore, settings: SettingsStore) -> MusicActions {
    let id = vm.identity
    return MusicActions(identity: id, prev: { music.prev(expected: id) }, playPause: { music.playPause(expected: id) },
                        next: { music.next(expected: id) }, toggleLyrics: { settings.lyricsTranslation.toggle() })
}

private func spendVM(_ cost: CostStore, period: CostPeriod, now: Date) -> CostVM {
    let summary = cost.summary(for: period)
    // 跨东京零点后、按新的一天重算前，不把昨天的数字标成今天。
    let fresh = summary.flatMap { $0.days.last == CostParse.dayKey(now) ? $0 : nil }
    var vm = fresh.map { CostVM.from($0, updatedAt: cost.updatedAt, now: now) } ?? CostVM()
    vm.scanning = cost.scanning || (summary != nil && fresh == nil)
    vm.period = period
    vm.weekChange = cost.totals?.current(at: now)?.weekChange
    vm.now = now
    return vm
}

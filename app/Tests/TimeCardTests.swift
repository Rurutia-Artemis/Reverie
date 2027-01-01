import Foundation
import SwiftUI

/// 假时钟：到点的活按先后放，不真等。
private final class FakeClock {
    private var now = 0.0, jobs: [(at: Double, id: Int, run: () -> Void)] = [], next = 0
    func after(_ seconds: TimeInterval, _ run: @escaping () -> Void) -> () -> Void {
        next += 1; let id = next
        jobs.append((now + seconds, id, run))
        return { [weak self] in self?.jobs.removeAll { $0.id == id } }
    }
    func pass(_ seconds: TimeInterval) {
        let end = now + seconds
        while let job = jobs.filter({ $0.at <= end + 1e-9 }).min(by: { $0.at < $1.at }) {
            now = job.at; jobs.removeAll { $0.id == job.id }; job.run()
        }
        now = end
    }
}

func runTimeCardTests() {
    MainActor.assumeIsolated {
        testFrameSetting()
        testBarPresence()
        testHoldToQuit()
        testSpendStates()
        try! testNoRecords()
        testCountingBlocks()
        testCustomTitle()
        testSteady()
        testTinyAmounts()
        testAccountAmounts()
        testTimeMerge()
        testFewerPages()
        testLogin()
    }
    print("TimeCardTests passed")
}

/// 收起页面以后只剩一两页：栏、翻页都照常。
@MainActor private func testFewerPages() {
    let settings = SettingsStore(backend: MemoryBackend())
    settings.hidePage(.cost)
    var layout = settings.activeBoard
    expectEqual(layout.pages.map(\.role), [.music, .quota], "two pages are left")
    expectEqual(layout.turned(from: 1, by: 1), 0, "turning wraps over two pages")
    settings.hidePage(.quota); layout = settings.activeBoard
    expectEqual(layout.pages.map(\.role), [.music], "one page is left")
    expectEqual(layout.turned(from: 0, by: 1), 0, "turning a single page stays put")
    expectEqual(layout.turned(from: 0, by: -1), 0, "in both directions")
}

/// 卡片上已经有登录按钮时，时间卡不再放第二个。
private func testLogin() {
    var vm = QuotaVM()
    vm.problems = ["Codex": QuotaStore.shortText(.notLoggedIn)]
    expectEqual(TimeCardInfo.login(vm), "Codex", "a lost login asks on the time card")
    vm.cardNotices = ["Codex": .signedOut(.codex)]
    expectEqual(TimeCardInfo.login(vm), nil, "its own card already has the button")
}

@MainActor private func testFrameSetting() {
    let backend = MemoryBackend()
    let settings = SettingsStore(backend: backend)
    expectFalse(settings.timeCardFrame, "the time card frame is hidden by default")
    settings.timeCardFrame = true
    expectTrue(SettingsStore(backend: backend).timeCardFrame, "showing the frame survives a restart")
    settings.timeCardFrame = false
    expectFalse(SettingsStore(backend: backend).timeCardFrame, "hiding it again survives too")
}

private func testBarPresence() {
    for size in [CGSize(width: 2304, height: 528), CGSize(width: 1280, height: 720), CGSize(width: 1024, height: 768), CGSize(width: 720, height: 1280)] {
        let clock = FakeClock(), bar = BarPresence(after: clock.after), look = CornerBarLook(canvas: size)
        var seen: [Bool] = []
        bar.onChange = { seen.append($0) }
        let corner = CGPoint(x: size.width - 80, y: 30), near = CGPoint(x: size.width - 80, y: look.height + 110), away = CGPoint(x: 20, y: size.height - 20)
        bar.pointer(away, look: look); bar.pointer(near, look: look)
        expectFalse(bar.visible, "the bar stays away until the pointer reaches the corner")
        bar.pointer(corner, look: look)
        expectTrue(bar.visible, "it opens at once")
        bar.pointer(near, look: look); clock.pass(20)
        expectTrue(bar.visible, "just below the bar still counts as on it")
        bar.pointer(away, look: look); clock.pass(2.9)
        expectTrue(bar.visible, "it stays almost three seconds after the pointer leaves")
        bar.pointer(away, look: look); clock.pass(0.05)
        expectTrue(bar.visible, "moving around outside does not hide it early")
        clock.pass(0.1)
        expectFalse(bar.visible, "then it hides, and moving around did not restart the wait")
        bar.pointer(corner, look: look); bar.pointer(nil, look: look); clock.pass(2)
        bar.pointer(near, look: look); clock.pass(10)
        expectTrue(bar.visible, "coming back cancels hiding")
        bar.pointer(nil, look: look); clock.pass(3.01)
        expectFalse(bar.visible, "leaving the screen counts as leaving")
        expectEqual(seen, [true, false, true, false], "every change is reported once")
        expectTrue(look.keep.width > look.reveal.width || look.keep.width == size.width, "the forgiving area is wider than the corner that opens it")
    }
}

private func testHoldToQuit() {
    let clock = FakeClock(), hold = HoldToQuit(after: clock.after)
    var quits = 0
    let quit = { quits += 1 }
    hold.press(inside: true, then: quit); hold.release(); clock.pass(5)
    expectEqual(quits, 0, "a click does nothing")
    hold.press(inside: true, then: quit); clock.pass(0.95)
    expectTrue(hold.holding, "the ring is running")
    hold.release(); clock.pass(5)
    expectEqual(quits, 0, "letting go early does nothing")
    hold.press(inside: true, then: quit); clock.pass(0.5); hold.press(inside: false, then: quit)
    expectFalse(hold.holding, "sliding off stops the ring")
    hold.press(inside: true, then: quit); clock.pass(5)
    expectEqual(quits, 0, "sliding back on needs a new press")
    hold.release()
    hold.press(inside: true, then: quit); hold.press(inside: true, then: quit); clock.pass(1.01)
    expectEqual(quits, 1, "holding one second quits")
    hold.press(inside: true, then: quit); clock.pass(5)
    expectEqual(quits, 1, "and only once per press")
}

private func testTimeMerge() {
    for profile in BoardProfile.allCases {
        for page in BoardLayout.official(.auto, profile: profile).pages where page.role != .music {
            expectTrue(TimeMerge.pair(page) != nil, "the official \(profile) \(page.id) page has one time card")
        }
    }
    let layout = BoardLayout.official(.auto, profile: .ultrawide), canvas = BoardCanvas.classicSize
    var page = layout.pages[1]; page.trackMode = .grid
    let engine = MagneticGridEngine(grid: layout.grid, canvas: canvas).fitted(page), plain = MagneticGridEngine(grid: layout.grid, canvas: canvas)
    expectEqual(TimeMerge(page, engine)?.rect, CGRect(x: 24, y: 24, width: 344, height: 480), "on the grid the time card sits where the original page has it")
    let cards = page.widgets.filter { $0.kind == .quotaProvider }.map { engine.frame($0.slot) }
    expectEqual(cards.first?.minX, Stage.cardsX, "the first card starts at the same place")
    expectEqual(cards.last?.maxX, Stage.cardsRight, "and the last one ends at the margin")
    for w in page.widgets { expectEqual(engine.snap(origin: engine.frame(w.slot).origin, keeping: w.slot), w.slot, "dropping a widget where it is keeps its slot") }
    page.widgets[1].config.align = .center
    expectTrue(TimeMerge.pair(page) == nil, "a centered clock is its own widget")
    expectEqual(plain.fitted(page).frame(page.widgets[2].slot), plain.frame(page.widgets[2].slot), "and then the columns stay even")
    page.widgets[1].config.align = .leading; page.widgets[0].config.customTitle = "Mine"
    expectTrue(TimeMerge.pair(page) == nil, "so is a status widget with its own title")
}

// MARK: 金额在每种状态下怎么写（真统计端数完的结果 → 界面数据 → 各处）

private let spendNow = Fixtures.now
/// 某家在几天前花了多少。
private func spent(_ provider: CostProvider, _ usd: Double, _ daysAgo: Int = 0, account: String? = nil) -> CostRow {
    CostRow(day: CostParse.dayKey(spendNow.addingTimeInterval(-86_400 * Double(daysAgo))), provider: provider, model: "m", output: 1, usd: usd, requests: 1, accountID: account)
}
/// `unpriced`：今天有几条 Claude 的用量没有价格。
private func ledger(_ rows: [CostRow], unpriced: Int = 0) -> CostStore.Cache {
    var cache = CostStore.Cache()
    guard !rows.isEmpty || unpriced > 0 else { return cache }
    var file = CostStore.FileState(size: 1, mtime: 1, parsed: 1, rows: rows, sourceRoot: "/fixture/projects")
    if unpriced > 0 { file.spend.missing = ["unknown": [CostParse.dayKey(spendNow): unpriced]] }
    cache.files["/fixture/a.jsonl"] = file
    return cache
}
private func settle(_ store: CostStore, _ rows: [CostRow], unpriced: Int = 0, unread: Set<CostProvider> = []) {
    let scan = CostStore.ScanResult(cache: ledger(rows, unpriced: unpriced), dirty: false, incompleteRoots: Set(unread.map { "/fixture/\($0.rawValue)" }),
                                    unread: unread, day: CostParse.dayKey(spendNow), finished: true)
    expectTrue(store.applyScanResult(scan, generation: 0, expectedTimeZone: CostParse.timeZone.identifier, now: spendNow), "the scan result is accepted")
}

/// 副屏上会遇到的每一种情况，各用一个新的统计端。
@MainActor private enum SpendCase: CaseIterable {
    case counting, finished, zero, unread, unpriced, none
    var store: CostStore {
        let store = testCostStore()
        switch self {
        case .counting: break
        case .finished: settle(store, [spent(.claude, 12), spent(.codex, 8, 1), spent(.claude, 10, 8)])
        case .zero: settle(store, [spent(.claude, 9, 20)])
        case .unread: settle(store, [spent(.claude, 12), spent(.claude, 10, 8)], unread: [.codex])
        case .unpriced: settle(store, [spent(.claude, 12, 1), spent(.claude, 10, 8)], unpriced: 3)
        case .none: settle(store, [])
        }
        return store
    }
    /// 「今天」写多少；nil 是不写。
    var today: Double? { self == .finished ? 12 : self == .zero ? 0 : nil }
}

private func merged(_ role: BoardPageRole, _ vm: CostVM) -> TimeCardInfo {
    let layout = BoardLayout.official(.auto, profile: .ultrawide)
    var page = layout.pages.first { $0.role == role }!; page.trackMode = .grid
    let engine = MagneticGridEngine(grid: layout.grid, canvas: BoardCanvas.classicSize).fitted(page)
    return GridBoardView(page: page, engine: engine, data: BoardRenderData(now: spendNow, quota: { _ in QuotaVM() }, cost: { _ in vm })).timeInfo(TimeMerge(page, engine)!)
}

/// 时间卡四处（两页 × 原版页和网格页）同一条规则，提示也对；整页的那段话两种页面一样。
@MainActor private func testSpendStates() {
    for state in SpendCase.allCases {
        let store = state.store
        for period in CostPeriod.allCases {
            let vm = CostVM.make(store.result(at: spendNow), period: period, now: spendNow)
            for (place, info) in [("Spend", TimeCardInfo.spend(vm)), ("Usage", .usage(QuotaVM(), spend: vm)), ("grid Spend", merged(.cost, vm)), ("grid Usage", merged(.quota, vm))] {
                expectEqual(info.today, state.today, "\(state) \(period): \(place) time card")
                expectEqual(info.counting, state == .counting, "\(state): \(place) says counting only before the first result")
                expectEqual(info.showToday, state == .counting || state.today != nil, "\(state): \(place) has a today row only with something to say")
            }
            expectEqual(TimeCardInfo.spend(vm).note, state == .finished ? .change(100) : nil, "\(state): compared only when both weeks are complete")
            let notice: NoticeSpec? = state == .counting ? .counting : state == .none ? .noRecords : nil
            expectEqual(vm.notice, notice, "\(state): the page's notice")
            let page = BoardLayout.official(.auto, profile: .ultrawide).pages.first { $0.role == .cost }!
            expectEqual(page.settled(data: BoardRenderData(now: spendNow, quota: { _ in QuotaVM() }, cost: { _ in vm }), canvas: BoardCanvas.classicSize).notice?.spec, notice, "\(state): and on the grid")
        }
    }
    expectTrue(NoticeSpec.counting.why == nil && NoticeSpec.counting.action == nil, "counting says nothing but 「正在统计」")
    expectEqual(NoticeSpec.noRecords.action, .hide(.cost), "no records offers to hide the page")

    // 例行重扫：什么都不变；过了零点：回到「正在统计」。
    let store = SpendCase.finished.store, before = store.result(at: spendNow)
    store.restoreCache(.init()); store.rescan()
    expectTrue(store.scanInFlight && store.result(at: spendNow) == before, "a routine rescan keeps the finished amounts, unmarked")
    let tomorrow = spendNow.addingTimeInterval(86_400), next = TimeCardInfo.spend(.make(store.result(at: tomorrow), period: .week, now: tomorrow))
    expectTrue(next.counting && next.today == nil && next.note == nil, "a new day counts again")
}

/// 新用户：真的空目录，从统计端一路走到界面。
@MainActor private func testNoRecords() throws {
    let fm = FileManager.default, home = fm.temporaryDirectory.appendingPathComponent("reverie-no-records-\(UUID())").resolvingSymlinksInPath()
    defer { try? fm.removeItem(at: home) }
    try fm.createDirectory(at: home.appendingPathComponent(".claude/projects"), withIntermediateDirectories: true)
    let scan = CostStore.scan(from: .init(), home: home.path, now: spendNow, onDiagnostic: { _ in }), store = testCostStore()
    expectTrue(store.applyScanResult(scan, generation: 0, expectedTimeZone: CostParse.timeZone.identifier, now: spendNow), "an empty folder is counted")
    for period in CostPeriod.allCases {
        let vm = CostVM.make(store.result(at: spendNow), period: period, now: spendNow)
        expectEqual(vm.notice?.title, Copy.p1_t, "the page says there is nothing to count yet")
        expectFalse(TimeCardInfo.spend(vm).showToday || TimeCardInfo.usage(QuotaVM(), spend: vm).showToday, "and no $0 for today")
    }
}

// MARK: 真页面画出来比

/// 没数完一次以前，每种样式、每种大小的消费积木和整页画的都只是「正在统计」那一段。
@MainActor private func testCountingBlocks() {
    let counting = CostVM.make(testCostStore().result(at: spendNow), period: .month, now: spendNow)
    for size in [CGSize(width: 1448, height: 480), CGSize(width: 432, height: 480), CGSize(width: 344, height: 220)] {
        func block(_ view: some View) -> Pixels { draw(view.frame(width: size.width, height: size.height)) }
        func notice(_ spec: NoticeSpec) -> Pixels { block(Notice(spec: spec, compact: true).padding(T.Board.compactInset).frame(maxWidth: .infinity, maxHeight: .infinity)) }
        let only = notice(.counting)
        expectFalse(only.same(notice(.noRecords)), "\(size): counting is not the same as no records")
        for style in CostStyle.allCases {
            expectTrue(block(BoardSpendTotal(vm: counting, showRing: true, size: size, style: style, onPeriod: { _ in })).same(only), "\(size): the \(style) total says only that")
        }
        for style in WidgetCostStyle.allCases {
            expectTrue(block(BoardSpendDetail(vm: counting.only([.codex]), style: style, size: size)).same(only), "\(size): the \(style) breakdown says only that")
        }
    }
    let pages = CostStyle.allCases.map { draw(CostPage(vm: counting, style: $0, onSelectPage: { _ in })) }
    expectTrue(pages.allSatisfy { $0.same(pages[0]) }, "the original page is the same in every style")
}

/// 速览写了自己的标题就不合成时间卡，走另一条路。从设置、统计端到网格页整条真走一遍：
/// 不知道今天花了多少的几种情况画出来完全一样，和真的 $0、「正在统计」都不同。
@MainActor private func testCustomTitle() {
    for size in [CGSize(width: 2304, height: 528), CGSize(width: 1280, height: 720), CGSize(width: 720, height: 1280)] {
        let settings = SettingsStore(backend: MemoryBackend())
        settings.boardTargetSize = size
        settings.selectBoardPage(role: .quota)
        func image(_ state: SpendCase) -> Pixels {
            draw(RootView(settings: settings, music: NowPlayingStore(allowed: []), quota: QuotaStore(snapshot: .init(items: [], generatedAt: spendNow, updatedAt: [:])),
                          cost: state.store, fixedNow: spendNow).frame(width: size.width, height: size.height))
        }
        let card = image(.finished)
        // 和在工作台里改标题一样：改好版面再存。
        var layout = settings.activeBoard
        let page = layout.pages.firstIndex { $0.role == .quota }!, status = layout.pages[page].widgets.firstIndex { $0.kind == .statusOverview }!
        layout.pages[page].trackMode = .grid
        layout.pages[page].widgets[status].config.customTitle = "Mine"
        expectTrue(settings.saveBoard(layout, for: settings.boardCanvas.profile), "\(size): the title is saved")
        expectTrue(settings.activeBoardPage.trackMode == .grid && TimeMerge.pair(settings.activeBoardPage) == nil, "\(size): the page is on the grid and the status widget stands alone")
        let shown = Dictionary(uniqueKeysWithValues: SpendCase.allCases.map { ($0, image($0)) })
        expectFalse(shown[.finished]!.same(card), "\(size): the title is drawn")
        for state in [SpendCase.unread, .unpriced] { expectTrue(shown[state]!.same(shown[.none]!), "\(size): \(state) leaves today out, like no records") }
        for state in [SpendCase.finished, .zero, .counting] { expectFalse(shown[state]!.same(shown[.none]!), "\(size): \(state) is written") }
        expectFalse(shown[.zero]!.same(shown[.counting]!) || shown[.zero]!.same(shown[.finished]!), "\(size): a real $0, counting and an amount all differ")
    }
}

/// 时间卡在每种情况下一样大；「正在统计」换成金额、或整行不出时，时钟和日期不动。
@MainActor private func testSteady() {
    let sizes: [(CGSize, TimeCard.Shape)] = [(CGSize(width: 344, height: 480), .tall), (CGSize(width: 1232, height: 160), .strip), (CGSize(width: 976, height: 150), .blocks), (CGSize(width: 672, height: 200), .double)]
    for (size, shape) in sizes {
        expectEqual(TimeCard.shape(size), shape, "\(size) is the \(shape) card")
        for period in [nil, CostPeriod.week] {
            func card(_ change: (inout TimeCardInfo) -> Void) -> Pixels {
                var info = TimeCardInfo(now: spendNow, date: TimeText.date(spendNow), today: 12.3)
                change(&info)
                return draw(TimeCard(info: info, size: size, period: period).environment(\.timeCardFrame, true))
            }
            let amount = card { _ in }
            let none = card { $0.today = nil }, bottom = none.changed(amount)!.maxY, words = none.changed(card { $0.today = nil; $0.counting = true })!.maxY
            expectTrue((-3...8).contains(words - bottom), "\(shape): 「正在统计」 stands on the amount's baseline (\(words), \(bottom))")
            let clock = amount.changed(card { $0.now = spendNow.addingTimeInterval(3 * 3600 + 25 * 60) })!, date = amount.changed(card { $0.date = nil })!
            for (name, other) in [("counting", card { $0.today = nil; $0.counting = true }), ("no today", none), ("zero", card { $0.today = 0 }), ("another amount", card { $0.today = 1536 })] {
                expectTrue(other.width == Int(size.width) && other.height == Int(size.height), "\(shape): the same size with \(name)")
                let moved = amount.changed(other)!
                expectFalse(moved.intersects(clock) || moved.intersects(date), "\(shape), \(name): the clock and date stay put (\(moved) touches \(clock) or \(date))")
            }
        }
    }
}

/// 设置里的账号金额只来自数完的结果，不写「已计部分」。
@MainActor private func testAccountAmounts() {
    let old = Lang.current; Lang.current = .zh
    defer { Lang.current = old }
    let id = String(repeating: "a", count: 64)
    func label(_ store: CostStore, _ provider: CostProvider = .claude) -> String? {
        let result = store.result(at: spendNow)
        return SpendAccountOptions(accounts: result.map { $0.period(.week).accounts[provider] ?? [] }, selected: "", aliases: [:], unread: result?.unread.contains(provider) == true).labels[""]
    }
    let store = testCostStore()
    expectEqual(label(store), "全部合并 · 正在统计", "first count")
    settle(store, [spent(.claude, 7, account: id)])
    expectEqual(label(store), "全部合并 · $7.00", "finished")
    expectEqual(label(store, .codex), "全部合并 · 本期无记录", "no records for a source")
}

/// 不到一分钱的写法。页面：照两位小数会写成 0.00 的（不到半分钱）才写「<$0.01」；设置的账号列表：不到一分钱就写。
private func testTinyAmounts() {
    let ink = Figure.Ink.flat(.white)
    expectEqual(SpendFigure.make(nil, 40, ink: ink).string, "—", "unknown is written as a dash")
    expectEqual(SpendFigure.ring(nil, 40, ink: ink).string, "—", "in the ring too")
    for (v, whole) in [(0.0, "$0"), (0.0001, "<$0.01"), (0.004999, "<$0.01"), (0.005, "$0.01"), (0.006, "$0.01"), (0.01, "$0.01"), (12.34, "$12.3")] {
        expectEqual(SpendFigure.make(v, 24, ink: ink).string, whole, "\(v): cards, ranking, trend and tiles")
        expectEqual(SpendFigure.make(v, 24, dollar: 0.5, dollarColor: .white, ink: ink).string, whole, "\(v): the large total")
    }
    for v in [0, 4.2, 96.3, 1536] {
        expectEqual(SpendFigure.make(v, 24, dollar: 0.5, dollarColor: T.text2, ink: ink), Figure(amount: v, 24, dollar: 0.5, ink: ink), "\(v): the large total is drawn as before")
        expectEqual(SpendFigure.make(v, 24, ink: ink), Figure(money: v, 24, ink: ink), "\(v): the tile total is drawn as before")
        expectEqual(SpendFigure.ring(v, 24, ink: ink), Figure(Money.bare(v), 24, weight: .heavy, ink: ink), "\(v): the ring total is drawn as before")
    }
    expectEqual([0.004999, 0.005, 12.34].map { SpendFigure.ring($0, 24, ink: ink).string }, ["<$0.01", "0.01", "12.3"], "the total in the ring")
    expectEqual([0.004999, 0.005, 12.34].map(SpendFigure.text), ["<$0.01", "$0.01", "$12.3"], "the model rows")
    expectEqual([0.005, 0.0099, 0.01].map { SpendAccountOptions.amount(Spend(usd: $0)) }, ["<$0.01", "<$0.01", "$0.01"], "the account list in Settings")
}

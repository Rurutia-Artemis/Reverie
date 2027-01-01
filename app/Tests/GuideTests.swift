import AppKit
import Foundation

private func screen(_ id: UInt32, _ uuid: String, _ size: CGSize, primary: Bool = false, builtin: Bool = false) -> DisplayInfo {
    DisplayInfo(id: id, uuid: uuid, name: uuid.uppercased(), frame: CGRect(origin: .zero, size: size), isPrimary: primary, isBuiltin: builtin)
}
private let mainScreen = screen(1, "main", CGSize(width: 2560, height: 1440), primary: true)
private let bar = screen(2, "bar", CGSize(width: 2304, height: 528))
private let portable = screen(3, "portable", CGSize(width: 1920, height: 1080))

func runGuideTests() {
    Lang.current = .zh
    testFreshInstall(); testExistingInstall(); testDisplayMigration(); testUpgrades(); testHiddenPages()
    testDisplayStates(); testLaunchWindows(); testMenu(); testCoveredWindowAction()
    testQuotaNotices(); testSpendNotices(); testSettledPages()
    Lang.current = .zh
    print("GuideTests passed")
}

// MARK: 新装和老安装

private func testFreshInstall() {
    let store = MemoryBackend(systemLanguages: ["en-US", "zh-Hans"])
    let first = SettingsStore(backend: store)
    expectEqual(first.language, .en, "a fresh install on an English Mac starts in English")
    expectTrue(first.needsGuide, "a fresh install gets the guide")
    expectFalse(first.displayAllowed, "no screen is taken before the user picks one")
    expectFalse(first.evictorEnabled, "window moving is off for fresh installs")
    expectFalse(first.cursorFenceEnabled, "the pointer fence stays off for fresh installs")
    expectTrue(first.showsAIPages, "both AI pages start visible")

    // 引导走到一半退出：第二次打开还是新装的样子。
    let again = SettingsStore(backend: store)
    expectTrue(again.needsGuide, "quitting midway resumes the guide")
    expectFalse(again.displayAllowed || again.evictorEnabled, "relaunch does not turn defaults into old-install ones")
    expectEqual(again.language, .en, "the first-launch language is kept")
    again.chooseDisplay("bar", name: "BAR")
    again.finishGuide()
    let done = SettingsStore(backend: store)
    expectFalse(done.needsGuide, "the guide never opens by itself twice")
    expectTrue(done.displayAllowed, "the chosen screen is used from now on")
    expectEqual(done.targetDisplayUUID, "bar", "the chosen screen is remembered")
    expectEqual(done.targetDisplayName, "BAR", "and so is its name")

    for (system, want) in [(["zh-Hant-TW"], Lang.zh), (["yue-Hant-HK"], .zh), (["ja-JP"], .en), ([], .zh)] as [([String], Lang)] {
        expectEqual(Lang.firstLaunch(system: system), want, "first-launch language for \(system)")
    }
}

private func testExistingInstall() {
    // 每一种「装过」的痕迹都算老安装，包括 0.3.0 装了但从没接过副屏的。
    let traces: [(String, Any)] = [("targetDisplayUUID", "bar"), ("currentPage", 1), ("quotaItems", ["claude.weekly"]),
                                   ("welcomeDone", true), ("allowedSources", ["com.apple.Music"])]
    for (key, value) in traces {
        let store = MemoryBackend(systemLanguages: ["en-US"])
        store.set(value, forKey: key)
        let old = SettingsStore(backend: store)
        expectFalse(old.needsGuide, "\(key): an existing install never sees the guide")
        expectTrue(old.displayAllowed, "\(key): an existing install keeps its screen")
        expectTrue(old.evictorEnabled, "\(key): an existing install keeps moving windows")
        expectEqual(old.language, .zh, "\(key): an existing install keeps its language")
    }
    let off = MemoryBackend()
    off.set(false, forKey: "evictorEnabled"); off.set("en", forKey: "language")
    let kept = SettingsStore(backend: off)
    expectFalse(kept.evictorEnabled, "a saved choice wins")
    expectEqual(kept.language, .en, "a saved language wins")
}

/// 旧版换屏的那一次判断只给真正的老安装；新装和用户自己选过的屏绝不被换掉。
private func testDisplayMigration() {
    let ultra = DisplayInfo(id: 9, uuid: "ultra", name: UltrawideMigration.name, frame: CGRect(origin: .zero, size: UltrawideMigration.size), isPrimary: false)
    func reopen(_ store: MemoryBackend) -> SettingsStore { SettingsStore(backend: store) }

    // 新装选了 A，退出，拔掉 A，接上那块带鱼屏。
    let fresh = MemoryBackend(), first = reopen(fresh)
    expectEqual(first.target(in: [mainScreen, portable, ultra]), nil, "a fresh install takes no screen before it is told to")
    first.chooseDisplay("portable", name: "PORTABLE"); first.finishGuide()
    expectEqual(first.target(in: [mainScreen, portable]), portable, "the chosen screen is used")
    for _ in 0..<2 {
        let next = reopen(fresh)
        expectEqual(next.target(in: [mainScreen, ultra]), nil, "another screen is never taken without asking")
        expectEqual(next.targetDisplayUUID, "portable", "and the choice stays")
    }
    expectEqual(reopen(fresh).target(in: [mainScreen, ultra, portable]), portable, "the chosen screen comes back by itself")

    // 早先的 0.4.0 候选版新装：选过屏，但没有结束标记。
    let candidate = MemoryBackend()
    for (key, value) in [("guideDone", true), ("displayAllowed", true), ("targetDisplayUUID", "portable"), ("evictorEnabled", false)] as [(String, Any)] { candidate.set(value, forKey: key) }
    expectEqual(reopen(candidate).target(in: [mainScreen, ultra]), nil, "a fresh install from an earlier candidate is excluded too")

    func old(_ uuid: String?) -> MemoryBackend {
        let store = MemoryBackend(); store.set(1, forKey: "currentPage")
        if let uuid { store.set(uuid, forKey: "targetDisplayUUID") }
        return store
    }
    // 真正的老安装：旧屏不在、恰好一块横条屏，换一次并记住；换过就不再换。
    let gone = old("old-screen"), moved = reopen(gone)
    expectEqual(moved.target(in: [mainScreen, portable]), nil, "an old install waits while the new bar is not there")
    expectEqual(moved.target(in: [mainScreen, ultra]), ultra, "an old install moves to the new bar once")
    expectEqual(reopen(gone).targetDisplayUUID, "ultra", "and remembers it")
    expectFalse(reopen(gone).ultrawideMigrationPending, "the migration is over")
    let present = old("portable")
    expectEqual(reopen(present).target(in: [mainScreen, portable, ultra]), portable, "an old install keeps a screen that is still there")
    expectEqual(reopen(present).target(in: [mainScreen, ultra]), nil, "and is not moved later")
    // 老安装自己选过屏（或选了「自动」），也到此为止。
    for choice in ["portable", nil] as [String?] {
        let store = old("old-screen")
        reopen(store).chooseDisplay(choice, name: nil)
        expectFalse(reopen(store).ultrawideMigrationPending, "an explicit choice ends the migration")
        if choice != nil { expectEqual(reopen(store).target(in: [mainScreen, ultra]), nil, "and is never replaced") }
    }
    // 老安装以前没接过屏，新版自动记住的那块不算旧屏。
    let never = old(nil)
    expectEqual(reopen(never).target(in: [mainScreen, portable]), portable, "an old install still picks its first screen by itself")
    expectEqual(reopen(never).target(in: [mainScreen, ultra]), nil, "a screen remembered by this version is not an old one")
}

/// 新装，以及从 0.2.0、0.3.0 升级：屏、挪窗口、鼠标锁、快捷键只听用户的，启动和认屏不改。
private func testUpgrades() {
    struct Kept: Equatable { var screen: String?, moves: Bool, fence: Bool, keys: Bool }
    func now(_ s: SettingsStore) -> Kept { Kept(screen: s.targetDisplayUUID, moves: s.evictorEnabled, fence: s.cursorFenceEnabled, keys: s.hotKeysEnabled) }
    // 两个旧版启动时自己写下的键；挪窗口那个开关旧版默认开着、没动过就没有键。
    func saved(_ more: [String: Any]) -> MemoryBackend {
        let store = MemoryBackend(systemLanguages: ["en-US"])
        for (key, value) in ["allowedSources": ["com.apple.Music"], "quotaItems": ["claude.weekly"], "prefsCodexExtrasDone": true, "prefsRoundedJapaneseDone": true].merging(more, uniquingKeysWith: { _, new in new }) { store.set(value, forKey: key) }
        return store
    }
    let cases: [(String, MemoryBackend, Kept)] = [
        ("fresh", MemoryBackend(), Kept(screen: nil, moves: false, fence: false, keys: false)),
        ("0.2.0 in use", saved(["targetDisplayUUID": "portable", "ultrawideMigrationDone": true, "currentPage": 1, "cursorFenceEnabled": true, "hotKeysEnabled": true]),
         Kept(screen: "portable", moves: true, fence: true, keys: true)),
        ("0.2.0 turned off by the user", saved(["targetDisplayUUID": "portable", "evictorEnabled": false, "cursorFenceEnabled": false, "hotKeysEnabled": false]),
         Kept(screen: "portable", moves: false, fence: false, keys: false)),
        ("0.3.0 installed new", saved(["targetDisplayUUID": "portable", "welcomeDone": true, "cursorFenceEnabled": false, "hotKeysEnabled": false]),
         Kept(screen: "portable", moves: true, fence: false, keys: false)),
        ("0.3.0 never had a screen", saved(["welcomeDone": true, "cursorFenceEnabled": false, "hotKeysEnabled": false]),
         Kept(screen: nil, moves: true, fence: false, keys: false)),
    ]
    for (name, store, want) in cases {
        for round in 1...3 {
            let settings = SettingsStore(backend: store)
            expectEqual(now(settings), want, "\(name): launch \(round) keeps every choice")
            expectEqual(settings.target(in: [mainScreen]), nil, "\(name): no second screen, nothing shown")
            expectEqual(settings.displayAllowed, name != "fresh", "\(name): only a fresh install waits for 「用这块屏」")
            let menu = AppDelegate(settings: settings).menu(display: .none, target: nil, covered: [])
            expectTrue(!menu.menu.items.isEmpty && now(settings) == want, "\(name): opening the menu changes nothing")
        }
    }
}

private func testHiddenPages() {
    let store = MemoryBackend()
    let settings = SettingsStore(backend: store)
    settings.selectBoardPage(role: .quota)
    settings.hidePage(.quota)
    expectEqual(settings.activeBoard.pages.map(\.role), [.music, .cost], "hiding Usage leaves the other pages")
    expectEqual(settings.activeBoardPage.role, .music, "the screen moves off a hidden page")
    settings.showsAIPages = false
    expectEqual(settings.activeBoard.pages.map(\.role), [.music], "turning the pair off leaves Music")
    expectEqual(SettingsStore(backend: store).activeBoard.pages.map(\.role), [.music], "hidden pages survive a relaunch")
    expectEqual(settings.board.layout(for: .ultrawide).pages.count, 3, "the layout itself is untouched")
    settings.showsAIPages = true
    expectEqual(settings.activeBoard.pages.count, 3, "turning it on brings both back")
    settings.hidePage(.music)
    expectEqual(settings.activeBoard.pages.count, 3, "Music cannot be hidden")
}

// MARK: 副屏情况、窗口、菜单

private func state(_ displays: [DisplayInfo], mirrored: [String] = [], remembered: String? = nil, name: String? = nil) -> DisplayState {
    let target = TargetResolver.resolve(displays: displays, preferredUUID: remembered, preferredName: "")
    return .of(displays: displays, mirrored: mirrored, hasTarget: remembered != nil && target != nil, rememberedUUID: remembered, rememberedName: name)
}

private func testDisplayStates() {
    expectEqual(state([mainScreen, bar], remembered: "bar"), .ready, "the remembered screen is in use")
    expectEqual(state([mainScreen]), .none, "no second screen")
    expectEqual(state([mainScreen], mirrored: ["bar"]), .mirrored, "a mirrored screen is not the same as none")
    expectEqual(state([mainScreen, portable, bar]), .choose(bar), "offers the smallest external screen and waits")
    expectEqual(state([mainScreen], remembered: "bar", name: "BAR"), .gone(name: "BAR"), "the remembered screen is unplugged")
    expectEqual(state([mainScreen], mirrored: ["bar"], remembered: "bar"), .mirrored, "the remembered screen is mirrored")
    expectEqual(state([mainScreen, portable], remembered: "bar", name: "BAR"), .replaced(name: "BAR", by: portable), "another screen is only offered")
    expectEqual(state([mainScreen, portable], remembered: "bar", name: "BAR").title, "「BAR」没接上", "says which screen is missing")
    expectEqual(state([mainScreen, portable], remembered: "bar", name: "BAR").action, "改用「PORTABLE」", "offers the other one by name")
    expectEqual(TargetResolver.resolve(displays: [mainScreen, portable], preferredUUID: "bar", preferredName: ""), nil, "never switches by itself")
    let laptop = screen(4, "laptop", CGSize(width: 1512, height: 982), builtin: true)
    expectEqual(state([mainScreen, laptop]), .none, "the built-in screen is never recommended")
}

private func testLaunchWindows() {
    expectEqual(LaunchWindow.decide(needsGuide: true, hasTarget: false, quiet: false), .guide, "fresh install opens the guide")
    expectEqual(LaunchWindow.decide(needsGuide: false, hasTarget: true, quiet: false), .none, "a working screen needs no window")
    expectEqual(LaunchWindow.decide(needsGuide: false, hasTarget: false, quiet: false), .settings, "no screen opens Settings")
    expectEqual(LaunchWindow.decide(needsGuide: true, hasTarget: false, quiet: true), .none, "login and restart stay quiet")
    expectEqual(LaunchWindow.reopened(needsGuide: false), .settings, "opening the app again shows Settings")
    expectEqual(LaunchWindow.reopened(needsGuide: true), .guide, "or the unfinished guide")
}

private func testMenu() {
    func build(_ display: DisplayState, target: DisplayInfo?, covered: [String] = [], evictor: Bool = false, remembered: Bool = true) -> ([String], Bool) {
        let settings = SettingsStore(backend: MemoryBackend())
        settings.finishGuide(); settings.evictorEnabled = evictor
        if remembered { settings.chooseDisplay("bar", name: "BAR") }
        let built = AppDelegate(settings: settings).menu(display: display, target: target, covered: covered)
        return (built.menu.items.prefix { !$0.isSeparatorItem }.map(\.title), built.alert)
    }
    let clean = build(.ready, target: bar)
    expectEqual(clean.0, ["Music", "Usage", "Spend"], "a fresh menu has no warnings")
    expectFalse(clean.1, "and keeps the normal icon")
    let swapped = build(.replaced(name: "BAR", by: portable), target: nil)
    expectEqual(swapped.0, ["「BAR」没接上", "改用「PORTABLE」"], "the menu offers the other screen")
    expectTrue(swapped.1, "a missing screen shows the triangle")
    expectEqual(build(.mirrored, target: nil).0, ["两块屏现在显示一样的画面", "打开显示器设置"], "mirroring has its own line")
    let covered = build(.ready, target: bar, covered: ["备忘录"])
    expectEqual(covered.0, ["「备忘录」被 Reverie 挡住了", "去设置里打开自动挪窗…"], "covered windows are reported with moving off")
    expectEqual(build(.ready, target: bar, covered: ["备忘录"], evictor: true).0.first, "副屏上有挪不走的窗口，被盖住了：备忘录", "with moving on, only what could not be moved is reported")
    expectTrue(covered.1, "covered windows show the triangle")
    expectFalse(build(.none, target: nil, remembered: false).1, "never having a screen is not an error")
}

/// 有窗口被挡住时点那一项：只打开设置里的那一页，开关、授权、窗口都不动；挪不挪只听设置里的开关。
private func testCoveredWindowAction() {
    let store = MemoryBackend()
    let settings = SettingsStore(backend: store)
    settings.finishGuide(); settings.chooseDisplay("bar", name: "BAR")
    let delegate = AppDelegate(settings: settings)
    var opened: [SettingsPane] = []
    delegate.showPane = { opened.append($0) }
    _ = delegate.menu(display: .ready, target: bar, covered: [])
    // 空边界只数扫描次数，不枚举真实窗口、不接触辅助功能。
    var scans = 0
    let evictor = WindowEvictor(targetBoundsCG: { scans += 1; return nil }, mainVisibleCG: { nil })
    delegate.connect(evictor)
    evictor.update(enabled: settings.evictorEnabled, targetPresent: true)
    expectTrue(evictor.watchOnly, "a fresh install only watches")
    let menu = delegate.menu(display: .ready, target: bar, covered: ["备忘录"]).menu
    guard let item = menu.items.first(where: { $0.title == Copy.a1_b }), let action = item.action, let target = item.target as? NSObject else {
        expectTrue(false, "the menu offers the setting"); return
    }
    let saved = store.object(forKey: "evictorEnabled") as? Bool, trusted = delegate.app.axTrusted, before = scans
    target.perform(action, with: item)
    expectEqual(opened, [.screen], "the action opens Display & System and nothing else")
    expectFalse(settings.evictorEnabled, "the setting is untouched")
    expectEqual(store.object(forKey: "evictorEnabled") as? Bool, saved, "nothing is saved")
    expectFalse(SettingsStore(backend: store).evictorEnabled, "and moving is still off after reloading")
    expectFalse(delegate.app.axAsked, "no permission is requested")
    expectEqual(delegate.app.axTrusted, trusted, "the permission state is unchanged")
    expectTrue(evictor.isRunning && evictor.watchOnly, "windows are still only watched")
    expectEqual(scans, before, "the action does not even look at windows")

    settings.evictorEnabled = true
    expectTrue(evictor.isRunning && !evictor.watchOnly, "the switch in Settings starts moving")
    expectTrue(SettingsStore(backend: store).evictorEnabled, "and is saved")
    settings.evictorEnabled = false
    expectTrue(evictor.isRunning && evictor.watchOnly, "switching it off goes back to watching")
    expectFalse(SettingsStore(backend: store).evictorEnabled, "and that is saved too")
    evictor.stop()
}

// MARK: 额度和消费的空状态

private let when = Date(timeIntervalSince1970: 1_798_765_680)
private func item(_ id: String, _ provider: QuotaProvider) -> QuotaItem {
    QuotaItem(id: id, provider: provider, title: id, value: .percent(usedPercent: 20, windowMinutes: 10080, resetsAt: when.addingTimeInterval(9000)))
}
private func limits(_ problems: [QuotaProvider: QuotaProblem], items: [QuotaItem] = [], selected: [String] = SettingsStore.defaultQuota) -> QuotaVM {
    var snapshot = QuotaSnapshot(items: items, generatedAt: when, updatedAt: Dictionary(items.map { ($0.provider, when) }, uniquingKeysWith: { a, _ in a }))
    snapshot.problems = problems
    return QuotaStore(snapshot: snapshot).vm(selected: selected, titles: [:], showUsed: false, now: when)
}

private func testQuotaNotices() {
    let none = limits([.claude: .cliMissing, .codex: .cliMissing, .antigravity: .cliMissing])
    expectEqual(none.notice?.action, .hide(.quota), "nothing installed offers to hide the page")
    if case .unavailable = none.status {} else { expectTrue(false, "the remote side still hears unavailable") }

    let mixed = limits([.codex: .notLoggedIn, .antigravity: .cliMissing], items: [item("claude.weekly", .claude)])
    expectEqual(mixed.notice, nil, "one working tool keeps the page")
    expectEqual(mixed.cardNotices.mapValues(\.action), ["Codex": .signIn(.codex)], "the signed-out tool has its own card")
    expectEqual(mixed.missing, [.antigravity], "the missing tool has no card")
    expectFalse(mixed.cards.contains { $0.provider == "Antigravity" }, "and no placeholder")

    let out = limits([.claude: .notLoggedIn, .codex: .notLoggedIn, .antigravity: .notLoggedIn])
    expectEqual(out.notice, nil, "all signed out is three cards, not one page")
    expectEqual(out.cardNotices.count, 3, "each with its own sign-in button")

    let failed = limits([.claude: .failed("x"), .codex: .failed("x"), .antigravity: .cliMissing])
    expectEqual(failed.notice?.action, .retry, "a failed read offers to retry")
    expectEqual(failed.notice?.kind, .fail, "and looks different from reading")
    expectEqual(QuotaStore().vm(selected: SettingsStore.defaultQuota, titles: [:], showUsed: false, now: when).notice?.kind, .wait, "reading is a wait")
    expectEqual(limits([:], items: [item("claude.weekly", .claude)], selected: []).notice?.action, .choose, "nothing selected leads to Settings")
}

private func testSpendNotices() {
    var vm = CostVM()
    expectEqual(vm.notice?.action, .hide(.cost), "no records offers to hide the page")
    vm.scanning = true
    expectEqual(vm.notice?.kind, .wait, "counting is a wait")
    vm.scanning = false; vm.unreadSources = [.claude]
    expectEqual(vm.notice?.action, .recount, "unread records offer a recount")
    vm = Fixtures.cost(month: false)
    expectEqual(vm.notice, nil, "a finished count has no notice")
    vm.unreadSources = [.codex]
    expectEqual(vm.notice, nil, "amounts that could be read stay on the page, marked")
}

private func testSettledPages() {
    for (size, one) in [(CGSize(width: 1280, height: 720), GridSlot(col: 0, row: 1, colSpan: 6, rowSpan: 3)),
                        (CGSize(width: 720, height: 1280), GridSlot(col: 0, row: 1, colSpan: 2, rowSpan: 4))] {
        let canvas = BoardCanvas(screen: size)
        let layout = BoardLayout.official(.auto, profile: canvas.profile), page = layout.pages.first { $0.role == .quota }!
        func settle(_ page: BoardPage, _ vm: QuotaVM) -> (page: BoardPage, notice: BoardNotice?) {
            page.settled(data: BoardRenderData(now: when, quota: { _ in vm }, cost: { _ in CostVM() }), canvas: canvas.size)
        }
        func cards(_ page: BoardPage) -> [GridSlot] { page.widgets.filter { $0.kind == .quotaProvider }.map(\.slot) }
        let all = limits([:], items: [item("claude.weekly", .claude), item("codex.weekly", .codex), item("antigravity.weekly", .antigravity)])
        expectEqual(settle(page, all).page, page, "\(size): everything installed changes nothing")
        let only = limits([.codex: .cliMissing, .antigravity: .cliMissing], items: [item("claude.weekly", .claude)])
        expectEqual(cards(settle(page, only).page), [one], "\(size): one tool fills the area")
        let empty = settle(page, limits([.claude: .cliMissing, .codex: .cliMissing, .antigravity: .cliMissing]))
        expectEqual(empty.notice?.slot, one, "\(size): the notice takes the whole card area")
        expectEqual(empty.page.widgets.map(\.kind), [.statusOverview, .clock], "\(size): title and clock stay")
        var edited = page; edited.widgets.removeLast()
        expectEqual(settle(edited, only).page, edited, "\(size): a page the user arranged is left alone")
    }
}

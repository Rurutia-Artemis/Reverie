import SwiftUI
import AppKit
import Combine
import ApplicationServices

final class AppDelegate: NSObject, NSApplicationDelegate, NSMenuDelegate {
    let settings: SettingsStore
    private var remote: RemoteStateBridge?
    lazy var music = NowPlayingStore(allowed: settings.allowedSources)
    let quota = QuotaStore()
    let cost = CostStore()
    let app = AppModel()

    private var panel: SubscreenPanel!
    private var machine = WindowStateMachine()
    private var target: DisplayInfo?
    private var evictor: WindowEvictor?
    private var statusItem: NSStatusItem?
    private let settingsWindow = SettingsWindowController()
    private let guideWindow = GuideWindowController()
    /// 被 Reverie 盖住的窗口各是哪个应用的。
    private var covered: [String] = []
    private let fence = CursorFence()
    private var hotKeys: [HotKey] = []
    private let spectrum = AudioSpectrum(bars: 44)
    private var observers: [NSObjectProtocol] = []
    private var monitors: [Any] = []
    private var bag = Set<AnyCancellable>()
    private var selfCheck: Timer?
    private var memoryTimer: Timer?
    private var memoryNote: String?
    private var memoryLoggedAt = Date.distantPast
    private var memoryLogged = false
    private var swipeX: CGFloat = 0
    private var sigterm: DispatchSourceSignal?
    private var appearanceObservation: NSKeyValueObservation?
    private var autoSwitchedToQuota = false
    private let edgeGuard = DockEdgeGuardView()
    private let hoverZone = HoverZoneView()
    private let chrome = ChromeState()

    init(settings: SettingsStore = SettingsStore()) { self.settings = settings }

    func applicationDidFinishLaunching(_ n: Notification) {
        let env = ProcessInfo.processInfo.environment
        if let out = env["REVERIE_SNAPSHOT"] { liveSnapshot(to: out, env: env); return }

        // 收到 SIGTERM（部署脚本、launchctl bootout）时走正常退出，停掉 stream 子进程。
        signal(SIGTERM, SIG_IGN)
        let term = DispatchSource.makeSignalSource(signal: SIGTERM, queue: .main)
        term.setEventHandler { NSApp.terminate(nil) }
        term.resume()
        sigterm = term

        guard SingleInstance.acquire() else {
            NSLog("Reverie 已在运行，这个副本退出")
            exit(0)
        }

        panel = SubscreenPanel()
        panel.contentView = FirstMouseHostingView(rootView: RootView(settings: settings, music: music, quota: quota, cost: cost, spectrum: spectrum,
                                                                     openSettings: { [weak self] in self?.openSettings() },
                                                                     openUsageSettings: { [weak self] in self?.openPane(.quota) },
                                                                     quit: { NSApp.terminate(nil) },
                                                                     chrome: chrome))
        if let host = panel.contentView {
            edgeGuard.frame = host.bounds
            edgeGuard.autoresizingMask = [.width, .height]
            edgeGuard.targetBoundsCG = { [weak self] in self?.target.map { CGDisplayBounds($0.id) } }
            edgeGuard.isActive = { [weak self] in self?.settings.evictorEnabled ?? false }
            host.addSubview(edgeGuard)
            hoverZone.frame = host.bounds
            hoverZone.autoresizingMask = [.width, .height]
            hoverZone.onChange = { [weak self] on in self?.chrome.visible = on }
            hoverZone.onMove = { [weak self] p in self?.chrome.pointer.at = p }
            host.addSubview(hoverZone)
        }
        music.start()
        quota.onItemsSeen = { [weak self] items in self?.mergeSeen(items) }
        quota.setInterval(minutes: settings.quotaRefreshMinutes)
        quota.setExtraProviders(settings.enabledExtraProviders)
        quota.extraPlanLabels = settings.extraPlanLabels
        quota.start()
        cost.setSpendAccounts(settings.spendAccounts)
        cost.setSpendFolders(settings.spendFolders)
        cost.start()

        app.repin = { [weak self] in self?.send(.repin) }
        app.displaysChanged = { [weak self] in self?.refreshTarget() }
        app.showGuide = { [weak self] in self?.openGuide() }
        installStatusItem()
        installEvictor()
        installObservers()
        refreshTarget()

        selfCheck = Timer.scheduledTimer(withTimeInterval: 2, repeats: true) { [weak self] _ in self?.runSelfCheck() }
        refreshHotKeys()

        // 「跟随系统」背景：系统切深色 / 浅色时跟着换。
        settings.systemIsDark = Self.systemIsDark()
        appearanceObservation = NSApp.observe(\.effectiveAppearance) { [weak self] _, _ in
            DispatchQueue.main.async { self?.settings.systemIsDark = Self.systemIsDark() }
        }
        // 律动条只在用户显式选了真实频谱、在音乐页且正在放歌时才听（歌词为空时不触发系统录音）。
        Publishers.Merge(
            music.$state.map { _ in () },
            settings.objectWillChange.map { _ in () }
        )
        .receive(on: RunLoop.main)
        .map { [weak self] _ in self?.spectrumSource() }
        .removeDuplicates()
        .sink { [weak self] bundle in self?.spectrum.listen(to: bundle) }
        .store(in: &bag)
        settings.$cursorFenceEnabled.dropFirst().sink { [weak self] _ in
            DispatchQueue.main.async { self?.refreshFence(); self?.updateStatusIcon() }
        }.store(in: &bag)
        Publishers.Merge3(
            settings.$hotKeysEnabled.dropFirst().map { _ in () },
            settings.$hotKeyModifier.dropFirst().map { _ in () },
            settings.$hotKeyKeys.dropFirst().map { _ in () }
        ).sink { [weak self] _ in
            DispatchQueue.main.async { self?.refreshHotKeys() }
        }.store(in: &bag)
        settings.$allowedSources.dropFirst().sink { [weak self] in self?.music.setAllowed($0) }.store(in: &bag)
        quota.$snapshot.receive(on: RunLoop.main).sink { [weak self] _ in self?.updateStatusIcon() }.store(in: &bag)
        settings.$quotaRefreshMinutes.dropFirst().sink { [weak self] m in self?.quota.setInterval(minutes: m) }.store(in: &bag)
        settings.$enabledExtraProviders.dropFirst().sink { [weak self] in self?.quota.setExtraProviders($0) }.store(in: &bag)
        settings.$extraPlanLabels.dropFirst().sink { [weak self] in self?.quota.extraPlanLabels = $0 }.store(in: &bag)
        // 没在放歌时自动翻到额度页（设置里打开才生效）；又开始放歌时翻回来，只翻回自己翻过去的那次。
        music.$state.map { $0 == .idle }.removeDuplicates()
            .debounce(for: .seconds(8), scheduler: RunLoop.main)
            .sink { [weak self] idle in self?.idleChanged(idle) }.store(in: &bag)
        // 翻到额度页时数据旧了就马上取一次。
        settings.objectWillChange.receive(on: RunLoop.main)
            .compactMap { [weak self] _ in self?.settings.activeBoardPage }
            .removeDuplicates()
            .sink { [weak self] page in
                if page.widgets.contains(where: { $0.kind == .quotaProvider }) { self?.quota.refreshIfOld() }
                if page.widgets.contains(where: { $0.kind == .costOverview || $0.kind == .costDetail }) { self?.cost.rescanIfOld() }
            }.store(in: &bag)
        settings.$coverTint.dropFirst().sink { [weak self] _ in DispatchQueue.main.async { self?.music.rebuildBackdrop() } }.store(in: &bag)
        settings.$spendAccounts.dropFirst().sink { [weak self] in self?.cost.setSpendAccounts($0) }.store(in: &bag)
        settings.$spendFolders.dropFirst().sink { [weak self] in self?.cost.setSpendFolders($0) }.store(in: &bag)
        quota.planOverrides = [.claude: settings.claudePlanLabel, .codex: settings.codexPlanLabel, .antigravity: settings.antigravityPlanLabel]
        settings.$antigravityPlanLabel.dropFirst().sink { [weak self] v in self?.quota.planOverrides[.antigravity] = v }.store(in: &bag)
        settings.$claudePlanLabel.dropFirst().sink { [weak self] v in self?.quota.planOverrides[.claude] = v }.store(in: &bag)
        settings.$codexPlanLabel.dropFirst().sink { [weak self] v in self?.quota.planOverrides[.codex] = v }.store(in: &bag)
        // 换语言：额度项名字是取数时写进去的，马上重取一次换成新语言。
        settings.$language.dropFirst().sink { [weak self] lang in self?.quota.languageChanged(lang) }.store(in: &bag)
        settings.$targetDisplayUUID.dropFirst().sink { [weak self] _ in DispatchQueue.main.async { self?.refreshTarget() } }.store(in: &bag)
        remote = RemoteStateBridge(settings: settings, music: music, quota: quota, cost: cost)
        app.remoteServer = remote?.server
        settings.$weatherPlace.sink { WeatherStore.shared.use($0) }.store(in: &bag)
        settings.$autoCheckUpdates.sink { UpdateChecker.shared.setAutomatic($0) }.store(in: &bag)
        app.loginItemChecked = { [weak self] blocked in if !blocked { self?.settings.loginNoticeSeen = false } }
        app.refreshSystemState()
        if env["REVERIE_SETTINGS"] != nil { openSettings() }
        else { open(LaunchWindow.decide(needsGuide: settings.needsGuide, hasTarget: target != nil, quiet: Self.launchedQuietly(env))) }
        let t = Timer(timeInterval: 60, repeats: true) { [weak self] _ in self?.checkMemory() }
        RunLoop.main.add(t, forMode: .common)       // 菜单开着时也照样量
        memoryTimer = t
    }

    /// 内存看门狗（MemoryWatch）：每小时记一行占用；偏高时记日志并在菜单栏提示；
    /// 超过上限就正常收尾后以非零码退出，由 launchd 重新拉起，绝不让它吃光整台机器的内存。
    private func checkMemory() {
        guard let mb = MemoryWatch.footprintMB() else { return }
        let scan = cost.scanInFlight ? "（消费正在统计）" : ""
        let now = Date()
        if now.timeIntervalSince(memoryLoggedAt) >= 3600 {
            memoryLoggedAt = now
            MemoryWatch.log("占用 \(mb) MB\(scan)")
        }
        switch MemoryWatch.verdict(mb: mb) {
        case .ok:
            if memoryNote != nil { MemoryWatch.log("回落到 \(mb) MB"); memoryNote = nil; updateStatusIcon() }
        case .high:
            if memoryNote == nil { memoryLogged = MemoryWatch.log("偏高 \(mb) MB\(scan)") }
            memoryNote = L("Reverie 内存偏高：\(mb) MB", "Reverie memory high: \(mb) MB") + (memoryLogged ? L("（已记日志）", " (logged)") : L("（日志写不进去）", " (log write failed)"))
            updateStatusIcon()
        case .restart:
            MemoryWatch.log("超过 \(MemoryWatch.restartMB) MB（\(mb) MB）\(scan)，自动重启")
            restartForMemory()
        }
    }

    /// launchd 拉起的：非零退出由 launchd 重启。手动打开的：先叫一个延时 2 秒的 open 再退出（等单实例锁放开）。
    private func restartForMemory() {
        applicationWillTerminate(Notification(name: NSApplication.willTerminateNotification))
        if !MemoryWatch.managedByLaunchd(ProcessInfo.processInfo.environment) {
            let p = Process()
            p.executableURL = URL(fileURLWithPath: "/bin/sh")
            p.arguments = ["-c", "sleep 2; /usr/bin/open -n \"$0\" --args --quiet", Bundle.main.bundlePath]
            try? p.run()
        }
        exit(MemoryWatch.restartExitCode)
    }

    func applicationWillTerminate(_ notification: Notification) {
        remote?.stop()
        music.stop()
        quota.stop()
        cost.stop()
        evictor?.stop()
    }

    /// 从系统设置改完登录项或授权回来，设置页马上跟上。
    func applicationDidBecomeActive(_ notification: Notification) { app.refreshSystemState() }

    /// 已经在运行时又打开一次：没有 Dock 图标，用户多半是在找设置。
    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows: Bool) -> Bool {
        open(.reopened(needsGuide: settings.needsGuide))
        return false
    }

    /// 不是用户亲手打开的：launchd 拉起、登录项、内存偏高后的自动重启。
    private static func launchedQuietly(_ env: [String: String]) -> Bool {
        if MemoryWatch.managedByLaunchd(env) || CommandLine.arguments.contains("--quiet") { return true }
        guard let event = NSAppleEventManager.shared().currentAppleEvent, event.eventID == AEEventID(kAEOpenApplication) else { return false }
        return event.paramDescriptor(forKeyword: AEKeyword(keyAEPropData))?.enumCodeValue == OSType(keyAELaunchedAsLogInItem)
    }

    private func open(_ window: LaunchWindow) {
        switch window {
        case .guide: openGuide()
        case .settings: if target == nil { openPane(.screen) } else { openSettings() }
        case .none: break
        }
    }

    // MARK: 窗口状态

    /// 副屏拔掉后面板只是藏起来，页面还在：电脑状态和天气跟着停，接回来再继续。
    private func setFeeds(onScreen: Bool) {
        MainActor.assumeIsolated {
            SystemMonitor.shared.onScreen = onScreen
            WeatherStore.shared.onScreen = onScreen
        }
    }

    private func send(_ e: WindowEvent) {
        for a in machine.handle(e) {
            switch a {
            case .show(let frame):
                panel.setFrame(frame, display: true)
                panel.level = NSWindow.Level(rawValue: Int(CGShieldingWindowLevel()))
                panel.orderFrontRegardless()
                setFeeds(onScreen: true)
            case .hide:
                panel.orderOut(nil)
                setFeeds(onScreen: false)
            case .status(let s):
                app.status = s
                updateStatusIcon()
            }
        }
    }

    private func refreshTarget() {
        let displays = Displays.all()
        app.displays = displays
        let t = settings.target(in: displays, preferredName: Config.targetScreenName)
        target = t
        if let t { settings.targetDisplayName = t.name } else { covered = [] }
        app.displayState = DisplayState.of(displays: displays, mirrored: Displays.mirrored(), hasTarget: t != nil,
                                           rememberedUUID: settings.targetDisplayUUID, rememberedName: settings.targetDisplayName)
        if t == nil { spectrum.listen(to: nil) }
        if settings.boardTargetSize != t?.frame.size { settings.boardTargetSize = t?.frame.size }
        app.targetName = t?.name
        send(.displaysChanged(target: t))
        evictor?.update(enabled: settings.evictorEnabled, targetPresent: t != nil)
        edgeGuard.refresh()
        refreshFence()
    }

    /// 鼠标锁按设置开关控制；目标屏不在或开关关闭时不锁；无辅助功能授权时在菜单提示。
    private func refreshFence() {
        fence.update(displayID: settings.cursorFenceEnabled ? target?.id : nil)
    }

    private func refreshHotKeys() {
        // 先清空并释放旧热键（注销 Carbon 注册与回调），再注册新组合，避免同 ID 释放顺序覆盖新回调。
        hotKeys = []
        guard settings.hotKeysEnabled else { return }
        let mod = settings.hotKeyModifier
        let keys = settings.hotKeyKeys
        hotKeys = [
            HotKey(key: keys.previousKeyCode, modifier: mod, id: 2) { [weak self] in self?.turnPage(-1) },
            HotKey(key: keys.nextKeyCode, modifier: mod, id: 3) { [weak self] in self?.turnPage(1) },
        ].compactMap { $0 }
    }

    private func scheduleReposition() {
        for delay in [0.1, 0.8, 2.0, 4.0] {
            DispatchQueue.main.asyncAfter(deadline: .now() + delay) { [weak self] in self?.refreshTarget() }
        }
    }

    private func runSelfCheck() {
        defer { checkTrust() }
        guard case .takeover(let f) = machine.mode else { return }
        send(.selfCheck(frameOK: panel.frame == f, visible: panel.isVisible && panel.occlusionState.contains(.visible)))
    }

    private func checkTrust() {
        let trusted = AXIsProcessTrusted()
        if trusted != app.axTrusted { app.axTrusted = trusted; updateStatusIcon(); refreshFence() }   // 授权后不用重新开关，锁就生效
    }

    private func installObservers() {
        observers.append(NotificationCenter.default.addObserver(forName: NSApplication.didChangeScreenParametersNotification,
                                                                object: nil, queue: .main) { [weak self] _ in self?.scheduleReposition() })
        let ws = NSWorkspace.shared.notificationCenter
        for name in [NSWorkspace.didWakeNotification, NSWorkspace.screensDidWakeNotification] {
            observers.append(ws.addObserver(forName: name, object: nil, queue: .main) { [weak self] _ in MotionGate.woke(); self?.scheduleReposition() })
        }
        MotionGate.woke()       // 刚打开也一样：缓存先画，第一轮刷新到了直接换
        // 副屏上两指横滑翻页。
        if let m = NSEvent.addLocalMonitorForEvents(matching: .scrollWheel, handler: { [weak self] e in
            guard let self, e.window === self.panel, e.hasPreciseScrollingDeltas else { return e }
            if e.phase == .began { self.swipeX = 0 }
            self.swipeX += e.scrollingDeltaX
            if abs(self.swipeX) > 80 {
                self.turnPage(self.swipeX < 0 ? 1 : -1)
                self.swipeX = 0
            }
            if e.phase == .ended || e.phase == .cancelled { self.swipeX = 0 }
            return e
        }) { monitors.append(m) }
    }

    private func installEvictor() {
        let ev = WindowEvictor(targetBoundsCG: { [weak self] in
            guard let id = self?.target?.id else { return nil }
            return CGDisplayBounds(id)
        }, mainVisibleCG: { Displays.primaryVisibleCG() })
        connect(ev)
    }

    /// 把挪窗口接到菜单提示和设置开关上；测试走同一段，不碰真窗口。
    func connect(_ ev: WindowEvictor) {
        ev.onStuckChanged = { [weak self] stuck in
            var names: [String] = []
            for s in stuck where !names.contains(s.appName) { names.append(s.appName) }
            guard let self else { return }
            self.covered = names
            self.send(.stuckChanged(apps: names, managed: self.settings.evictorEnabled))
        }
        evictor = ev
        // @Published 在写回前通知，直接用新值停扫，不能再读设置里的旧值。
        settings.$evictorEnabled.dropFirst().sink { [weak self] on in
            self?.evictor?.update(enabled: on, targetPresent: self?.target != nil)
            DispatchQueue.main.async { self?.updateStatusIcon() }
        }.store(in: &bag)
    }

    private func spectrumSource() -> String? {
        guard target != nil, case .track(let track) = music.state, track.playing else { return nil }
        let page = settings.activeBoardPage
        let globalVisualizer = SpectrumPolicy.shouldCapture(explicitVisualizer: settings.musicRight == .visualizer)
        let needsSpectrum = page.widgets.contains { widget in
            guard widget.kind == .musicLyrics else { return false }
            return widget.config.displayMode == .spectrum || (widget.config.displayMode == .followGlobal && globalVisualizer)
        }
        return needsSpectrum ? track.sourceBundleID : nil
    }

    private func idleChanged(_ idle: Bool) {
        guard settings.idleShowsQuota, settings.activeBoard.pages.contains(where: { $0.role == .quota }) else {
            autoSwitchedToQuota = false
            return
        }
        let role = settings.activeBoardPage.role
        if idle, role == .music {
            autoSwitchedToQuota = true
            withAnimation(.easeOut(duration: 0.25)) { settings.selectBoardPage(role: .quota) }
        } else if !idle, autoSwitchedToQuota {
            autoSwitchedToQuota = false
            if role == .quota { withAnimation(.easeOut(duration: 0.25)) { settings.selectBoardPage(role: .music) } }
        }
    }

    /// 菜单栏图标：和应用图标一样的「海上日落」线稿（模板图，跟着菜单栏深浅变色）。
    static let menuBarGlyph: NSImage = {
        let img = NSImage(size: NSSize(width: 18, height: 18), flipped: false) { r in
            NSColor.black.set()
            // 半个太阳落在海平线上
            let sun = NSBezierPath()
            sun.appendArc(withCenter: NSPoint(x: 9, y: 8.2), radius: 5.2, startAngle: 0, endAngle: 180)
            sun.close()
            sun.fill()
            // 海平线和两道倒影
            for (y, w) in [(6.4, 16.0), (3.9, 9.0), (1.6, 4.5)] as [(CGFloat, CGFloat)] {
                let line = NSBezierPath(roundedRect: NSRect(x: 9 - w / 2, y: y - 0.8, width: w, height: 1.6), xRadius: 0.8, yRadius: 0.8)
                line.fill()
            }
            return true
        }
        img.accessibilityDescription = "Reverie"
        return img
    }()

    private static func systemIsDark() -> Bool {
        NSApp.effectiveAppearance.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua
    }

    // MARK: 页面


    private func mergeSeen(_ items: [QuotaItem]) {
        let selected = QuotaSelection.autoSelectingNewProviders(settings.quotaSelected, seen: settings.quotaSeen, items: items)
        if selected != settings.quotaSelected { settings.quotaSelected = selected }
        let seen = QuotaSelection.mergeSeen(settings.quotaSeen, with: items)
        if seen != settings.quotaSeen { settings.quotaSeen = seen }
        var titles = settings.quotaTitles
        for i in items { titles[i.id] = i.title }
        if titles != settings.quotaTitles { settings.quotaTitles = titles }
    }

    // MARK: 菜单栏

    private func installStatusItem() {
        let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        let menu = NSMenu()
        menu.delegate = self
        item.menu = menu
        statusItem = item
        updateStatusIcon()
    }

    private var needsAttention: Bool {
        let needsAX = !app.axTrusted && (settings.evictorEnabled || settings.cursorFenceEnabled)
        // 还没选过屏的新装不算出错；要选哪块屏由引导说。
        let screen = target == nil ? settings.targetDisplayUUID != nil : app.status != nil
        return screen || memoryNote != nil || needsAX || QuotaProvider.cliProviders.contains(where: lostLogin)
    }

    private func updateStatusIcon() {
        let img = needsAttention ? NSImage(systemSymbolName: "exclamationmark.triangle", accessibilityDescription: "Reverie") : Self.menuBarGlyph
        img?.isTemplate = true
        statusItem?.button?.image = img
    }

    /// 以前读到过、现在掉了登录的才提醒；从没登录过的在额度页和账号页里说。
    private func lostLogin(_ provider: QuotaProvider) -> Bool {
        quota.needsLogin(provider) && !settings.hiddenPages.contains(BoardPageRole.quota.rawValue)
            && settings.quotaTitles.keys.contains { QuotaStore.provider(ofItem: $0) == provider }
    }

    private func menuIcon(_ symbol: String) -> NSImage? {
        let cfg = NSImage.SymbolConfiguration(pointSize: 13.5, weight: .regular)
        let img = NSImage(systemSymbolName: symbol, accessibilityDescription: nil)?.withSymbolConfiguration(cfg)
        img?.isTemplate = true
        return img
    }

    private func styledMenuTitle(_ title: String, bold: Bool = false) -> NSAttributedString {
        let weight = (bold ? 600.0 : 500.0) + settings.fontWeightAdjust * 30
        let font = GlobalFont.nsFont(family: settings.globalFont, size: 13.5, weight: weight, bevel: settings.fontBevel)
            ?? NSFont.menuFont(ofSize: 13.5)
        return NSAttributedString(string: title, attributes: [.font: font])
    }

    private func makeMenuItem(_ title: String, symbol: String, action: Selector? = nil, keyEquivalent: String = "",
                              enabled: Bool = true) -> NSMenuItem {
        let item = NSMenuItem(title: title, action: action, keyEquivalent: keyEquivalent)
        item.attributedTitle = styledMenuTitle(title)
        item.image = menuIcon(symbol)
        item.isEnabled = enabled
        if action != nil { item.target = self }
        return item
    }

    private func pageSymbol(for role: BoardPageRole) -> String {
        switch role {
        case .music: return "music.note"
        case .quota: return "gauge.with.dots.needle.67percent"
        case .cost: return "chart.bar"
        case .mixed: return "rectangle.3.group"
        }
    }

    func menuNeedsUpdate(_ menu: NSMenu) {
        menu.removeAllItems()
        if target == nil {
            if settings.remoteEnabled, let s = machine.mode.missingTargetStatus(remoteEnabled: true,
                                                    remoteListening: remote?.server.port != nil,
                                                    remoteStatus: remote?.server.status ?? L("正在启动…", "starting…")) {
                menu.addItem(makeMenuItem(s, symbol: "exclamationmark.triangle", enabled: false))
            }
            // 引导还开着时由引导说；这里只在它收起以后接着说。
            if !settings.needsGuide, let title = app.displayState.title, let action = app.displayState.action {
                menu.addItem(makeMenuItem(title, symbol: settings.targetDisplayUUID == nil ? "display" : "exclamationmark.triangle", enabled: false))
                menu.addItem(makeMenuItem(action, symbol: app.displayState.offer == nil ? "gearshape" : "display", action: #selector(fixDisplay)))
            }
        } else if !settings.evictorEnabled, !covered.isEmpty {
            menu.addItem(makeMenuItem(Copy.a1_t(covered.joined(separator: L("、", ", "))), symbol: "macwindow.on.rectangle", enabled: false))
            menu.addItem(makeMenuItem(Copy.a1_b, symbol: "gearshape", action: #selector(openMoveSetting)))
        } else if let s = app.status {
            menu.addItem(makeMenuItem(s, symbol: "exclamationmark.triangle", enabled: false))
        }
        if let m = memoryNote {
            menu.addItem(makeMenuItem(m, symbol: "exclamationmark.triangle", enabled: false))
        }
        if !AXIsProcessTrusted() && (settings.evictorEnabled || settings.cursorFenceEnabled) {
            menu.addItem(makeMenuItem(L("打开「辅助功能」授权…", "Open Accessibility Settings…"),
                                      symbol: "hand.raised", action: #selector(openAccessibility)))
        }
        if settings.cursorFenceEnabled && target != nil && !fence.isActive {
            menu.addItem(makeMenuItem(L("鼠标锁没生效：需要「辅助功能」授权", "Cursor lock inactive: needs Accessibility permission"),
                                      symbol: "lock.slash", enabled: false))
        }
        if lostLogin(.claude) {
            menu.addItem(makeMenuItem(L("Claude Code 需要重新登录…", "Claude Code: sign in again…"),
                                      symbol: "person.crop.circle.badge.exclamationmark", action: #selector(loginClaude)))
        }
        if lostLogin(.codex) {
            menu.addItem(makeMenuItem(L("Codex 需要重新登录…", "Codex: sign in again…"),
                                      symbol: "person.crop.circle.badge.exclamationmark", action: #selector(loginCodex)))
        }
        if lostLogin(.antigravity) {
            menu.addItem(makeMenuItem(L("Antigravity 需要重新登录…", "Antigravity: sign in again…"),
                                      symbol: "person.crop.circle.badge.exclamationmark", action: #selector(loginAntigravity)))
        }
        if app.autostartBlocked, !settings.loginNoticeSeen {
            menu.addItem(makeMenuItem(L("开机启动被系统关掉了，去打开…", "Launch at login is off in System Settings…"),
                                      symbol: "power.circle", action: #selector(openLoginItems)))
        }
        if !menu.items.isEmpty { menu.addItem(.separator()) }

        // 第一组：副屏页面切换
        let layout = settings.activeBoard
        let current = settings.boardIndex(in: layout)
        for (index, page) in layout.pages.enumerated() {
            let item = makeMenuItem(page.title(at: index), symbol: pageSymbol(for: page.role), action: #selector(pickBoardPage(_:)))
            item.representedObject = page.id
            item.state = index == current ? .on : .off
            menu.addItem(item)
        }

        // 第二组：主题与副屏控制
        menu.addItem(.separator())
        menu.addItem(choiceMenu(L("主题", "Theme"), symbol: "paintpalette",
                                Backdrop.allCases.map { ($0.title, $0.rawValue, themeSymbol(for: $0)) },
                                current: settings.backdrop.rawValue, action: #selector(pickTheme(_:))))
        menu.addItem(makeMenuItem(L("编辑副屏版式…", "Edit Layout…"), symbol: "square.grid.2x2", action: #selector(openBoardStudio)))
        menu.addItem(makeMenuItem(L("重新固定到副屏", "Re-pin to second screen"), symbol: "display", action: #selector(repin)))

        // 第三组：应用设置与退出（统一图标列并置于底部，避免「设置」孤立夹在中间）
        menu.addItem(.separator())
        if let version = UpdateChecker.shared.newVersion {
            menu.addItem(makeMenuItem(L("有新版本 \(version)…", "Version \(version) is available…"), symbol: "arrow.down.circle", action: #selector(openUpdatePage)))
        }
        menu.addItem(makeMenuItem(L("设置…", "Settings…"), symbol: "gearshape", action: #selector(openSettings), keyEquivalent: ","))
        menu.addItem(makeMenuItem(L("退出 Reverie", "Quit Reverie"), symbol: "power", action: #selector(quit), keyEquivalent: "q"))
    }

    /// 键盘和两指左右滑：和点菜单同一套翻页动效。连按时每一下都立刻改主意去下一页，不排队。
    private func turnPage(_ step: Int) {
        if settingsWindow.isKey, app.settingsPane == .studio, let turn = app.turnStudioPage {
            turn(step)
            return
        }
        let layout = settings.activeBoard
        let next = layout.turned(from: settings.boardIndex(in: layout), by: step)
        withAnimation(.easeOut(duration: 0.25)) { settings.selectBoardPage(next, in: layout) }
    }

    private func themeSymbol(for backdrop: Backdrop) -> String {
        switch backdrop {
        case .night: return "moon.stars"
        case .light: return "sun.max"
        case .butter: return "sun.haze"
        case .pink: return "sparkles"
        case .system: return "circle.lefthalf.filled"
        }
    }

    /// 菜单里的单选子菜单（主题）。
    private func choiceMenu(_ title: String, symbol: String, _ options: [(String, String, String)], current: String, action: Selector) -> NSMenuItem {
        let item = makeMenuItem(title, symbol: symbol)
        let sub = NSMenu()
        for (name, value, itemSymbol) in options {
            let i = sub.addItem(withTitle: name, action: action, keyEquivalent: "")
            i.attributedTitle = styledMenuTitle(name)
            i.image = menuIcon(itemSymbol)
            i.target = self; i.representedObject = value; i.state = value == current ? .on : .off
        }
        item.submenu = sub
        return item
    }

    @objc private func pickTheme(_ sender: NSMenuItem) {
        if let v = sender.representedObject as? String, let b = Backdrop(rawValue: v) { settings.backdrop = b }
    }
    @objc private func pickBoardPage(_ sender: NSMenuItem) {
        let layout = settings.activeBoard
        if let id = sender.representedObject as? String, let index = layout.pages.firstIndex(where: { $0.id == id }) {
            withAnimation { settings.selectBoardPage(index, in: layout) }
        }
    }
    @objc private func repin() { refreshTarget(); send(.repin) }
    @objc private func fixDisplay() { app.fixDisplay(settings: settings) }
    /// 有窗口被挡住时只带去那个开关：不挪窗口、不改设置、不请求授权，开不开由用户定。
    @objc private func openMoveSetting() { openPane(.screen) }
    private func openGuide() {
        guideWindow.show(settings: settings, app: app, quota: quota, music: music, preview: { [weak self] in self?.openBoardStudio() })
    }
    private func openPane(_ pane: SettingsPane) { showPane(pane) }
    /// 测试换成只记是哪一页，不开窗口。
    lazy var showPane: (SettingsPane) -> Void = { [unowned self] in settingsWindow.show(settings: settings, app: app, quota: quota, cost: cost, pane: $0) }
    @objc private func openSettings() { settingsWindow.show(settings: settings, app: app, quota: quota, cost: cost) }
    @objc private func openBoardStudio() { settingsWindow.show(settings: settings, app: app, quota: quota, cost: cost, pane: .studio) }
    @objc private func quit() { NSApp.terminate(nil) }
    @objc private func openLoginItems() { settings.loginNoticeSeen = true; Autostart.openSystemSettings() }
    @MainActor @objc private func openUpdatePage() { UpdateChecker.shared.openPage() }
    @objc private func loginClaude() { if LoginLauncher.open(.claude) { quota.refreshSoon() } }
    @objc private func loginAntigravity() { if LoginLauncher.open(.antigravity) { quota.refreshSoon() } }
    @objc private func loginCodex() { if LoginLauncher.open(.codex) { quota.refreshSoon() } }
    @objc private func openAccessibility() {
        app.requestAccessibility()
        AppModel.openAccessibilitySettings()
    }

    /// 离屏出图和测试：按给定情况排一次真菜单，不上菜单栏。返回菜单和图标要不要变成三角。
    func menu(display: DisplayState, target: DisplayInfo?, covered: [String]) -> (menu: NSMenu, alert: Bool) {
        self.target = target; self.covered = covered
        app.displayState = display
        _ = machine.handle(.displaysChanged(target: target)).map { if case .status(let s) = $0 { app.status = s } }
        _ = machine.handle(.stuckChanged(apps: covered, managed: settings.evictorEnabled)).map { if case .status(let s) = $0 { app.status = s } }
        let menu = NSMenu()
        menuNeedsUpdate(menu)
        return (menu, needsAttention)
    }

    // MARK: 实时快照（调试用：不拿锁、不起 stream、不上屏）

    private func liveSnapshot(to out: String, env: [String: String]) {
        let size = BoardCanvas.snapshotSize(env["REVERIE_SNAPSHOT_SIZE"])
        settings.boardTargetSize = size
        if let role = env["REVERIE_PAGE"].flatMap(BoardPageRole.init(rawValue:)) { settings.selectBoardPage(role: role) }
        if let l = env["REVERIE_LANG"].flatMap(Lang.init(rawValue:)) { Lang.current = l }     // 不写设置
        if let t = env["REVERIE_THEME"].flatMap(Backdrop.init(rawValue:)) {     // 不写设置
            let p = t.resolved(systemIsDark: true)
            T.palette = settings.page == .music ? p.forMusic : p
        }
        music.start(liveStream: false)
        quota.start()
        cost.setSpendAccounts(settings.spendAccounts)
        cost.setSpendFolders(settings.spendFolders)
        cost.start()
        // 消费页（和额度页左栏的「今天 $xx」）第一次要扫完本机记录才有数；额度页要等三个命令行都回来。最多等 15 分钟。
        let deadline = Date().addingTimeInterval(900)
        @MainActor func render() {
            let waitCost = settings.page != .music && cost.result(at: Date()) == nil
            let waitQuota = settings.page == .quota && quota.snapshot == nil
            if waitCost || waitQuota, Date() < deadline {
                DispatchQueue.main.asyncAfter(deadline: .now() + 1) { render() }
                return
            }
            let r = ImageRenderer(content: RootView(settings: settings, music: music, quota: quota, cost: cost, fixedNow: Date())
                .frame(width: size.width, height: size.height))
            r.scale = 2
            if let img = r.nsImage, let tiff = img.tiffRepresentation, let rep = NSBitmapImageRep(data: tiff),
               let png = rep.representation(using: .png, properties: [:]) {
                try? png.write(to: URL(fileURLWithPath: out))
                print("snapshot written to \(out)")
            }
            NSApp.terminate(nil)
        }
        DispatchQueue.main.asyncAfter(deadline: .now() + 4) { render() }
    }
}

import AppKit
import SwiftUI

/// 新用户会碰到的画面：四步引导、空状态、出错提示、设置里的提示行和菜单。数据全是假的，界面是真的。
/// 用法同 FixtureScene：REVERIE_FIXTURE=guide-1 REVERIE_SNAPSHOT=x.png，副屏页再配 REVERIE_SNAPSHOT_SIZE。
enum GuideScene: String, CaseIterable {
    case guide1 = "guide-1", guide1Many = "guide-1-many", guide1None = "guide-1-none", guide1Mirror = "guide-1-mirror"
    case guide2 = "guide-2", guide2Got = "guide-2-got", guide3 = "guide-3", guide3None = "guide-3-none", guide4 = "guide-4"
    case usageNone = "usage-none", usageReading = "usage-reading", usageFailed = "usage-failed", usageUnselected = "usage-unselected"
    case usageMixed = "usage-mixed", usageSignedOut = "usage-signedout", usageOne = "usage-one"
    case spendCounting = "spend-counting", spendPart = "spend-part-unread", spendNone = "spend-none", spendUnread = "spend-unread"
    case setGone = "set-gone", setReplaced = "set-replaced", setMirrored = "set-mirrored", setNone = "set-none", setAllow = "set-allow", setAsked = "set-asked"
    case accounts = "set-accounts"
    case menuFresh = "menu-fresh", menuGone = "menu-gone", menuReplaced = "menu-replaced", menuMirrored = "menu-mirrored", menuCovered = "menu-covered"

    private static let now = ISO8601DateFormatter().date(from: "2027-01-01T01:08:00Z")!
    private static let main = DisplayInfo(id: 1, uuid: "main", name: "Studio Display", frame: CGRect(x: 0, y: 0, width: 2560, height: 1600), isPrimary: true)
    private static var bar: DisplayInfo {
        DisplayInfo(id: 2, uuid: "bar", name: L("USB 横向副屏", "USB wide display"), frame: CGRect(x: 2560, y: 0, width: 2304, height: 528), isPrimary: false)
    }
    private static let portable = DisplayInfo(id: 3, uuid: "portable", name: "PORTABLE-15", frame: CGRect(x: 2560, y: 0, width: 1920, height: 1080), isPrimary: false)

    @MainActor func render(to path: String, size: CGSize) -> Bool {
        let zones = (CostParse.timeZone, TimeText.timeZone)
        CostParse.timeZone = CostParse.tokyo; TimeText.timeZone = TimeText.tokyo
        defer { (CostParse.timeZone, TimeText.timeZone) = zones }
        let theme = ProcessInfo.processInfo.environment["REVERIE_THEME"].flatMap(Backdrop.init(rawValue:)) ?? .night
        T.palette = theme.resolved(systemIsDark: true)
        let settings = SettingsStore(backend: MemoryBackend(systemLanguages: [Lang.current == .zh ? "zh-Hans" : "en"]))
        settings.backdrop = theme
        let app = AppModel()
        app.axTrusted = false; app.autostartOn = false
        let kind = rawValue.split(separator: "-")[0]
        switch kind {
        case "guide": return FixtureRenderer.write(guide(settings, app).frame(width: GuideView.size.width, height: GuideView.size.height).environment(\.displayScale, 2), to: path, scale: 2)
        case "set": return FixtureRenderer.write(pane(settings, app), to: path, scale: 2)
        case "menu": return FixtureRenderer.write(menu(settings), to: path, scale: 2)
        default:
            let canvas = BoardCanvas(screen: size), fit = min(size.width / canvas.size.width, size.height / canvas.size.height)
            let content = page(canvas).frame(width: canvas.size.width, height: canvas.size.height)
                .environment(\.colorScheme, .dark).environment(\.chromeVisible, false).environment(\.motion, .still)
            return FixtureRenderer.write(content.scaleEffect(fit).frame(width: size.width, height: size.height).background(T.bg), to: path, scale: 1)
        }
    }

    // MARK: 引导

    private func show(_ app: AppModel, _ displays: [DisplayInfo], mirrored: [String] = [], remembered: DisplayInfo? = nil) {
        app.displays = displays
        app.displayState = .of(displays: displays, mirrored: mirrored, hasTarget: false, rememberedUUID: remembered?.uuid, rememberedName: remembered?.name)
    }

    @MainActor private func guide(_ settings: SettingsStore, _ app: AppModel) -> some View {
        var step = 1, song: MusicVM?, quota = QuotaStore()
        switch self {
        case .guide1None: show(app, [Self.main])
        case .guide1Mirror: show(app, [Self.main], mirrored: ["bar"])
        case .guide1Many: show(app, [Self.main, Self.portable, Self.bar])
        default: show(app, [Self.main, Self.bar])
        }
        switch self {
        case .guide2: step = 2
        case .guide2Got: step = 2; song = Fixtures.music(.musicPlaying)
        case .guide3: step = 3; quota = Self.quota([.codex: .notLoggedIn, .antigravity: .cliMissing], items: Self.claude)
        case .guide3None:
            step = 3; settings.showsAIPages = false
            quota = Self.quota([.claude: .cliMissing, .codex: .cliMissing, .antigravity: .cliMissing])
        case .guide4: step = 4
        default: break
        }
        return GuideView(settings: settings, app: app, quota: quota, music: NowPlayingStore(allowed: []), fixedNow: Self.now, fixedSong: song, step: step)
    }

    // MARK: 副屏两页

    private static let claude: [QuotaItem] = [
        QuotaItem(id: "claude.fiveHour", provider: .claude, title: L("5 小时", "5 hours"), value: .percent(usedPercent: 22, windowMinutes: 300, resetsAt: now.addingTimeInterval(9000))),
        QuotaItem(id: "claude.weekly", provider: .claude, title: L("每周", "Weekly"), value: .percent(usedPercent: 38, windowMinutes: 10080, resetsAt: now.addingTimeInterval(260_000)))]

    private static func quota(_ problems: [QuotaProvider: QuotaProblem], items: [QuotaItem] = []) -> QuotaStore {
        let updated = Dictionary(items.map { ($0.provider, now) }, uniquingKeysWith: { a, _ in a })
        var s = QuotaSnapshot(items: items, generatedAt: items.isEmpty ? nil : now, updatedAt: updated)
        s.problems = problems
        return QuotaStore(snapshot: s)
    }

    private var store: QuotaStore {
        let off = QuotaProblem.failed("offline")
        switch self {
        case .usageNone: return Self.quota([.claude: .cliMissing, .codex: .cliMissing, .antigravity: .cliMissing])
        case .usageFailed: return Self.quota([.claude: off, .codex: off, .antigravity: .cliMissing])
        case .usageMixed: return Self.quota([.codex: .notLoggedIn, .antigravity: .cliMissing], items: Self.claude)
        case .usageSignedOut: return Self.quota([.claude: .notLoggedIn, .codex: .notLoggedIn, .antigravity: .notLoggedIn])
        case .usageOne, .usageUnselected: return Self.quota([.codex: .cliMissing, .antigravity: .cliMissing], items: Self.claude)
        default: return QuotaStore()
        }
    }

    @MainActor private func page(_ canvas: BoardCanvas) -> AnyView {
        let role: BoardPageRole = rawValue.hasPrefix("spend") ? .cost : .quota
        let layout = BoardLayout.official(.auto, profile: canvas.profile)
        let page = layout.pages[layout.index(id: nil, fallback: role)]
        let quota = store, selected = self == .usageUnselected ? [] : SettingsStore.defaultQuota
        let limits = { (ids: [String]) in quota.vm(selected: ids, titles: [:], showUsed: false, now: Self.now) }
        var spend = Fixtures.cost(state: self == .spendCounting ? .counting : self == .spendPart ? .unread : .empty)
        spend.now = Self.now
        if self == .spendUnread { spend.unreadSources = Set(CostProvider.allCases) }
        if page.rendersClassic(on: canvas) {
            return role == .cost ? AnyView(CostPage(vm: spend, onSelectPage: { _ in }))
                : AnyView(QuotaPage(vm: limits(selected), onSelectPage: { _ in }))
        }
        let data = BoardRenderData(now: Self.now, quota: { limits($0?.quotaIDs(global: selected) ?? selected) },
                                   cost: { _ in role == .cost ? spend : CostVM() })
        let shown = page.settled(data: data, canvas: canvas.size)
        return AnyView(GridBoardView(page: shown.page, engine: MagneticGridEngine(grid: layout.grid, canvas: canvas.size), data: data, notice: shown.notice))
    }

    // MARK: 设置

    @MainActor private func pane(_ settings: SettingsStore, _ app: AppModel) -> some View {
        var quota = QuotaStore()
        app.settingsPane = .screen
        app.autostartOn = true
        switch self {
        case .setGone: show(app, [Self.main], remembered: Self.bar)
        case .setReplaced: show(app, [Self.main, Self.portable], remembered: Self.bar)
        case .setMirrored: show(app, [Self.main], mirrored: ["bar"], remembered: Self.bar)
        case .setNone: show(app, [Self.main])
        default:
            app.displays = [Self.main, Self.bar]; app.displayState = .ready; app.targetName = Self.bar.name
            settings.chooseDisplay(Self.bar.uuid, name: Self.bar.name)
            settings.boardTargetSize = Self.bar.frame.size
            if self == .setAllow || self == .setAsked { settings.evictorEnabled = true; app.axAsked = self == .setAsked }
            if self == .accounts {
                app.settingsPane = .account
                quota = Self.quota([.codex: .notLoggedIn, .antigravity: .cliMissing], items: Self.claude)
            }
        }
        return SettingsView(settings: settings, app: app, quota: quota, cost: CostStore(), snapshot: true)
            .frame(width: 1160, height: 820).environment(\.displayScale, 2)
    }

    // MARK: 菜单

    private func menu(_ settings: SettingsStore) -> some View {
        settings.finishGuide()
        var state = DisplayState.ready, target: DisplayInfo? = Self.bar, covered: [String] = []
        settings.chooseDisplay(Self.bar.uuid, name: Self.bar.name)
        switch self {
        case .menuGone: state = .gone(name: Self.bar.name); target = nil
        case .menuReplaced: state = .replaced(name: Self.bar.name, by: Self.portable); target = nil
        case .menuMirrored: state = .mirrored; target = nil
        case .menuCovered: covered = [L("备忘录", "Notes")]
        default: break
        }
        let built = AppDelegate(settings: settings).menu(display: state, target: target, covered: covered)
        return MenuPicture(items: built.menu.items, alert: built.alert)
    }
}

/// 系统菜单离屏画不出来：把真菜单的条目、图标、次序照着画一遍。
private struct MenuPicture: View {
    let items: [NSMenuItem]
    let alert: Bool

    var body: some View {
        VStack(alignment: .trailing, spacing: 6) {
            HStack(spacing: 16) {
                Group {
                    if alert { Image(systemName: "exclamationmark.triangle").font(.system(size: 14, weight: .medium)) }
                    else { Image(nsImage: AppDelegate.menuBarGlyph).renderingMode(.template) }
                }
                .padding(.horizontal, 7).padding(.vertical, 3).background(RoundedRectangle(cornerRadius: 5).fill(.white.opacity(0.2)))
                Image(systemName: "wifi")
                Text("10:08").font(.system(size: 13, weight: .medium))
            }
            .padding(.horizontal, 14).frame(height: 28)
            VStack(alignment: .leading, spacing: 0) {
                ForEach(Array(items.enumerated()), id: \.offset) { _, item in
                    if item.isSeparatorItem {
                        Rectangle().fill(.white.opacity(0.12)).frame(height: 1).padding(.horizontal, 12).padding(.vertical, 5)
                    } else { row(item) }
                }
            }
            .padding(.vertical, 6).frame(width: 340)
            .background(RoundedRectangle(cornerRadius: 12).fill(Color(hex: 0x2A2A2E)))
        }
        .foregroundStyle(.white).padding(14)
        .frame(width: 390, height: 400, alignment: .topTrailing).background(Color(hex: 0x42566B))
    }

    private func row(_ item: NSMenuItem) -> some View {
        HStack(spacing: 8) {
            Image(systemName: "checkmark").font(.system(size: 10, weight: .bold)).opacity(item.state == .on ? 1 : 0).frame(width: 10)
            if let image = item.image { Image(nsImage: image).renderingMode(.template).frame(width: 18) }
            Text(item.title).font(settingsFont(13.5, 500)).lineLimit(1)
            Spacer(minLength: 8)
            if item.submenu != nil { Image(systemName: "chevron.right").font(.system(size: 10, weight: .semibold)).opacity(0.6) }
            if !item.keyEquivalent.isEmpty { Text("⌘" + item.keyEquivalent.uppercased()).font(.system(size: 13)).opacity(0.5) }
        }
        .opacity(item.isEnabled ? 1 : 0.38).padding(.horizontal, 13).frame(height: 24)
    }
}

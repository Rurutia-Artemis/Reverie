import SwiftUI
import AppKit

enum Page: Int, CaseIterable {
    case music = 0, quota = 1, cost = 2
    var boardRole: BoardPageRole {
        switch self { case .music: .music; case .quota: .quota; case .cost: .cost }
    }
}

final class SettingsStore: ObservableObject {
    private let b: SettingsBackend

    // 外观
    @Published var fontScheme: FontScheme { didSet { b.set(fontScheme.rawValue, forKey: "fontScheme"); syncType() } }
    @Published var globalFont: String { didSet { b.set(globalFont, forKey: "globalFont"); syncType() } }
    @Published var fontWeightAdjust: Double { didSet { b.set(fontWeightAdjust, forKey: "fontWeightAdjust"); syncType() } }
    @Published var fontBevel: Double { didSet { b.set(fontBevel, forKey: "fontBevel"); syncType() } }
    @Published var japaneseFont: String { didSet { b.set(japaneseFont, forKey: "japaneseFont"); syncType() } }
    @Published var textColor: Color { didSet { persistColor(); T.customText = textColor } }
    @Published var backdrop: Backdrop { didSet { b.set(backdrop.rawValue, forKey: "backdrop"); syncPalette() } }
    /// 系统当前是不是深色外观（不存盘，由 AppDelegate 跟着系统更新）；「跟随系统」用它。
    @Published var systemIsDark = true { didSet { syncPalette() } }

    // 页面
    @Published var page: Page { didSet { b.set(page.rawValue, forKey: "currentPage"); syncPalette() } }
    @Published private(set) var board: BoardSettings {
        didSet { syncPalette() }
    }
    @Published private(set) var boardPageID: String? {
        didSet { b.set(boardPageID, forKey: "boardPageID"); syncPalette() }
    }
    @Published var boardTargetSize: CGSize? {
        didSet { syncPalette() }
    }
    @Published var lyricsMode: Bool { didSet { b.set(lyricsMode, forKey: "lyricsMode") } }

    // 音乐
    @Published var lyricsTranslation: Bool { didSet { b.set(lyricsTranslation, forKey: "lyricsTranslation") } }
    /// 音乐页右边放歌词还是跟着音乐动的律动条（没歌词时总是律动条）。
    @Published var musicRight: MusicRight { didSet { b.set(musicRight.rawValue, forKey: "musicRight") } }
    /// 音乐页封面：贴满左侧，还是四周留边（改版前的样子）。
    @Published var coverStyle: CoverStyle { didSet { b.set(coverStyle.rawValue, forKey: "coverStyle") } }
    /// 额度、消费页左边时间卡的底板和描边，默认不画。
    @Published var timeCardFrame: Bool { didSet { b.set(timeCardFrame, forKey: "timeCardFrame") } }
    @Published var costStyle: CostStyle { didSet { b.set(costStyle.rawValue, forKey: "costStyle") } }
    /// 界面语言（中文 / English），见 L10n.swift。
    @Published var language: Lang { didSet { b.set(language.rawValue, forKey: "language"); Lang.current = language } }
    /// 天气积木的城市；只存本机，不进版式。
    @Published var weatherPlace: WeatherPlace? {
        didSet { b.set(weatherPlace.flatMap { try? JSONEncoder().encode($0) }, forKey: "weatherPlace") }
    }
    /// 菜单栏那条「开机启动被系统关掉了」点过就不再提，恢复正常后重新算。
    var loginNoticeSeen: Bool {
        get { b.object(forKey: "loginNoticeSeen") as? Bool ?? false }
        set { if newValue != loginNoticeSeen { b.set(newValue, forKey: "loginNoticeSeen") } }
    }
    @Published var autoCheckUpdates: Bool { didSet { b.set(autoCheckUpdates, forKey: "autoCheckUpdates") } }
    @Published var idleShowsQuota: Bool { didSet { b.set(idleShowsQuota, forKey: "idleShowsQuota") } }
    /// 音乐页背景里封面色的浓淡。
    @Published var coverTint: CoverTint { didSet { b.set(coverTint.rawValue, forKey: "coverTint"); CoverTint.current = coverTint } }
    /// 音乐页歌名和进度条之间放什么。
    @Published var musicMiddle: MusicMiddle { didSet { b.set(musicMiddle.rawValue, forKey: "musicMiddle") } }

    // 播放源（允许名单，空 = 所有应用）
    @Published var allowedSources: [String] { didSet { b.set(allowedSources, forKey: "allowedSources") } }

    // 额度
    @Published var quotaSelected: [String] { didSet { b.set(quotaSelected, forKey: "quotaItems") } }
    @Published var quotaSeen: [String] { didSet { b.set(quotaSeen, forKey: "quotaSeenItems") } }
    @Published var quotaTitles: [String: String] { didSet { b.set(quotaTitles, forKey: "quotaTitles") } }
    @Published var quotaShowUsed: Bool { didSet { b.set(quotaShowUsed, forKey: "quotaShowUsed") } }
    @Published var quotaRefreshMinutes: Int { didSet { b.set(quotaRefreshMinutes, forKey: "quotaRefreshMinutes") } }
    @Published private(set) var enabledExtraProviders: [String] { didSet { b.set(enabledExtraProviders, forKey: "enabledExtraProviders") } }
    private(set) var disabledExtraProviders: [String] { didSet { b.set(disabledExtraProviders, forKey: "disabledExtraProviders") } }
    @Published var extraPlanLabels: [String: String] { didSet { b.set(extraPlanLabels, forKey: "extraPlanLabels") } }

    @Published var claudePlanLabel: String { didSet { b.set(claudePlanLabel, forKey: "claudePlanLabel") } }
    @Published var codexPlanLabel: String { didSet { b.set(codexPlanLabel, forKey: "codexPlanLabel") } }
    /// Antigravity 的手选档位；留空时显示命令行返回的档位。
    @Published var antigravityPlanLabel: String { didSet { b.set(antigravityPlanLabel, forKey: "antigravityPlanLabel") } }

    // 消费
    @Published var costPeriod: CostPeriod { didSet { b.set(costPeriod.rawValue, forKey: "costPeriod") } }
    /// 无键即合并。选择按服务独立保存，换周期没有记录也不自动切回合并。
    @Published private(set) var spendAccounts: [String: String] {
        didSet { b.set(spendAccounts, forKey: "spendAccounts") }
    }
    @Published private(set) var spendAliases: [String: String] {
        didSet { b.set(spendAliases, forKey: "spendAliases") }
    }
    @Published var spendFolders: [SpendFolder] {
        didSet { if let data = try? JSONEncoder().encode(spendFolders) { b.set(data, forKey: "spendFolders") } }
    }

    // 安卓副屏（仅新增键；token 明文永不落盘）
    @Published var remoteEnabled: Bool { didSet { b.set(remoteEnabled, forKey: "remoteEnabled") } }
    @Published var remotePairingCode: String { didSet { b.set(remotePairingCode, forKey: "remotePairingCode") } }
    @Published var remoteDevices: [RemoteDevice] {
        didSet { if let data = try? JSONEncoder().encode(remoteDevices) { b.set(data, forKey: "remoteDevices") } }
    }

    // 副屏
    @Published var targetDisplayUUID: String? { didSet { b.set(targetDisplayUUID, forKey: "targetDisplayUUID") } }
    /// 记住那块屏叫什么，没接上时说得出名字。
    var targetDisplayName: String? {
        get { b.object(forKey: "targetDisplayName") as? String }
        set { if let newValue, newValue != targetDisplayName { b.set(newValue, forKey: "targetDisplayName") } }
    }
    /// 用户点过头才占屏：全新安装在选屏之前是 false，老安装一直是 true。
    @Published private(set) var displayAllowed: Bool { didSet { b.set(displayAllowed, forKey: "displayAllowed") } }
    /// 用户自己选屏；nil 是「自动」。选过就以它为准，旧版的换屏迁移到此为止。
    func chooseDisplay(_ uuid: String?, name: String? = nil) {
        finishUltrawideMigration()
        targetDisplayName = name
        if !displayAllowed { displayAllowed = true }
        targetDisplayUUID = uuid
    }
    /// 老安装升级到带鱼屏版后还没做过换屏判断。全新安装从来没有，用户自己选过屏就结束。
    private(set) var ultrawideMigrationPending = false
    /// 现在该用哪块屏：先做老安装那一次换屏判断，再按记住的屏找；没点过「用这块屏」的新装一块也不占。
    func target(in displays: [DisplayInfo], preferredName: String = "") -> DisplayInfo? {
        if ultrawideMigrationPending {
            if displays.contains(where: { $0.uuid == targetDisplayUUID }) {
                finishUltrawideMigration()             // 记住的屏还在：不动
            } else if let bar = UltrawideMigration.target(displays: displays, rememberedUUID: targetDisplayUUID) {
                targetDisplayUUID = bar.uuid           // 旧屏不在、恰好一块横条屏：换过去并记住
                finishUltrawideMigration()
            }
        }
        guard displayAllowed, let found = TargetResolver.resolve(displays: displays, preferredUUID: targetDisplayUUID, preferredName: preferredName) else { return nil }
        if targetDisplayUUID == nil {                  // 首次运行记住这块屏；这是新版自己记的，不是要迁移的旧屏
            finishUltrawideMigration()
            targetDisplayUUID = found.uuid
        }
        return found
    }
    /// 第一次装、四步引导还没走完（完成、跳过或关掉窗口都算走完）。老安装升级不算。
    @Published private(set) var needsGuide = false
    func finishGuide() { needsGuide = false; b.set(true, forKey: "guideDone") }
    /// 收起来的整页（quota / cost）；版式本身不动，打开就回来。
    @Published private(set) var hiddenPages: [String] { didSet { b.set(hiddenPages, forKey: "hiddenPages") } }
    func finishUltrawideMigration() { ultrawideMigrationPending = false; b.set(true, forKey: "ultrawideMigrationDone") }
    /// 挪开被盖住的窗口：要用「辅助功能」。老安装保持开启，全新安装默认关闭，用到时才问。
    @Published var evictorEnabled: Bool { didSet { b.set(evictorEnabled, forKey: "evictorEnabled") } }
    /// 鼠标隔栏开关：老安装迁移保持开启，全新安装默认关闭（避免首次启动就锁死副屏交互）。
    @Published var cursorFenceEnabled: Bool { didSet { b.set(cursorFenceEnabled, forKey: "cursorFenceEnabled") } }
    /// 全局翻页快捷键开关：老安装迁移保持开启，全新安装默认关闭（避免与编辑器移代码行冲突）。
    @Published var hotKeysEnabled: Bool { didSet { b.set(hotKeysEnabled, forKey: "hotKeysEnabled") } }
    @Published var hotKeyModifier: HotKeyModifier { didSet { b.set(hotKeyModifier.rawValue, forKey: "hotKeyModifier") } }
    @Published var hotKeyKeys: HotKeyKeys { didSet { b.set(hotKeyKeys.rawValue, forKey: "hotKeyKeys") } }

    /// 默认显示项：Claude 5 小时、每周、Fable 每周；Codex 5 小时、每周；Antigravity 5 小时、每周。来源没有的项不占位，每个来源最多 4 项。
    /// 带鱼屏改版前的默认显示项（没有 Antigravity），只用于老设置迁移。
    static let legacyDefaultQuota = ["claude.fiveHour", "claude.weekly", "claude.row.claude-weekly-scoped-fable", "codex.fiveHour", "codex.weekly"]
    static let defaultQuota = ["claude.fiveHour", "claude.weekly", "claude.row.claude-weekly-scoped-fable", "codex.fiveHour", "codex.weekly", "codex.credits", "codex.resets", "antigravity.fiveHour", "antigravity.weekly"]

    init(backend: SettingsBackend = UserDefaultsBackend()) {
        b = backend
        fontScheme = FontScheme(rawValue: b.object(forKey: "fontScheme") as? String ?? "") ?? .alimama
        let savedGlobalFont = (b.object(forKey: "globalFont") as? String)?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        globalFont = savedGlobalFont.isEmpty ? GlobalFont.bundled : savedGlobalFont
        // 旧版的石墨、夜蓝、暖炭、自定义都是深色系，归到黑。
        backdrop = Backdrop(rawValue: b.object(forKey: "backdrop") as? String ?? "") ?? .night
        fontWeightAdjust = b.object(forKey: "fontWeightAdjust") as? Double ?? 0
        fontBevel = b.object(forKey: "fontBevel") as? Double ?? 60
        japaneseFont = b.object(forKey: "japaneseFont") as? String ?? JapaneseFont.bundled
        let r = b.object(forKey: "textR") as? Double ?? (0xF5 / 255.0)
        let g = b.object(forKey: "textG") as? Double ?? (0xF5 / 255.0)
        let bl = b.object(forKey: "textB") as? Double ?? (0xF7 / 255.0)
        textColor = Color(.sRGB, red: r, green: g, blue: bl)
        page = Page(rawValue: b.object(forKey: "currentPage") as? Int ?? 0) ?? .music
        board = BoardDocument.restore(from: b) ?? BoardSettings()
        boardPageID = b.object(forKey: "boardPageID") as? String
        lyricsMode = b.object(forKey: "lyricsMode") as? Bool ?? false
        lyricsTranslation = b.object(forKey: "lyricsTranslation") as? Bool ?? false
        musicRight = MusicRight(rawValue: b.object(forKey: "musicRight") as? String ?? "") ?? .lyrics
        coverStyle = CoverStyle(rawValue: b.object(forKey: "coverStyle") as? String ?? "") ?? .fullBleed
        timeCardFrame = b.object(forKey: "timeCardFrame") as? Bool ?? false
        costStyle = CostStyle(rawValue: b.object(forKey: "costStyle") as? String ?? "") ?? .ring
        let isExistingInstall = b.object(forKey: "targetDisplayUUID") != nil
            || b.object(forKey: "evictorEnabled") != nil
            || b.object(forKey: "currentPage") != nil
            || b.object(forKey: "boardLayout") != nil
            || b.object(forKey: "quotaItems") != nil
        // 0.3.0 装过但一直没接副屏的，上面那几条都没有；看过老欢迎条、存过播放器名单的也是老安装，不给引导、不改默认。
        let usedBefore = isExistingInstall || b.object(forKey: "welcomeDone") != nil || b.object(forKey: "allowedSources") != nil
        // 定下来就记住：第二次打开时已经算老安装，不能再变回中文。
        let savedLanguage = Lang(rawValue: b.object(forKey: "language") as? String ?? "")
        let firstLanguage = savedLanguage ?? (usedBefore ? .zh : Lang.firstLaunch(system: b.systemLanguages))
        if savedLanguage == nil, !usedBefore { b.set(firstLanguage.rawValue, forKey: "language") }
        language = firstLanguage
        idleShowsQuota = b.object(forKey: "idleShowsQuota") as? Bool ?? false
        weatherPlace = (b.object(forKey: "weatherPlace") as? Data).flatMap { try? JSONDecoder().decode(WeatherPlace.self, from: $0) }
        autoCheckUpdates = b.object(forKey: "autoCheckUpdates") as? Bool ?? true
        coverTint = CoverTint(rawValue: b.object(forKey: "coverTint") as? String ?? "") ?? .normal
        musicMiddle = MusicMiddle(rawValue: b.object(forKey: "musicMiddle") as? String ?? "") ?? .lyrics
        // 全新安装当场记下「引导没走完」「还没选屏」，中途退出下次接着；没有这两条记录的就是老安装。
        if !usedBefore, b.object(forKey: "guideDone") == nil {
            b.set(false, forKey: "guideDone"); b.set(false, forKey: "displayAllowed")
        }
        needsGuide = b.object(forKey: "guideDone") as? Bool == false
        displayAllowed = b.object(forKey: "displayAllowed") as? Bool ?? true
        hiddenPages = (b.object(forKey: "hiddenPages") as? [String] ?? []).filter(Self.hideable.map(\.rawValue).contains)
        let storedAllowed = b.object(forKey: "allowedSources") as? [String]
        let resolvedAllowed = SourceFilterLogic.migrateAllowedSources(
            storedAllowed: storedAllowed,
            legacyPinned: b.object(forKey: "pinnedSourceBundleID") as? String,
            legacyConfigured: b.object(forKey: "pinnedSourceConfigured") as? Bool ?? false,
            existingInstall: isExistingInstall,
            netease: SourceCatalog.neteaseBundleID, appleMusic: SourceFilterLogic.appleMusicBundleID)
        allowedSources = resolvedAllowed
        if storedAllowed == nil { b.set(resolvedAllowed, forKey: "allowedSources") }
        quotaSelected = b.object(forKey: "quotaItems") as? [String] ?? Self.defaultQuota
        // 老用户只存过显示项、没存过「见过」列表：按老默认值（没有 Antigravity）补，首次取到 Antigravity 才会自动补选。
        quotaSeen = b.object(forKey: "quotaSeenItems") as? [String]
            ?? (b.object(forKey: "quotaItems") == nil ? Self.defaultQuota : Self.legacyDefaultQuota)
        quotaTitles = b.object(forKey: "quotaTitles") as? [String: String] ?? [:]
        quotaShowUsed = b.object(forKey: "quotaShowUsed") as? Bool ?? false
        quotaRefreshMinutes = b.object(forKey: "quotaRefreshMinutes") as? Int ?? 5
        let storedEnabled = b.object(forKey: "enabledExtraProviders") as? [String]
        let disabled = Self.restoreDisabledProviders(from: b, storedEnabled: storedEnabled)
        disabledExtraProviders = disabled
        enabledExtraProviders = (storedEnabled ?? []).filter { !disabled.contains($0) }
        extraPlanLabels = b.object(forKey: "extraPlanLabels") as? [String: String] ?? [:]
        costPeriod = CostPeriod(rawValue: b.object(forKey: "costPeriod") as? String ?? "") ?? .week
        spendAccounts = (b.object(forKey: "spendAccounts") as? [String: String] ?? [:]).filter { name, id in
            CostProvider(rawValue: name) != nil && (id == "unknown" || Self.isSpendID(id))
        }
        spendAliases = (b.object(forKey: "spendAliases") as? [String: String] ?? [:]).filter { id, alias in
            Self.isSpendID(id) && Self.isSpendAlias(alias)
        }
        spendFolders = (b.object(forKey: "spendFolders") as? Data)
            .flatMap { try? JSONDecoder().decode([SpendFolder].self, from: $0) } ?? []
        claudePlanLabel = b.object(forKey: "claudePlanLabel") as? String ?? ""
        codexPlanLabel = b.object(forKey: "codexPlanLabel") as? String ?? ""
        antigravityPlanLabel = b.object(forKey: "antigravityPlanLabel") as? String ?? ""
        targetDisplayUUID = b.object(forKey: "targetDisplayUUID") as? String
        // 带鱼屏改版：老安装（记住过屏）升级后挂一个待迁移标记，由 `target(in:)` 在认屏时按 UltrawideMigration 换一次。
        if let storedEvictor = b.object(forKey: "evictorEnabled") as? Bool {
            evictorEnabled = storedEvictor
        } else {
            evictorEnabled = usedBefore
            b.set(usedBefore, forKey: "evictorEnabled")
        }
        if let storedFence = b.object(forKey: "cursorFenceEnabled") as? Bool {
            cursorFenceEnabled = storedFence
        } else {
            cursorFenceEnabled = isExistingInstall
            b.set(isExistingInstall, forKey: "cursorFenceEnabled")
        }
        if let storedHotKeys = b.object(forKey: "hotKeysEnabled") as? Bool {
            hotKeysEnabled = storedHotKeys
        } else {
            hotKeysEnabled = isExistingInstall
            b.set(isExistingInstall, forKey: "hotKeysEnabled")
        }
        hotKeyModifier = HotKeyModifier(rawValue: b.object(forKey: "hotKeyModifier") as? String ?? "") ?? .option
        hotKeyKeys = HotKeyKeys(rawValue: b.object(forKey: "hotKeyKeys") as? String ?? "") ?? .upDown
        // 安卓副屏暂未在界面开放开关：旧安装开着的局域网服务启动时关掉，免得留一个关不掉的端口。
        remoteEnabled = false
        if b.object(forKey: "remoteEnabled") as? Bool == true { b.set(false, forKey: "remoteEnabled") }
        let savedCode = b.object(forKey: "remotePairingCode") as? String
        remotePairingCode = savedCode.flatMap { RemoteAuth.validCode($0) ? $0 : nil } ?? RemoteAuth.pairingCode()
        remoteDevices = (b.object(forKey: "remoteDevices") as? Data).flatMap { try? JSONDecoder().decode([RemoteDevice].self, from: $0) } ?? []
        if savedCode != remotePairingCode { b.set(remotePairingCode, forKey: "remotePairingCode") }
        // `displayAllowed` 只有新版的全新安装才写：有这个键，记住的屏就是用户自己点的，不迁移。
        ultrawideMigrationPending = b.object(forKey: "ultrawideMigrationDone") == nil && targetDisplayUUID != nil
            && b.object(forKey: "displayAllowed") == nil
        // 日文默认使用内嵌圆体、消费页默认看 7 天；Codex 补齐积分和重置项（各只迁移一次）。
        if b.object(forKey: "prefsCodexExtrasDone") == nil {
            var sel = quotaSelected
            for id in ["codex.credits", "codex.resets"] where !sel.contains(id) {
                let after = sel.lastIndex(where: { $0.hasPrefix("codex.") }).map { $0 + 1 } ?? sel.count
                sel.insert(id, at: after)
            }
            quotaSelected = sel; b.set(sel, forKey: "quotaItems")
            b.set(true, forKey: "prefsCodexExtrasDone")
        }
        if b.object(forKey: "prefsRoundedJapaneseDone") == nil {
            japaneseFont = JapaneseFont.bundled; b.set(japaneseFont, forKey: "japaneseFont")
            // 默认 7 天只给没选过的人；已经选过「本月」的保留。
            if CostPeriod(rawValue: b.object(forKey: "costPeriod") as? String ?? "") == nil { costPeriod = .week; b.set(costPeriod.rawValue, forKey: "costPeriod") }
            b.set(true, forKey: "prefsRoundedJapaneseDone")
        }
        // 旧版额度积木各自填的铭牌文字迁到账号页，只在升级后第一次启动做：账号页空着就收下，相同就清掉，
        // 冲突的留在积木里等用户自己采用。之后账号页清空也不再被旧值填回。
        if b.object(forKey: "prefsPlanBadgesMigrated") == nil {
            var migrated = board
            if migrated.takeLegacyPlanBadges({ provider, text in
                let current = planLabel(for: provider)
                if current.isEmpty { storePlanLabel(text, for: provider, persist: true); return true }
                return current == text
            }), BoardDocument.save(migrated, to: b) { board = migrated }
            b.set(true, forKey: "prefsPlanBadgesMigrated")
        }
        if b.object(forKey: "prefsMixedCardDone") == nil {
            var kept = board
            if enabledExtraProviders.contains(QuotaProvider.deepseek.rawValue), kept.keepDeepSeekMixed(),
               BoardDocument.save(kept, to: b) { board = kept }
            b.set(true, forKey: "prefsMixedCardDone")
        }
        T.customText = textColor
        syncType()
        syncPalette()
        CoverTint.current = coverTint
        Lang.current = language
    }

    var boardCanvas: BoardCanvas { BoardCanvas(screen: boardTargetSize ?? BoardCanvas.classicSize) }

    private static func isSpendID(_ id: String) -> Bool {
        id.utf8.count == 64 && id.utf8.allSatisfy { (48...57).contains($0) || (97...102).contains($0) }
    }

    func setSpendAccount(_ id: String?, for provider: CostProvider) {
        if let id, id != "unknown", !Self.isSpendID(id) { return }
        spendAccounts[provider.rawValue] = id
    }

    private static func isSpendAlias(_ text: String) -> Bool {
        text.count <= 16 && !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
            && text.rangeOfCharacter(from: .controlCharacters.union(CharacterSet(charactersIn: "@/=:"))) == nil
    }

    func setSpendAlias(_ text: String, for id: String) {
        guard Self.isSpendID(id) else { return }
        if text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            spendAliases[id] = nil
        } else if Self.isSpendAlias(text) {
            spendAliases[id] = text
        }
    }

    func planLabel(for provider: QuotaProvider) -> String {
        switch provider {
        case .claude: claudePlanLabel
        case .codex: codexPlanLabel
        case .antigravity: antigravityPlanLabel
        default: extraPlanLabels[provider.rawValue] ?? ""
        }
    }

    /// `persist` 只给初始化用：那时 didSet 不触发，要自己写库。
    func storePlanLabel(_ text: String, for provider: QuotaProvider, persist: Bool = false) {
        switch provider {
        case .claude: claudePlanLabel = text; if persist { b.set(text, forKey: "claudePlanLabel") }
        case .codex: codexPlanLabel = text; if persist { b.set(text, forKey: "codexPlanLabel") }
        case .antigravity: antigravityPlanLabel = text; if persist { b.set(text, forKey: "antigravityPlanLabel") }
        default:
            extraPlanLabels[provider.rawValue] = text.isEmpty ? nil : text
            if persist { b.set(extraPlanLabels, forKey: "extraPlanLabels") }
        }
    }

    /// 积木里留着的旧铭牌换到账号页，账号页原来的文字被替换。
    func adoptLegacyPlanBadge(_ widget: BoardWidget) -> BoardWidget {
        var edited = widget
        guard let text = widget.config.legacyPlanBadge else { return widget }
        storePlanLabel(text, for: widget.config.provider)
        edited.config.planBadge = nil
        edited.config.planBadgeProvider = nil
        return edited
    }
    var activeBoard: BoardLayout { shownLayout(for: boardCanvas.profile) }

    /// 能整页收起来的两页；Music 和自己拼的页不收。
    static let hideable: [BoardPageRole] = [.quota, .cost]
    /// 副屏上真正能翻到的页：去掉收起来的。全收光了就当没收，屏上总要有一页。
    func shownLayout(for profile: BoardProfile) -> BoardLayout {
        var layout = board.layout(for: profile)
        let shown = layout.pages.filter { !hiddenPages.contains($0.role.rawValue) }
        if !shown.isEmpty { layout.pages = shown }
        return layout
    }
    func hidePage(_ role: BoardPageRole) {
        guard Self.hideable.contains(role), !hiddenPages.contains(role.rawValue) else { return }
        hiddenPages.append(role.rawValue)
        if !activeBoard.pages.contains(where: { $0.id == boardPageID }) { selectBoardPage(0, in: activeBoard) }
    }
    /// 「显示 Usage 和 Spend 两页」。
    var showsAIPages: Bool {
        get { hiddenPages.isEmpty }
        set { if newValue { hiddenPages = [] } else { Self.hideable.forEach(hidePage) } }
    }
    var activeBoardPage: BoardPage { let layout = activeBoard; return layout.pages[boardIndex(in: layout)] }

    func boardIndex(in layout: BoardLayout) -> Int {
        layout.index(id: boardPageID, fallback: page.boardRole)
    }

    func selectBoardPage(_ index: Int, in layout: BoardLayout) {
        guard layout.pages.indices.contains(index) else { return }
        let selected = layout.pages[index]
        if boardPageID != selected.id { boardPageID = selected.id }
        if let legacy = Page.allCases.first(where: { $0.boardRole == selected.role }), page != legacy { page = legacy }
    }

    func selectBoardPage(role: BoardPageRole) {
        let layout = activeBoard
        if let index = layout.pages.firstIndex(where: { $0.role == role }) { selectBoardPage(index, in: layout) }
    }

    private func replaceBoard(_ value: BoardSettings) -> Bool {
        guard value != board else { return true }
        guard BoardDocument.save(value, to: b) else { return false }
        board = value
        return true
    }

    @discardableResult
    func applyBoard(_ value: BoardSettings) -> Bool {
        let profile = boardCanvas.profile
        let introduced = boardProviders(in: value, profile: profile)
            .subtracting(boardProviders(in: board, profile: profile))
        guard replaceBoard(value) else { return false }
        enableBoardProviders(QuotaProvider.allCases.filter { introduced.contains($0) })
        return true
    }

    private func boardProviders(in value: BoardSettings, profile: BoardProfile) -> Set<QuotaProvider> {
        let layouts = [value.layout(for: profile)] + value.savedLayouts
        return Set(layouts.flatMap(\.pages).flatMap(\.widgets)
            .filter { $0.kind == .quotaProvider }.map(\.config.provider))
    }

    private static func restoreDisabledProviders(from backend: SettingsBackend, storedEnabled: [String]?) -> [String] {
        let key = "disabledExtraProviders"
        if let stored = backend.object(forKey: key) { return stored as? [String] ?? [] }

        let legacyKeys = ["boardLayout", "quotaItems", "quotaSeenItems", "extraPlanLabels", "currentPage"]
        let isLegacyArchive = storedEnabled != nil || legacyKeys.contains { backend.object(forKey: $0) != nil }
        guard isLegacyArchive else {
            backend.set([String](), forKey: key)
            return []
        }

        // 旧存档无法区分未启用和手动关闭，保留启用名单，其余不自动开启。
        let enabledSet = Set(storedEnabled ?? [])
        let disabled = QuotaProvider.allCases
            .filter { !QuotaProvider.cliProviders.contains($0) && !enabledSet.contains($0.rawValue) }
            .map(\.rawValue)
        backend.set(disabled, forKey: key)
        return disabled
    }

    @discardableResult
    func saveBoard(_ layout: BoardLayout?, for profile: BoardProfile) -> Bool {
        var value = board
        value.save(layout, for: profile)
        return replaceBoard(value)
    }

    func selectBoardPreset(_ preset: BoardPreset) {
        guard board.preset != preset else { return }
        var value = board
        value.preset = preset
        guard replaceBoard(value) else { return }
        let used = boardProviders(in: board, profile: boardCanvas.profile)
        enableBoardProviders(QuotaProvider.allCases.filter { used.contains($0) })
    }

    /// 账号页的明确选择优先于版式自动启用；先记决定，再发布正在启用的名单。
    func setExtraProviderEnabled(_ enabled: Bool, for provider: QuotaProvider) {
        guard !QuotaProvider.cliProviders.contains(provider) else { return }
        let id = provider.rawValue
        if enabled {
            if disabledExtraProviders.contains(id) { disabledExtraProviders.removeAll { $0 == id } }
            if !enabledExtraProviders.contains(id) { enabledExtraProviders.append(id) }
        } else {
            if !disabledExtraProviders.contains(id) { disabledExtraProviders.append(id) }
            if enabledExtraProviders.contains(id) { enabledExtraProviders.removeAll { $0 == id } }
        }
    }

    private func enableBoardProviders(_ providers: [QuotaProvider]) {
        var enabled = enabledExtraProviders
        for provider in providers where !QuotaProvider.cliProviders.contains(provider)
            && !disabledExtraProviders.contains(provider.rawValue) && !enabled.contains(provider.rawValue) {
            enabled.append(provider.rawValue)
        }
        if enabled != enabledExtraProviders { enabledExtraProviders = enabled }
    }

    private func syncPalette() {
        T.palette = backdrop.resolved(systemIsDark: systemIsDark).onScreen
    }

    /// 字体、配色、文字颜色一变，副屏整棵视图重建（这些值是全局的，SwiftUI 看不出变化）。
    var renderKey: String {
        "\(T.palette.name)|\(language.rawValue)|\(coverTint.rawValue)|\(fontScheme.rawValue)|\(globalFont)|\(fontWeightAdjust)|\(fontBevel)|\(japaneseFont)|\(textColor.description)"
    }

    private func syncType() {
        typeSettings = TypeSettings(scheme: fontScheme, globalFont: globalFont,
                                    weightAdjust: fontWeightAdjust, bevel: fontBevel, japanese: japaneseFont)
    }

    private func persistColor() {
        let n = NSColor(textColor).usingColorSpace(.sRGB) ?? .white
        b.set(Double(n.redComponent), forKey: "textR")
        b.set(Double(n.greenComponent), forKey: "textG")
        b.set(Double(n.blueComponent), forKey: "textB")
    }
}

enum MusicRight: String, CaseIterable, Identifiable {
    case lyrics, visualizer
    var id: String { rawValue }
    var title: String { self == .lyrics ? L("滚动歌词", "Lyrics") : L("真实频谱", "Live spectrum") }
}

/// 消费页样式：总环（默认）/ 排行 / 趋势。
enum CostStyle: String, CaseIterable, Identifiable {
    case ring, rank, trend
    var id: String { rawValue }
    var title: String {
        switch self { case .ring: L("总环", "Ring"); case .rank: L("排行", "Ranking"); case .trend: L("趋势", "Trend") }
    }
}

enum FontChoices {
    static let japanese = [JapaneseFont.bundled, "Hiragino Sans", "Hiragino Mincho ProN", "YuGothic", "Klee"]
    private static let curatedGlobal = [
        "PingFang SC", "Hiragino Sans", "STHeiti", "Songti SC", "Kaiti SC",
        "Helvetica Neue", "Avenir Next", "Menlo",
    ]

    /// 全局字体列表：首位固定为内嵌阿里妈妈方圆体，其后为常用中英系统字体与本机已安装字体家族。
    static func global(current: String, snapshot: Bool = false) -> [String] {
        var list = [GlobalFont.bundled]
        if snapshot {
            list += ["PingFang SC", "Hiragino Sans", "Avenir Next"]
        } else {
            let installed = Set(NSFontManager.shared.availableFontFamilies)
            for name in curatedGlobal where installed.contains(name) && !list.contains(name) {
                list.append(name)
            }
            for name in installed.sorted() where !name.hasPrefix(".") && !list.contains(name) {
                list.append(name)
            }
        }
        if !GlobalFont.isBundled(current), !list.contains(current) {
            list.insert(current, at: 1)
        }
        return list
    }
}

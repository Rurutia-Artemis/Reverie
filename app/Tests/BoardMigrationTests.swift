import Foundation

// 版式带来的来源开关、旧存档升级和首次引导，由 runBoardModelTests() 调用。

func testProviderOptOutAcrossPresets() {
    let backend = MemoryBackend()
    let settings = SettingsStore(backend: backend)
    settings.boardTargetSize = BoardCanvas.classicSize
    var studio = StudioDraftModel(applied: settings.board)
    let deepseek = QuotaProvider.deepseek.rawValue

    studio.selectPreset(.allInOne)
    expectTrue(studio.apply(using: settings.applyBoard), "apply mixed preset")
    expectEqual(settings.enabledExtraProviders, [], "the official mixed preset needs no extra provider")
    studio.edit(deepSeekMixed())
    expectTrue(studio.apply(using: settings.applyBoard), "apply a mixed layout with DeepSeek")
    expectEqual(settings.enabledExtraProviders, [deepseek], "a layout that adds DeepSeek enables it")
    settings.setExtraProviderEnabled(false, for: .deepseek)
    expectEqual(settings.enabledExtraProviders, [], "manually switching off DeepSeek disables it")

    studio.selectPreset(.auto)
    expectTrue(studio.apply(using: settings.applyBoard), "apply auto preset")
    expectEqual(settings.enabledExtraProviders, [], "auto preset respects the disabled source")
    studio.selectPreset(.allInOne)
    expectTrue(studio.apply(using: settings.applyBoard), "apply mixed preset again")
    expectEqual(settings.enabledExtraProviders, [], "reintroduced source stays off")

    let restored = SettingsStore(backend: backend)
    expectEqual(restored.enabledExtraProviders, [], "DeepSeek stays off after reload")
    expectEqual(restored.disabledExtraProviders, [deepseek], "manual opt-out is persisted")
    restored.selectBoardPreset(.auto)
    restored.selectBoardPreset(.allInOne)
    expectEqual(restored.enabledExtraProviders, [], "direct preset selection also respects the stored opt-out")
    restored.setExtraProviderEnabled(true, for: .deepseek)
    expectEqual(restored.enabledExtraProviders, [deepseek], "manual enable takes precedence")
    expectEqual(restored.disabledExtraProviders, [], "manual enable clears the opt-out")
    expectEqual(SettingsStore(backend: backend).disabledExtraProviders, [], "the cleared opt-out survives reload")
    print("ProviderOptOutTests passed")
}

/// 官方混搭现在是 Claude + Codex 两张卡；要测「版式里带着另填密钥的来源」，用 0.2.0 前带 DeepSeek 的排法当草稿。
func deepSeekMixed() -> BoardSettings {
    var board = BoardSettings(preset: .allInOne)
    expectTrue(board.keepDeepSeekMixed(), "the pre-0.2 mixed layout can be pinned as a draft")
    return board
}

func testLegacyProviderOptOutMigration() {
    let deepseek = QuotaProvider.deepseek.rawValue
    let kimi = QuotaProvider.kimi.rawValue
    let mixed = deepSeekMixed()
    let auto = BoardSettings(preset: .auto)
    let extensions = QuotaProvider.allCases.filter { !QuotaProvider.cliProviders.contains($0) }.map(\.rawValue)
    let legacyAutoCode = #"{"custom":{},"preset":"auto","version":1}"#

    let legacyKimi = MemoryBackend()
    legacyKimi.set(legacyAutoCode, forKey: "boardLayout")
    legacyKimi.set([kimi], forKey: "enabledExtraProviders")
    legacyKimi.set(["kimi.balance"], forKey: "quotaSeenItems")
    let restoredKimi = SettingsStore(backend: legacyKimi)
    expectEqual(restoredKimi.board, auto, "restore the legacy auto layout")
    expectTrue(restoredKimi.applyBoard(mixed), "apply mixed after migrating an archive with only Kimi enabled")
    expectEqual(restoredKimi.enabledExtraProviders, [kimi], "legacy nonempty list must not re-enable unseen DeepSeek")
    let reloadedKimi = SettingsStore(backend: legacyKimi)
    expectEqual(reloadedKimi.enabledExtraProviders, [kimi], "keep only Kimi after reopening settings")
    reloadedKimi.setExtraProviderEnabled(true, for: .deepseek)
    expectEqual(reloadedKimi.enabledExtraProviders, [kimi, deepseek], "manual enable adds DeepSeek without changing Kimi")

    let legacyMixed = MemoryBackend()
    legacyMixed.set(#"{"custom":{},"preset":"allInOne","version":1}"#, forKey: "boardLayout")
    legacyMixed.set([String](), forKey: "enabledExtraProviders")
    let restoredMixed = SettingsStore(backend: legacyMixed)
    expectEqual(restoredMixed.board, BoardSettings(preset: .allInOne), "legacy mixed without DeepSeek gets the Codex card")
    expectEqual(restoredMixed.enabledExtraProviders, [], "legacy mixed starts with DeepSeek off")
    expectTrue(restoredMixed.applyBoard(auto), "apply auto after migrating mixed")
    expectEqual(restoredMixed.enabledExtraProviders, [], "DeepSeek stays off in auto")
    expectTrue(restoredMixed.applyBoard(mixed), "return to mixed after upgrading")
    expectEqual(restoredMixed.enabledExtraProviders, [], "upgrading must not resurrect DeepSeek when returning to mixed")
    expectEqual(legacyMixed.object(forKey: "disabledExtraProviders") as? [String], extensions, "persist the full legacy opt-out list")
    expectEqual(SettingsStore(backend: legacyMixed).enabledExtraProviders, [], "legacy opt-out survives reopening settings")

    let legacyAuto = MemoryBackend()
    legacyAuto.set(legacyAutoCode, forKey: "boardLayout")
    legacyAuto.set([String](), forKey: "enabledExtraProviders")
    legacyAuto.set(["kimi.balance", "claude.weekly", "unknown.limit"], forKey: "quotaSeenItems")
    let restoredAuto = SettingsStore(backend: legacyAuto)
    expectTrue(restoredAuto.applyBoard(mixed), "switch from legacy auto to mixed")
    expectEqual(restoredAuto.enabledExtraProviders, [], "legacy explicitly empty list keeps DeepSeek off")
    expectEqual(restoredAuto.disabledExtraProviders, extensions, "disable all extensions not enabled in the legacy archive")
    restoredAuto.setExtraProviderEnabled(true, for: .deepseek)
    expectEqual(restoredAuto.enabledExtraProviders, [deepseek], "manual enable undoes an inferred opt-out")
    expectEqual(restoredAuto.disabledExtraProviders, extensions.filter { $0 != deepseek }, "manual enable leaves other opt-outs alone")

    let legacyDrafts = MemoryBackend()
    var board = mixed
    var ultrawide = mixed.layout(for: .ultrawide)
    let quota = ultrawide.pages[0].widgets.firstIndex { $0.kind == .quotaProvider && $0.config.provider == .deepseek }!
    ultrawide.pages[0].widgets[quota].config.provider = .zai
    board.save(ultrawide, for: .ultrawide)
    board.preset = .auto
    ultrawide.pages[0].widgets[quota].config.provider = .kimi
    board.save(ultrawide, for: .ultrawide)
    board.preset = .allInOne
    expectTrue(BoardDocument.save(board, to: legacyDrafts), "save an active preset and an inactive custom layout")
    legacyDrafts.set([QuotaProvider.zai.rawValue], forKey: "enabledExtraProviders")
    let restoredDrafts = SettingsStore(backend: legacyDrafts)
    expectEqual(restoredDrafts.disabledExtraProviders, extensions.filter { $0 != QuotaProvider.zai.rawValue },
                "only extensions explicitly enabled in the legacy archive remain eligible")
    expectEqual(restoredDrafts.enabledExtraProviders, [QuotaProvider.zai.rawValue], "preserve an enabled provider found in a layout")

    let legacyMarkers: [(String, Any)] = [
        ("boardLayout", legacyAutoCode),
        ("quotaItems", [String]()), ("quotaSeenItems", [String]()),
        ("extraPlanLabels", [String: String]()), ("currentPage", 0),
        ("enabledExtraProviders", [String]()),
    ]
    for (key, value) in legacyMarkers {
        let backend = MemoryBackend()
        backend.set(value, forKey: key)
        let restored = SettingsStore(backend: backend)
        expectEqual(restored.disabledExtraProviders, extensions, "legacy marker \(key) alone disables every extension")
    }

    let fresh = MemoryBackend()
    expectEqual(SettingsStore(backend: fresh).disabledExtraProviders, [], "blank archives start with no opt-outs")
    expectEqual(fresh.object(forKey: "disabledExtraProviders") as? [String], [], "initialization records the blank archive")
    let restoredFresh = SettingsStore(backend: fresh)
    expectTrue(restoredFresh.applyBoard(mixed), "a layout with DeepSeek still enables it after restarting a fresh install")
    expectEqual(restoredFresh.enabledExtraProviders, [deepseek], "fresh archives are not mistaken for legacy after defaults are written")

    let current = MemoryBackend()
    current.set([String](), forKey: "enabledExtraProviders")
    current.set([String](), forKey: "disabledExtraProviders")
    let restoredCurrent = SettingsStore(backend: current)
    expectTrue(restoredCurrent.applyBoard(mixed), "apply mixed with an existing empty opt-out record")
    expectEqual(restoredCurrent.enabledExtraProviders, [deepseek], "an existing empty opt-out list is not migrated")
    // 正用着原版混搭又连着 DeepSeek 的：升级后画面不变，只做一次。
    let inUse = MemoryBackend()
    inUse.set(#"{"custom":{},"preset":"allInOne","version":1}"#, forKey: "boardLayout")
    inUse.set([deepseek], forKey: "enabledExtraProviders")
    let kept = SettingsStore(backend: inUse)
    for profile in BoardProfile.allCases {
        expectEqual(kept.board.layout(for: profile).pages[0].widgets, BoardLayout.mixedWithDeepSeek(profile).pages[0].widgets,
                    "\(profile) keeps the DeepSeek card through the upgrade")
    }
    expectEqual(kept.enabledExtraProviders, [deepseek], "the upgrade leaves DeepSeek connected")
    expectEqual(SettingsStore(backend: inUse).board, kept.board, "the pinned layout is saved")
    let official = BoardSettings(preset: .allInOne)
    expectTrue(kept.applyBoard(official), "go back to the official mixed layout")
    expectEqual(SettingsStore(backend: inUse).board, official, "the upgrade never runs twice")
    print("LegacyProviderOptOutMigrationTests passed")
}

func testStudioLanding() {
    let engine = MagneticGridEngine(grid: .standard(.ultrawide), canvas: BoardCanvas.classicSize)
    func center(_ slot: GridSlot) -> CGPoint { let f = engine.frame(slot); return CGPoint(x: f.midX, y: f.midY) }
    let first = GridSlot(col: 0, row: 0, colSpan: 1, rowSpan: 1)
    let free = StudioDraftModel.landing(.clock, at: center(first), engine: engine, widgets: [])
    expectTrue(free.map { $0.col == 0 && $0.row == 0 } ?? false, "dropping on the first cell of an empty page lands there")
    expectTrue(StudioDraftModel.landing(.clock, at: CGPoint(x: -20, y: 10), engine: engine, widgets: []) == nil, "outside the screen lands nowhere")
    // 只剩一个空格：放得下就缩成一格放进去，满了就不放。
    let columns = engine.grid.columns
    let left = BoardWidget(id: "left", kind: .quotaProvider, surface: .card, slot: .init(col: 0, row: 0, colSpan: columns - 1, rowSpan: 2))
    let below = BoardWidget(id: "below", kind: .clock, surface: .card, slot: .init(col: columns - 1, row: 1, colSpan: 1, rowSpan: 1))
    let hole = GridSlot(col: columns - 1, row: 0, colSpan: 1, rowSpan: 1)
    expectEqual(StudioDraftModel.landing(.clock, at: center(hole), engine: engine, widgets: [left, below]), hole, "the last free cell is used")
    expectTrue(StudioDraftModel.landing(.clock, at: center(first), engine: engine, widgets: [left, below]) == nil, "never lands on top of another widget")
    print("StudioLandingTests passed")
}

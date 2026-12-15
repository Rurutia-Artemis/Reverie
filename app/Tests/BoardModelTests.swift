import Foundation

func runBoardModelTests() {
    testBoardRedesign()
    testStudioDraft()
    testProviderOptOutAcrossPresets()
    testLegacyProviderOptOutMigration()
    testStudioQuotaPreview()
    testLegacyUltrawideGridMigration()
    testPublicLaunchSettingsDefaultsAndMigration()
    MainActor.assumeIsolated { testStudioClassicFrames() }
    let screens: [(CGSize, BoardProfile, CGSize)] = [
        (.init(width: 2304, height: 528), .ultrawide, .init(width: 2304, height: 528)),
        (.init(width: 1920, height: 440), .ultrawide, .init(width: 2304, height: 528)),
        (.init(width: 2600, height: 1000), .ultrawide, .init(width: 1373, height: 528)),
        (.init(width: 2599, height: 1000), .landscape, .init(width: 1871, height: 720)),
        (.init(width: 800, height: 480), .landscape, .init(width: 1200, height: 720)),
        (.init(width: 2560, height: 1440), .landscape, .init(width: 1280, height: 720)),
        (.init(width: 3840, height: 2160), .landscape, .init(width: 1280, height: 720)),
        (.init(width: 1550, height: 1000), .landscape, .init(width: 1116, height: 720)),
        (.init(width: 1150, height: 1000), .square, .init(width: 883, height: 768)),
        (.init(width: 1024, height: 768), .square, .init(width: 1024, height: 768)),
        (.init(width: 720, height: 1280), .portrait, .init(width: 720, height: 1280)),
        (.init(width: 300, height: 1000), .portrait, .init(width: 720, height: 1800)),
    ]
    for (physical, profile, virtual) in screens {
        let canvas = BoardCanvas(screen: physical)
        expectEqual(canvas.profile, profile, "ratio band for \(physical)")
        expectEqual(canvas.size, virtual, "virtual canvas for \(physical)")
    }
    expectEqual(BoardCanvas.snapshotSize("1280x720"), CGSize(width: 1280, height: 720), "snapshot dimensions")
    expectEqual(BoardCanvas.snapshotSize("1280x"), BoardCanvas.classicSize, "reject malformed dimensions")
    expectEqual(BoardCanvas.snapshotSize("-1x528"), BoardCanvas.classicSize, "reject negative dimensions")

    for preset in BoardPreset.allCases {
        for profile in BoardProfile.allCases {
            let layout = BoardLayout.official(preset, profile: profile)
            expectTrue(layout.valid(for: profile), "valid preset \(preset) at \(profile)")
            expectEqual(layout.pages.count, preset == .allInOne ? 1 : 3, "official page count")
            expectFalse(layout.pages.contains(where: { $0.widgets.isEmpty }), "official page is not empty")
        }
    }

    let classic = BoardCanvas(screen: BoardCanvas.classicSize)
    var board = BoardLayout.official(.auto, profile: .ultrawide)
    expectTrue(board.pages.allSatisfy { $0.rendersClassic(on: classic) }, "unmodified auto layout uses classic tracks")
    expectFalse(board.pages[0].rendersClassic(on: BoardCanvas(screen: .init(width: 2000, height: 600))),
                "different ultrawide ratio does not use exact tracks")
    var edited = board.pages[1]
    expectEqual(edited.widgets.map(\.kind), [.statusOverview, .clock, .quotaProvider, .quotaProvider, .quotaProvider],
                "classic rail stores two separate widgets")
    board.changePage(edited)
    expectTrue(board.pages[1].rendersClassic(on: classic), "a no-op edit leaves the classic track intact")
    edited.widgets[0].config.showTodayCost = false
    board.changePage(edited)
    expectFalse(board.pages[1].rendersClassic(on: classic), "an internal setting switches this page to the grid")
    expectTrue(board.pages[0].rendersClassic(on: classic), "editing one page keeps the other classic pages")

    let grid = MagneticGrid.standard(.ultrawide)
    let engine = MagneticGridEngine(grid: grid, canvas: classic.size)
    let first = GridSlot(col: 0, row: 0, colSpan: 3, rowSpan: 2)
    let last = GridSlot(col: grid.columns - 3, row: 0, colSpan: 3, rowSpan: 2)
    expectEqual(engine.frame(first).minX, 24, "left margin")
    expectEqual(engine.frame(last).maxX, 2280, "right margin")
    expectEqual(engine.frame(last).maxY, 504, "bottom margin")
    let target = engine.frame(last).origin
    let snapped = engine.snap(origin: CGPoint(x: target.x - 12, y: target.y + 10), keeping: first)
    expectEqual(snapped, last, "drag snaps to nearest grid origin")
    let occupied = [BoardWidget(id: "one", kind: .quotaProvider, surface: .card, slot: first),
                    BoardWidget(id: "two", kind: .quotaProvider, surface: .card, slot: last)]
    expectFalse(grid.canPlace(last, in: occupied), "overlap is rejected")
    expectTrue(grid.canPlace(last, in: occupied, ignoring: "two"), "ignore the widget that is moving")
    expectEqual(grid.nearest(last, in: occupied, ignoring: "one"), GridSlot(col: grid.columns - 6, row: 0, colSpan: 3, rowSpan: 2),
                "collision locates nearest vacant slot")
    var larger = last
    let span = grid.span(for: .large, kind: .quotaProvider)
    (larger.colSpan, larger.rowSpan) = (span.columns, span.rows)
    expectFalse(grid.canPlace(larger, in: occupied, ignoring: "two"), "resizing cannot cross the edge")
    expectEqual(grid.nearest(larger, in: occupied, ignoring: "two")?.col, grid.columns - span.columns, "large slot can shift inside edge")
    let full = BoardWidget(kind: .costDetail, surface: .card, slot: .init(col: 0, row: 0, colSpan: grid.columns, rowSpan: 2))
    expectEqual(grid.nearest(last, in: [full]), nil, "full board rejects placement")

    let global = ["codex.weekly", "deepseek.balance", "codex.credits"]
    var config = WidgetConfig(provider: .codex)
    expectEqual(config.quotaIDs(global: global), ["codex.weekly", "codex.credits"], "per-provider global selection")
    config.selectedItems = ["deepseek.balance", "codex.credits", "codex.credits", "codex.weekly", "codex.fiveHour", "codex.resets", "codex.codeReview"]
    expectEqual(config.quotaIDs(global: global), ["codex.credits", "codex.weekly", "codex.fiveHour", "codex.resets"],
                "independent selection preserves order and caps at four")
    config.selectedItems = []
    expectEqual(config.quotaIDs(global: global), [], "an empty independent selection does not inherit global items")

    expectEqual(board.turned(from: 0, by: -1), 2, "back wraps to last page")
    expectEqual(board.turned(from: 2, by: 1), 0, "forward wraps to first page")
    board.pages.append(BoardPage(id: "four"))
    expectEqual(board.turned(from: 0, by: -1), 3, "new page increases wrap count")
    expectEqual(board.index(id: "four", fallback: .quota), 3, "custom ID takes precedence")
    expectEqual(board.index(id: "deleted", fallback: .quota), 1, "unknown ID falls back to legacy page")
    expectEqual(BoardLayout.official(.allInOne, profile: .portrait).turned(from: 0, by: 1), 0, "single page stays selected")

    let settings = BoardSettings(preset: .auto, custom: [.ultrawide: board, .portrait: .official(.allInOne, profile: .portrait)])
    let code = settings.code() ?? ""
    expectEqual(BoardSettings(code: code), settings, "export/import recreates all pages and options")
    expectEqual(BoardSettings(code: code)?.code(), code, "export code is deterministic")
    expectFalse(code.contains("\n"), "layout code is compact")
    var broken = board
    broken.pages[1].widgets[1].slot = broken.pages[1].widgets[0].slot
    let overlap = BoardSettings(custom: [.ultrawide: broken]).code() ?? ""
    expectEqual(BoardSettings(code: overlap), nil, "import rejects colliding tiles")
    broken.pages[1].widgets[1].slot.colSpan = Int.max
    expectEqual(BoardSettings(code: BoardSettings(custom: [.ultrawide: broken]).code() ?? ""), nil, "invalid span is rejected safely")
    expectEqual(BoardSettings(code: "{}"), nil, "invalid JSON shape is rejected")
    expectEqual(BoardSettings(code: code.replacingOccurrences(of: "\"version\":1", with: "\"version\":2")), nil, "reject unknown format")
    var switching = BoardSettings()
    var savedWide = switching.layout(for: .ultrawide)
    savedWide.pages.append(BoardPage(id: "my-wide-page"))
    switching.save(savedWide, for: .ultrawide)
    switching.preset = .allInOne
    expectEqual(switching.layout(for: .ultrawide).pages.count, 1, "explicit preset uses its own layout")
    var mixed = switching.layout(for: .landscape)
    mixed.pages.append(BoardPage(id: "my-mix-page"))
    switching.save(mixed, for: .landscape)
    switching.preset = .auto
    expectEqual(switching.layout(for: .ultrawide), savedWide, "switching retains the former preset draft")
    switching.save(nil, for: .ultrawide)
    expectEqual(switching.layout(for: .ultrawide).pages.count, 3, "reset removes only this preset and profile override")
    switching.preset = .allInOne
    expectEqual(switching.layout(for: .landscape), mixed, "another preset and profile draft survives reset")
    expectEqual(switching, switching.code().flatMap(BoardSettings.init(code:)), "drafts persist through JSON")
    let mixedPage = mixed.pages[0]
    expectTrue(mixedPage.hasMusic && !mixedPage.onlyMusic, "mixed boards get music palette but not whole-screen standby")
    expectTrue(savedWide.pages[0].onlyMusic, "music-only board can show whole-screen standby")
    expectFalse(BoardPage().onlyMusic, "empty board is not music-only")
    let weekBars = BoardBarAppearance(period: .week), monthBars = BoardBarAppearance(period: .month)
    expectEqual(weekBars.maximumWidth, 42, "weekly bars do not grow with slot width")
    expectEqual(monthBars.maximumWidth, 20, "monthly bars are slimmer")
    expectEqual(weekBars.cornerRadius, 12, "weekly bar rounding")
    expectEqual(monthBars.cornerRadius, 8, "monthly bar rounding")
    expectEqual(weekBars.opacity(isToday: false), 0.58, "older bars are muted")
    expectEqual(weekBars.opacity(isToday: true), 1, "today is full strength")
    try! testBoardDocumentPersistence()
    print("BoardModelTests passed (\(BoardPreset.allCases.count) presets × \(BoardProfile.allCases.count) profiles)")
}

private final class DiskBoardFixture: SettingsBackend {
    let file: URL

    init(_ file: URL) { self.file = file }

    func object(forKey key: String) -> Any? { try? String(contentsOf: file, encoding: .utf8) }
    func set(_ value: Any?, forKey key: String) {
        try! Data((value as! String).utf8).write(to: file, options: .atomic)
    }
}

private func testBoardDocumentPersistence() throws {
    let file = FileManager.default.temporaryDirectory.appendingPathComponent("reverie-board-\(UUID()).json")
    defer { try? FileManager.default.removeItem(at: file) }
    let backend = DiskBoardFixture(file)
    let grid = MagneticGrid.standard(.ultrawide)
    let title = String(repeating: "草", count: 121)
    let status = BoardWidget(id: "status", kind: .statusOverview, surface: .card,
                             slot: .init(col: 0, row: 0, colSpan: 1, rowSpan: 1),
                             config: WidgetConfig(customTitle: title, selectedItems: [""]))
    let clock = BoardWidget(id: "clock", kind: .clock, surface: .card,
                            slot: .init(col: 1, row: 0, colSpan: 1, rowSpan: 1))
    let firstPage = BoardPage(id: "first", widgets: [status, clock])
    var wide = BoardLayout(grid: grid, pages: [firstPage])
    let longTitle = BoardSettings(custom: [.ultrawide: wide])
    expectEqual(BoardSettings(code: longTitle.code()!), nil, "new imports still reject a 121-character title")
    backend.set(longTitle.code()!, forKey: "boardLayout")
    var edited = BoardDocument.restore(from: DiskBoardFixture(file))!
    expectEqual(edited, longTitle, "startup keeps a legacy 121-character title")
    wide.pages[0].widgets[1].config.showDate = false
    wide.pages.append(BoardPage(id: "new-page"))
    edited.save(wide, for: .ultrawide)
    expectTrue(BoardDocument.save(edited, to: backend), "a legacy long title does not prevent other edits or new pages")
    expectEqual(BoardDocument.restore(from: DiskBoardFixture(file)), edited, "restart preserves the title and the edits")

    wide.pages[0].widgets[0].config.customTitle = "OK"
    for i in wide.pages.count...BoardDocument.maxPages { wide.pages.append(BoardPage(id: "legacy-page-\(i)")) }
    let manyPages = BoardSettings(custom: [.ultrawide: wide])
    expectEqual(BoardSettings(code: manyPages.code()!), nil, "new imports still limit a layout to 16 pages")
    backend.set(manyPages.code()!, forKey: "boardLayout")
    expectEqual(BoardDocument.restore(from: DiskBoardFixture(file)), manyPages, "startup preserves all 17 legacy pages")
    expectTrue(BoardDocument.save(manyPages, to: backend), "storage accepts 17 pages when the layout remains valid")

    wide.pages = Array(wide.pages.prefix(BoardDocument.maxPages - 1))
    var largeLegacy = BoardSettings(custom: [.ultrawide: wide])
    let legacyBytes = 1_047_976
    wide.pages[0].widgets[0].config.planBadgeProvider = wide.pages[0].widgets[0].config.provider
    wide.pages[0].widgets[0].config.planBadge = ""
    largeLegacy.save(wide, for: .ultrawide)
    wide.pages[0].widgets[0].config.planBadge = String(repeating: "B", count: legacyBytes - largeLegacy.code()!.utf8.count)
    largeLegacy.save(wide, for: .ultrawide)
    let legacyCode = largeLegacy.code()!
    expectEqual(legacyCode.utf8.count, legacyBytes, "fixture matches the reported legacy size")
    expectEqual(BoardSettings(code: legacyCode), largeLegacy, "a valid external code can still be just under 1 MiB")
    backend.set(legacyCode, forKey: "boardLayout")
    edited = BoardDocument.restore(from: DiskBoardFixture(file))!
    expectEqual(edited, largeLegacy, "startup restores the near-1 MiB legacy archive from disk")
    edited.preset = .allInOne
    expectTrue(BoardDocument.save(edited, to: backend), "switching presets leaves the old draft on disk")
    var mixed = edited.layout(for: .landscape)
    mixed.pages.append(BoardPage(id: "mixed-new-page"))
    edited.save(mixed, for: .landscape)
    let storedCode = edited.code()!
    expectTrue(storedCode.utf8.count > 1_050_000, "a new page grows the local document past the old limit")
    expectEqual(BoardSettings(code: storedCode), nil, "external input still enforces 1 MiB")
    expectTrue(BoardDocument.save(edited, to: backend), "local edits can exceed the old import cap")
    let restored = BoardDocument.restore(from: DiskBoardFixture(file))
    expectEqual(restored, edited, "restart recovers all drafts, including the new page")
    var reselected = restored!
    reselected.preset = .auto
    expectEqual(reselected.layout(for: .ultrawide), wide, "switching back returns the unchanged legacy draft")

    var invalid = edited
    var invalidLayout = mixed
    invalidLayout.pages[0].widgets[0].slot.colSpan = Int.max
    invalid.save(invalidLayout, for: .landscape)
    expectFalse(BoardDocument.save(invalid, to: backend), "invalid geometry cannot overwrite storage")
    invalidLayout = mixed
    invalidLayout.pages[0].widgets[0].config.selectedItems = [String(repeating: "B", count: BoardDocument.storageMaxBytes)]
    invalid.save(invalidLayout, for: .landscape)
    expectFalse(BoardDocument.save(invalid, to: backend), "a document above 8 MiB cannot overwrite storage")
    expectEqual(try String(contentsOf: file, encoding: .utf8), storedCode, "rejected edits leave valid stored bytes unchanged")
}

private func testStudioDraft() {
    let backend = MemoryBackend()
    let settings = SettingsStore(backend: backend)
    settings.boardTargetSize = BoardCanvas.classicSize
    let applied = settings.board
    let oldPage = settings.activeBoardPage.id
    let profile = BoardProfile.ultrawide
    let grid = MagneticGrid.standard(profile)
    var studio = StudioDraftModel(applied: applied)
    var layout = studio.draft.layout(for: profile)
    var page = layout.pages[2]
    let widget = BoardWidget(id: "wide", kind: .costDetail, surface: .card,
                             slot: .init(col: 0, row: 0, colSpan: 8, rowSpan: 1))
    page.widgets = [widget]
    for span in 1...grid.columns {
        page.widgets[0].slot = StudioDraftModel.resizedSlot(page.widgets[0], to: span, axis: .horizontal,
                                                           grid: grid, widgets: page.widgets)
        expectEqual(page.widgets[0].slot.colSpan, span, "draft supports every column span")
        layout.changePage(page)
        studio.save(layout, for: profile)
    }
    expectEqual(settings.board, applied, "editing a page does not touch active settings")
    expectEqual(settings.activeBoardPage.id, oldPage, "editing does not flip the physical display")
    expectEqual(BoardDocument.restore(from: backend), nil, "draft does not write to storage")

    let full = studio.draft
    studio.undo()
    expectEqual(studio.draft.layout(for: profile).pages[2].widgets[0].slot.colSpan, grid.columns - 1, "undo restores previous span")
    studio.redo()
    expectEqual(studio.draft, full, "redo restores exact draft")

    let obstacle = BoardWidget(id: "block", kind: .clock, surface: .transparent,
                               slot: .init(col: 8, row: 0, colSpan: 1, rowSpan: 1))
    let capped = StudioDraftModel.resizedSlot(widget, to: 12, axis: .horizontal, grid: grid, widgets: [widget, obstacle])
    expectEqual(capped, widget.slot, "resize clamps at collision without relocating")
    let taller = StudioDraftModel.resizedSlot(widget, to: 2, axis: .vertical, grid: grid, widgets: [widget, obstacle])
    expectEqual(taller.rowSpan, 2, "height expands independently")
    let below = BoardWidget(id: "below", kind: .clock, surface: .transparent,
                            slot: .init(col: 7, row: 1, colSpan: 1, rowSpan: 1))
    expectEqual(StudioDraftModel.resizedSlot(widget, to: 2, axis: .vertical, grid: grid, widgets: [widget, below]),
                widget.slot, "height clamps at collision")

    studio.selectPreset(.auto)
    expectEqual(studio.draft, full, "reselecting the same preset keeps its edits")
    studio.selectPreset(.allInOne)
    studio.selectPreset(.auto)
    expectEqual(studio.draft, full, "switching presets back and forth keeps each draft")
    studio.undo(); studio.undo()
    expectEqual(studio.draft, full, "preset switches are reversible")
    var shifted = widget
    shifted.slot = .init(col: 4, row: 0, colSpan: 3, rowSpan: 1)
    let leading = StudioDraftModel.resizedSlot(shifted, to: 5, axis: .horizontal, fromLeading: true, grid: grid, widgets: [shifted])
    expectEqual(leading, GridSlot(col: 2, row: 0, colSpan: 5, rowSpan: 1), "left handle grows left and keeps the right edge")
    studio.restore(profile)
    expectEqual(studio.draft.layout(for: profile), BoardLayout.official(.auto, profile: profile), "restore replaces current profile")
    studio.undo()
    studio.selectPreset(.allInOne)
    expectEqual(settings.enabledExtraProviders, [], "preset preview does not enable providers")
    expectEqual(studio.draft.layout(for: profile).pages.count, 1, "switching presets uses the official layout")
    studio.undo()
    expectEqual(studio.draft, full, "undo returns to prior preset and its edits")
    expectEqual(settings.board, applied, "preset preview and restore never publish")

    expectFalse(studio.apply(using: { _ in false }), "apply failure leaves the draft")
    expectEqual(studio.draft, full, "failed apply does not drop edits")
    expectTrue(studio.apply(using: settings.applyBoard), "apply commits explicitly")
    expectEqual(settings.board, full, "applied board is the exact draft")
    expectEqual(SettingsStore(backend: backend).board, full, "applied board reloads from storage")
    studio.restore(profile)
    studio.discard(to: settings.board)
    expectEqual(studio.draft, full, "discard returns to current physical configuration")
    studio.undo()
    expectFalse(studio.draft == full, "discard can be undone")
    studio.redo()
    expectEqual(studio.draft, full, "redo repeats the discard")

    for n in 0..<45 {
        var next = studio.draft
        var page = layout.pages[2]
        page.widgets[0].config.customTitle = "draft \(n)"
        layout.changePage(page)
        next.save(layout, for: profile)
        studio.edit(next)
    }
    expectEqual(studio.undoStack.count, 40, "history keeps only 40 steps")
    for _ in 0..<45 { studio.undo() }
    expectEqual(studio.redoStack.count, 40, "redo history is bounded")
    studio.selectPreset(.allInOne)
    expectTrue(studio.redoStack.isEmpty, "a new edit clears redo history")
    expectTrue(studio.apply(using: settings.applyBoard), "apply enables providers for an unedited mixed preset")
    expectTrue(settings.enabledExtraProviders.contains(QuotaProvider.deepseek.rawValue), "the officially mixed screen includes DeepSeek")
    settings.setExtraProviderEnabled(false, for: .deepseek)
    var mixed = settings.activeBoard
    var mixedPage = mixed.pages[0]
    let clock = mixedPage.widgets.firstIndex { $0.kind == .clock }!
    mixedPage.widgets[clock].config.showDate.toggle()
    mixed.changePage(mixedPage)
    studio.save(mixed, for: profile)
    expectTrue(studio.apply(using: settings.applyBoard), "apply a clock change with DeepSeek switched off")
    expectEqual(settings.enabledExtraProviders, [], "applying a draft must not re-enable a manually disabled provider")
    expectTrue(studio.apply(using: settings.applyBoard), "reapplying the same document is safe")
    expectEqual(SettingsStore(backend: backend).enabledExtraProviders, [], "manual disable survives reload")

    let provider = mixedPage.widgets.firstIndex { $0.kind == .quotaProvider && $0.config.provider == .claude }!
    mixedPage.widgets[provider].config.provider = .kimi
    mixed.changePage(mixedPage)
    studio.save(mixed, for: profile)
    expectTrue(studio.apply(using: settings.applyBoard), "apply a newly added provider")
    expectEqual(settings.enabledExtraProviders, [QuotaProvider.kimi.rawValue], "only the newly introduced provider is enabled")
    print("StudioDraftTests passed")
}

private func testProviderOptOutAcrossPresets() {
    let backend = MemoryBackend()
    let settings = SettingsStore(backend: backend)
    settings.boardTargetSize = BoardCanvas.classicSize
    var studio = StudioDraftModel(applied: settings.board)
    let deepseek = QuotaProvider.deepseek.rawValue

    studio.selectPreset(.allInOne)
    expectTrue(studio.apply(using: settings.applyBoard), "apply mixed preset")
    expectEqual(settings.enabledExtraProviders, [deepseek], "first mixed preset enables DeepSeek")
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

private func testLegacyProviderOptOutMigration() {
    let deepseek = QuotaProvider.deepseek.rawValue
    let kimi = QuotaProvider.kimi.rawValue
    let mixed = BoardSettings(preset: .allInOne)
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
    expectEqual(restoredMixed.board, mixed, "restore the legacy mixed layout")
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
    expectTrue(restoredFresh.applyBoard(mixed), "first mixed preset still auto-enables DeepSeek after restarting a fresh install")
    expectEqual(restoredFresh.enabledExtraProviders, [deepseek], "fresh archives are not mistaken for legacy after defaults are written")

    let current = MemoryBackend()
    current.set([String](), forKey: "enabledExtraProviders")
    current.set([String](), forKey: "disabledExtraProviders")
    let restoredCurrent = SettingsStore(backend: current)
    expectTrue(restoredCurrent.applyBoard(mixed), "apply mixed with an existing empty opt-out record")
    expectEqual(restoredCurrent.enabledExtraProviders, [deepseek], "an existing empty opt-out list is not migrated")
    print("LegacyProviderOptOutMigrationTests passed")
}

private func testStudioQuotaPreview() {
    let before = T.palette
    var config = WidgetConfig(provider: .codex)
    let global = ["claude.weekly", "codex.weekly", "codex.credits"]
    let normal = StudioQuotaPreview.make(config: config, selected: global, titles: [:], known: [], showUsed: false)
    expectEqual(normal.cards.map(\.id), ["codex.weekly", "codex.credits"], "preview follows the globally selected provider items")

    config.selectedItems = ["codex.customPercent", "codex.customBalance", "codex.weekly"]
    let known = [QuotaItem(id: "codex.customBalance", provider: .codex, title: "Example units",
                           value: .balance(amount: 99, unit: "USD"))]
    let custom = StudioQuotaPreview.make(config: config, selected: global,
                                        titles: ["codex.customPercent": "Custom limit"], known: known, showUsed: true)
    expectEqual(custom.cards.map(\.id), config.selectedItems!, "unknown custom items are represented in the original order")
    expectEqual(custom.cards.first?.title, "Custom limit", "saved custom titles are shown")
    expectEqual(custom.cards[1].value, .balance(amount: 24, unit: "USD"), "keep the unit but never copy the live balance")
    expectTrue(custom.showUsed, "preview follows the amount mode")
    expectEqual(T.palette, before, "building sample cards leaves physical display palette untouched")
}

private func testBoardRedesign() {
    // 拖到空位直接放；压住一块就对调；太远找不到空位就不动。
    let grid = MagneticGrid.standard(.ultrawide)
    let a = BoardWidget(id: "a", kind: .clock, surface: .card, slot: .init(col: 0, row: 0, colSpan: 2, rowSpan: 1))
    let b = BoardWidget(id: "b", kind: .clock, surface: .card, slot: .init(col: 4, row: 0, colSpan: 2, rowSpan: 1))
    let c = BoardWidget(id: "c", kind: .clock, surface: .card, slot: .init(col: 6, row: 0, colSpan: 3, rowSpan: 1))
    expectEqual(grid.drop(a, at: .init(col: 0, row: 1, colSpan: 2, rowSpan: 1), in: [a, b, c]),
                .place(.init(col: 0, row: 1, colSpan: 2, rowSpan: 1)), "drop on a vacant slot")
    expectEqual(grid.drop(a, at: .init(col: 4, row: 0, colSpan: 2, rowSpan: 1), in: [a, b, c]),
                .swap("b", .init(col: 4, row: 0, colSpan: 2, rowSpan: 1), .init(col: 0, row: 0, colSpan: 2, rowSpan: 1)),
                "same-size widgets swap places")
    expectEqual(grid.drop(b, at: .init(col: 6, row: 0, colSpan: 2, rowSpan: 1), in: [a, b, c]),
                .swap("c", .init(col: 7, row: 0, colSpan: 2, rowSpan: 1), .init(col: 4, row: 0, colSpan: 3, rowSpan: 1)),
                "same-row widgets of different width trade the shared run")
    // 铺满整板：前面每块 2 列，最后一块吃掉剩下的列。
    let pairs = grid.columns / 2 - 1
    let fullRow = (0..<pairs).map { i in
        BoardWidget(id: "w\(i)", kind: .clock, surface: .card, slot: .init(col: i * 2, row: 0, colSpan: 2, rowSpan: 2))
    } + [BoardWidget(id: "tail", kind: .clock, surface: .card,
                     slot: .init(col: pairs * 2, row: 0, colSpan: grid.columns - pairs * 2, rowSpan: 2))]
    expectEqual(fullRow.reduce(0) { $0 + $1.slot.colSpan }, grid.columns, "swap fixture fills every column")
    expectEqual(grid.drop(fullRow[0], at: fullRow[pairs - 1].slot, in: fullRow),
                .swap("w\(pairs - 1)", fullRow[pairs - 1].slot, fullRow[0].slot), "a full board still allows swapping")
    let tall = BoardWidget(id: "t", kind: .clock, surface: .card, slot: .init(col: 0, row: 0, colSpan: 1, rowSpan: 2))
    let blockers = (1..<grid.columns).map { i in
        BoardWidget(id: "x\(i)", kind: .clock, surface: .card, slot: .init(col: i, row: 0, colSpan: 1, rowSpan: 1))
    }
    expectEqual(grid.drop(tall, at: .init(col: 9, row: 0, colSpan: 1, rowSpan: 2), in: [tall] + blockers), nil,
                "a crowded drop does not jump far away")

    // 改过又改回原样的经典页回到原版轨道。
    var layout = BoardLayout.official(.auto, profile: .ultrawide)
    let original = layout.pages[0]
    var edited = original
    edited.widgets[0].config.customTitle = "x"
    layout.changePage(edited)
    expectEqual(layout.pages[0].trackMode, .grid, "an edited classic page uses the grid")
    layout.changePage(original)
    expectEqual(layout, BoardLayout.official(.auto, profile: .ultrawide), "reverting an edit restores the classic track")

    // 新字段缺省、旧字段迁移都不能把存档读丢。
    let legacyWidget = #"{"id":"w","kind":"musicCover","surface":"plain","slot":{"col":0,"row":0,"colSpan":2,"rowSpan":2},"config":{"fullBleedLeading":false,"planBadge":"Max"}}"#
    let widget = try? JSONDecoder().decode(BoardWidget.self, from: Data(legacyWidget.utf8))
    expectEqual(widget?.config.cover, .framed, "legacy inset cover becomes framed")
    expectEqual(widget?.config.showPlanBadge, true, "legacy badge text keeps the badge visible")
    expectEqual(widget?.config.planBadge, "Max", "legacy badge text is read, not dropped")
    let bare = #"{"id":"w","kind":"clock","slot":{"col":0,"row":0,"colSpan":1,"rowSpan":1}}"#
    let bareWidget = try? JSONDecoder().decode(BoardWidget.self, from: Data(bare.utf8))
    expectEqual(bareWidget?.config, WidgetConfig(), "missing config uses defaults")
    expectEqual(bareWidget?.surface, WidgetKind.clock.defaultSurface, "missing surface uses the kind default")

    var sixteen = BoardLayout.official(.auto, profile: .landscape)
    sixteen.pages[0].widgets[0].config.customTitle = "legacy"
    var wide = BoardLayout.official(.auto, profile: .ultrawide)
    wide.pages.append(BoardPage(id: "extra"))
    let source = BoardSettings(preset: .allInOne, custom: [.landscape: sixteen, .ultrawide: wide])
    var json = (try? JSONSerialization.jsonObject(with: Data(source.code()!.utf8))) as? [String: Any] ?? [:]
    var drafts = json["presetDrafts"] as? [String: Any] ?? [:]
    drafts["standard16x9"] = drafts.removeValue(forKey: "allInOne")
    json["presetDrafts"] = drafts
    json["preset"] = "standard16x9"
    let legacyCode = String(data: (try? JSONSerialization.data(withJSONObject: json)) ?? Data(), encoding: .utf8) ?? ""
    let migrated = BoardSettings(code: legacyCode)
    expectEqual(migrated?.preset, .auto, "a removed preset falls back to three pages")
    expectEqual(migrated?.layout(for: .landscape), sixteen, "legacy 16:9 drafts move into three pages")
    expectEqual(migrated?.layout(for: .ultrawide), wide, "legacy drafts for other ratios are kept")
    expectEqual(BoardPreset(stored: "classic4x3"), .auto, "unknown stored presets map to three pages")

    // 旧版三页和 16:9 在同一比例各存了一份：正在用的那份当草稿，另一份另存，可换回，存盘再读也不丢。
    var autoDraft = BoardLayout.official(.auto, profile: .landscape)
    autoDraft.pages[0].widgets[0].config.customTitle = "A"
    var sixteenDraft = BoardLayout.official(.auto, profile: .landscape)
    sixteenDraft.pages[0].widgets[0].config.customTitle = "B"
    func legacyConflict(active: String) -> BoardSettings? {
        let a = String(data: try! JSONEncoder().encode([BoardProfile.landscape: autoDraft]), encoding: .utf8)!
        let b = String(data: try! JSONEncoder().encode([BoardProfile.landscape: sixteenDraft]), encoding: .utf8)!
        return BoardSettings(code: #"{"version":1,"preset":"\#(active)","custom":\#(a),"presetDrafts":{"standard16x9":\#(b)}}"#)
    }
    var conflict = legacyConflict(active: "standard16x9")
    expectEqual(conflict?.layout(for: .landscape), sixteenDraft, "the preset in use wins a legacy conflict")
    expectEqual(conflict?.hasShelved(for: .landscape), true, "the other conflicting draft is shelved")
    expectEqual(legacyConflict(active: "auto")?.layout(for: .landscape), autoDraft, "three pages wins when it was in use")
    var reopened = conflict.flatMap { $0.code() }.flatMap { BoardSettings(code: $0) }
    expectEqual(reopened, conflict, "shelved drafts survive save and reload")
    var tweaked = sixteenDraft
    tweaked.pages[0].widgets[0].config.customTitle = "B2"
    reopened?.save(tweaked, for: .landscape)
    expectEqual(reopened?.swapShelved(for: .landscape), true, "a shelved draft can be swapped in")
    expectEqual(reopened?.layout(for: .landscape), autoDraft, "swapping brings back the other legacy draft")
    expectEqual(reopened?.swapShelved(for: .landscape), true, "and can be swapped back")
    expectEqual(reopened?.layout(for: .landscape), tweaked, "the edited draft was shelved, not lost")
    conflict?.preset = .allInOne
    expectEqual(conflict?.hasShelved(for: .landscape), false, "shelved drafts belong to three pages only")

    // 旧额度积木的铭牌文字：账号页空着就迁过去；冲突的留在积木里并照旧显示。
    var badgeLayout = BoardLayout.official(.auto, profile: .landscape)
    let quotaIndex = badgeLayout.pages.indices.flatMap { p in badgeLayout.pages[p].widgets.indices.map { (p, $0) } }
        .filter { badgeLayout.pages[$0.0].widgets[$0.1].kind == .quotaProvider }
    expectTrue(quotaIndex.count >= 2, "16:9 has at least two quota widgets")
    for (n, (p, w)) in quotaIndex.prefix(2).enumerated() {
        badgeLayout.pages[p].widgets[w].config.provider = .claude
        badgeLayout.pages[p].widgets[w].config.planBadge = n == 0 ? "Work" : "Home"
        badgeLayout.pages[p].widgets[w].config.planBadgeProvider = .claude
    }
    // 非额度积木上残留的旧字段不能改账号设置。
    if let (p, w) = badgeLayout.pages.indices.flatMap({ p in badgeLayout.pages[p].widgets.indices.map { (p, $0) } })
        .first(where: { badgeLayout.pages[$0.0].widgets[$0.1].kind != .quotaProvider }) {
        badgeLayout.pages[p].widgets[w].config.planBadge = "Cover"
        badgeLayout.pages[p].widgets[w].config.planBadgeProvider = .codex
    }
    let badgeBackend = MemoryBackend()
    BoardDocument.save(BoardSettings(custom: [.landscape: badgeLayout]), to: badgeBackend)
    let badgeStore = SettingsStore(backend: badgeBackend)
    expectEqual(badgeStore.claudePlanLabel, "Work", "the first legacy badge moves to the account")
    expectEqual(badgeStore.codexPlanLabel, "", "a stray field on a non-quota widget is ignored")
    expectEqual(badgeBackend.object(forKey: "claudePlanLabel") as? String, "Work", "the moved badge is persisted")
    func quotaBadges(_ settings: BoardSettings?) -> [String] {
        (settings?.layout(for: .landscape).pages.flatMap(\.widgets) ?? [])
            .filter { $0.kind == .quotaProvider }.compactMap(\.config.planBadge)
    }
    expectEqual(quotaBadges(badgeStore.board), ["Home"], "a conflicting badge stays on its widget")
    expectEqual(quotaBadges(BoardDocument.restore(from: badgeBackend)), ["Home"], "the cleaned layout is persisted")
    // 用户清空账号铭牌后重启：不再被旧积木值填回。
    badgeStore.claudePlanLabel = ""
    let restarted = SettingsStore(backend: badgeBackend)
    expectEqual(restarted.claudePlanLabel, "", "migration runs once; a cleared account label stays cleared")
    expectEqual(quotaBadges(restarted.board), ["Home"], "the conflicting copy survives restarts")
    var home = badgeStore.board.layout(for: .landscape).pages.flatMap(\.widgets).first { $0.config.planBadge == "Home" }!
    home.config.provider = .codex
    expectEqual(home.config.legacyPlanBadge, nil, "a legacy badge is not carried to another provider")
    home.config.provider = .claude
    expectEqual(home.config.legacyPlanBadge, "Home", "switching back shows it again")
    expectEqual(badgeStore.adoptLegacyPlanBadge(home).config.planBadge, nil, "adopting clears the widget copy")
    expectEqual(badgeStore.claudePlanLabel, "Home", "adopting moves the text to the account")

    // 连续打字合成一步撤销。
    let settings = SettingsStore(backend: MemoryBackend())
    var studio = StudioDraftModel(applied: settings.board)
    var typed = studio.draft
    var page = typed.layout(for: .landscape)
    for text in ["a", "ab", "abc"] {
        page.pages[0].widgets[0].config.customTitle = text
        typed.save(page, for: .landscape)
        studio.edit(typed, coalesce: "title")
    }
    expectEqual(studio.undoStack.count, 1, "typing one field is one undo step")
    studio.undo()
    expectEqual(studio.draft, settings.board, "one undo removes the whole typed title")

    // 不同处的文字不合并；应用后再打字另起一步。
    studio.edit(typed, coalesce: "auto|landscape|p1|title")
    var other = typed
    var otherPage = other.layout(for: .landscape)
    otherPage.pages[0].widgets[0].config.customTitle = "elsewhere"
    other.save(otherPage, for: .landscape)
    studio.edit(other, coalesce: "auto|landscape|p2|title")
    expectEqual(studio.undoStack.count, 2, "edits on different pages are separate undo steps")
    expectTrue(studio.apply { _ in true }, "apply succeeds")
    var after = other
    otherPage.pages[0].widgets[0].config.customTitle = "elsewhere!"
    after.save(otherPage, for: .landscape)
    studio.edit(after, coalesce: "auto|landscape|p2|title")
    expectEqual(studio.undoStack.count, 3, "typing after apply starts a new undo step")
    studio.undo()
    expectEqual(studio.draft, other, "undo after apply returns to the applied draft")
}

/// 2026-12-13 前存下的带鱼 12 列版式：和旧原版页一模一样的换成新原版页；标着原版却改过的、普通网格页按列边线换到 17 列；越界的存档读不出而不崩。
private func testLegacyUltrawideGridMigration() {
    func decode(_ layout: BoardLayout) -> BoardLayout? {
        guard let data = try? JSONEncoder().encode(layout) else { return nil }
        return try? JSONDecoder().decode(BoardLayout.self, from: data)
    }
    let legacyQuota = BoardLayout.legacyClassicPages.first { $0.role == .quota }!
    var tampered = BoardLayout.legacyClassicPages.first { $0.role == .cost }!
    tampered.widgets[3].config.provider = .codex
    let edited = BoardPage(id: "mine", role: .mixed, trackMode: .grid, widgets: [
        BoardWidget(id: "a", kind: .musicCover, surface: .transparent, slot: GridSlot(col: 0, row: 0, colSpan: 4, rowSpan: 2)),
        BoardWidget(id: "b", kind: .musicControls, surface: .card, slot: GridSlot(col: 4, row: 0, colSpan: 8, rowSpan: 1)),
        BoardWidget(id: "c", kind: .clock, surface: .card, slot: GridSlot(col: 4, row: 1, colSpan: 3, rowSpan: 1)),
        BoardWidget(id: "d", kind: .statusOverview, surface: .card, slot: GridSlot(col: 7, row: 1, colSpan: 5, rowSpan: 1)),
    ])
    let old = BoardLayout(grid: BoardLayout.legacyUltrawideGrid, pages: [legacyQuota, tampered, edited])
    guard let moved = decode(old) else { expectTrue(false, "legacy 12-column layout decodes"); return }
    expectEqual(moved.grid, MagneticGrid.standard(.ultrawide), "legacy ultrawide grid becomes 17 columns")
    expectEqual(moved.pages[0], BoardLayout.classicPages.first { $0.role == .quota }!, "untouched legacy classic page becomes the new classic page")
    expectEqual(moved.pages[1].id, tampered.id, "a changed page marked classic keeps its identity")
    expectEqual(moved.pages[1].trackMode, .grid, "a changed page marked classic is kept as a grid page")
    expectEqual(moved.pages[1].widgets.map(\.id), tampered.widgets.map(\.id), "a changed page keeps its widgets")
    expectEqual(moved.pages[1].widgets[3].config.provider, .codex, "a changed page keeps its widget settings")
    expectEqual(moved.pages[2].widgets.map(\.slot), [
        GridSlot(col: 0, row: 0, colSpan: 6, rowSpan: 2), GridSlot(col: 6, row: 0, colSpan: 11, rowSpan: 1),
        GridSlot(col: 6, row: 1, colSpan: 4, rowSpan: 1), GridSlot(col: 10, row: 1, colSpan: 7, rowSpan: 1),
    ], "edited page keeps shared column edges when scaled to 17 columns")
    expectTrue(moved.valid(for: .ultrawide), "migrated layout is valid with no overlaps")
    for (col, span) in [(0, Int.max), (1, Int.max), (11, 2), (-1, 1)] {
        var broken = edited
        broken.widgets[0].slot = GridSlot(col: col, row: 0, colSpan: span, rowSpan: 1)
        expectTrue(decode(BoardLayout(grid: BoardLayout.legacyUltrawideGrid, pages: [broken])) == nil,
                   "legacy slot col \(col) span \(span) is rejected, not migrated")
    }
    var overlapping = edited
    overlapping.widgets[1].slot = GridSlot(col: 3, row: 0, colSpan: 8, rowSpan: 1)
    expectTrue(decode(BoardLayout(grid: BoardLayout.legacyUltrawideGrid, pages: [overlapping])) == nil,
               "overlapping legacy widgets are rejected")
    let fresh = BoardLayout.official(.auto, profile: .ultrawide)
    expectEqual(decode(fresh), fresh, "a 17-column layout decodes unchanged")

    // 独立的历史样本：照 284b84e 时 12 列带鱼原版三页手写，不经生产代码生成。
    func w(_ kind: String, _ c: Int, _ r: Int, _ cs: Int, _ rs: Int, _ surface: String, _ config: String = #"{"provider":"claude"}"#) -> String {
        #"{"id":"\#(kind)-\#(c)-\#(r)","kind":"\#(kind)","surface":"\#(surface)","slot":{"col":\#(c),"row":\#(r),"colSpan":\#(cs),"rowSpan":\#(rs)},"config":\#(config)}"#
    }
    let t = "transparent", k = "card"
    let costStatus = #"{"provider":"claude","showUpdated":false,"showFastWarn":false,"showCostPeriodAndDelta":true}"#
    let sample = #"{"grid":{"columns":12,"rows":2,"margin":24,"gap":16},"pages":["#
        + #"{"id":"music","role":"music","trackMode":"ultrawideClassic","widgets":["#
        + [w("musicCover", 0, 0, 3, 2, t), w("musicControls", 3, 0, 4, 2, t), w("musicLyrics", 7, 0, 5, 2, t)].joined(separator: ",") + "]},"
        + #"{"id":"quota","role":"quota","trackMode":"ultrawideClassic","widgets":["#
        + [w("statusOverview", 0, 0, 1, 1, t), w("clock", 0, 1, 1, 1, t), w("quotaProvider", 1, 0, 4, 2, k),
           w("quotaProvider", 5, 0, 3, 2, k, #"{"provider":"codex"}"#), w("quotaProvider", 8, 0, 4, 2, k, #"{"provider":"antigravity"}"#)]
            .joined(separator: ",") + "]},"
        + #"{"id":"cost","role":"cost","trackMode":"ultrawideClassic","widgets":["#
        + [w("statusOverview", 0, 0, 1, 1, t, costStatus), w("clock", 0, 1, 1, 1, t), w("costOverview", 1, 0, 3, 2, k),
           w("costDetail", 4, 0, 8, 2, k)].joined(separator: ",") + "]}]}"
    let historic = try? JSONDecoder().decode(BoardLayout.self, from: Data(sample.utf8))
    expectEqual(historic?.pages, BoardLayout.classicPages, "a hand-written 12-column classic archive migrates to the new classic pages")
}

/// 工作台原版页的选中区：只选了 Claude 时，Codex、Antigravity 没画卡就没有选中区，Claude 卡按原版居中位置框住。
@MainActor private func testStudioClassicFrames() {
    let page = BoardLayout.classicPages.first { $0.role == .quota }!
    let vm = StudioQuotaPreview.make(config: nil, selected: ["claude.weekly", "claude.fiveHour"], titles: [:], known: [], showUsed: false)
    let frames = page.widgets.map { StudioStage.classicFrame($0, quota: vm, cover: .fullBleed) }
    let quotaFrames = zip(page.widgets, frames).filter { $0.0.kind == .quotaProvider }
    expectEqual(quotaFrames.filter { $0.1 != nil }.map(\.0.config.provider), [.claude], "only drawn providers get a selection area")
    let widths = QuotaLayout.widths(itemCounts: [2], available: 2008, gap: 16)
    let inset = QuotaLayout.leadingInset(widths: widths, available: 2008, gap: 16)
    expectEqual(quotaFrames.first!.1!.minX, 272 + CGFloat(inset), "a lone provider card is framed where it is centered")
    let status = frames[page.widgets.firstIndex { $0.kind == .statusOverview }!]!
    let clock = frames[page.widgets.firstIndex { $0.kind == .clock }!]!
    expectTrue(status.maxY < clock.minY && clock.maxY == 500, "rail status and clock areas do not overlap and the clock sits at the bottom")
}

private func testPublicLaunchSettingsDefaultsAndMigration() {
    let freshBackend = MemoryBackend()
    let fresh = SettingsStore(backend: freshBackend)
    expectEqual(fresh.language, .zh, "fresh install defaults to Chinese UI")
    expectEqual(fresh.fontScheme, .alimama, "fresh install uses Alimama font")
    expectFalse(fresh.cursorFenceEnabled, "fresh install leaves cursor lock off by default")
    expectFalse(fresh.hotKeysEnabled, "fresh install leaves global hotkeys off by default")
    expectEqual(fresh.allowedSources, SourceFilterLogic.defaultAllowedSources(netease: SourceCatalog.neteaseBundleID),
                "fresh install enables all four known players")
    // 模拟首次启动自动记住外接副屏后重启：不得误判为老安装而自动打开鼠标锁或全局快捷键。
    fresh.targetDisplayUUID = "EXTERNAL-1"
    let secondLaunch = SettingsStore(backend: freshBackend)
    expectFalse(secondLaunch.cursorFenceEnabled, "second launch after fresh install keeps cursor lock off")
    expectFalse(secondLaunch.hotKeysEnabled, "second launch after fresh install keeps global hotkeys off")
    expectEqual(secondLaunch.allowedSources, SourceFilterLogic.defaultAllowedSources(netease: SourceCatalog.neteaseBundleID),
                "second launch after fresh install keeps all four default players")

    // 老安装升级（已有 targetDisplayUUID，从未改过音乐来源、无 allowedSources / pinnedSourceConfigured）：
    // 保留原本仅网易云 + Apple Music，同时保留鼠标锁与全局快捷键开启。
    let existingBackend = MemoryBackend()
    existingBackend.set("DISPLAY-UUID", forKey: "targetDisplayUUID")
    let migrated = SettingsStore(backend: existingBackend)
    expectTrue(migrated.cursorFenceEnabled, "existing install preserves cursor lock on")
    expectTrue(migrated.hotKeysEnabled, "existing install preserves global hotkeys on")
    expectEqual(migrated.allowedSources, [SourceCatalog.neteaseBundleID, SourceFilterLogic.appleMusicBundleID],
                "existing install without stored allowedSources keeps NetEase and Apple Music only")
    migrated.cursorFenceEnabled = false
    migrated.hotKeysEnabled = false
    let reopened = SettingsStore(backend: existingBackend)
    expectFalse(reopened.cursorFenceEnabled, "explicitly disabled cursor lock persists")
    expectFalse(reopened.hotKeysEnabled, "explicitly disabled hotkeys persist")
    expectEqual(reopened.allowedSources, [SourceCatalog.neteaseBundleID, SourceFilterLogic.appleMusicBundleID],
                "migrated allowedSources persists across restarts")

    // 全局字体与快捷键自定义持久化验证
    expectEqual(fresh.globalFont, GlobalFont.bundled, "fresh install defaults to bundled Alimama font")
    expectEqual(fresh.hotKeyModifier, .option, "default modifier is Option")
    expectEqual(fresh.hotKeyKeys, .upDown, "default keys are up/down")
    fresh.globalFont = "PingFang SC"
    fresh.hotKeyModifier = .commandOption
    fresh.hotKeyKeys = .leftRight
    let customReopened = SettingsStore(backend: freshBackend)
    expectEqual(customReopened.globalFont, "PingFang SC", "custom global font persists")
    expectEqual(customReopened.hotKeyModifier, .commandOption, "custom hotkey modifier persists")
    expectEqual(customReopened.hotKeyKeys, .leftRight, "custom hotkey keys persist")
    let choices = FontChoices.global(current: "MyCustomFont", snapshot: true)
    expectEqual(choices.first, GlobalFont.bundled, "bundled Alimama font is always first")
    expectTrue(choices.contains("MyCustomFont"), "saved custom font is preserved in choices")
}

import AppKit
import SwiftUI

enum StudioScreen: String, CaseIterable {
    case connected, ultrawide, landscape, square, portrait

    func size(target: CGSize?) -> CGSize {
        switch self {
        case .connected: target ?? BoardCanvas.classicSize
        case .ultrawide: BoardCanvas.classicSize
        case .landscape: CGSize(width: 1280, height: 720)
        case .square: CGSize(width: 1024, height: 768)
        case .portrait: CGSize(width: 720, height: 1280)
        }
    }

    var title: String {
        switch self {
        case .connected: L("当前副屏", "Current")
        case .ultrawide: L("带鱼 2304×528", "Ultrawide 2304×528")
        case .landscape: "16:9"
        case .square: "4:3"
        case .portrait: "9:16"
        }
    }
}

extension BoardPreset {
    var studioTitle: String {
        switch self {
        case .auto: L("三页", "Three pages")
        case .allInOne: L("一屏混搭", "All in one")
        }
    }
}

extension BoardWidget {
    var studioTitle: String {
        switch kind {
        case .quotaProvider: config.provider.settingsName
        case .costDetail: L("消费明细", "Spend detail")
        default: kind.title
        }
    }
    var studioSize: String { "\(slot.colSpan)×\(slot.rowSpan)" }
}

struct StudioSelection {
    var screen = StudioScreen.connected
    var pageID: String
    let fallbackRole: BoardPageRole
    var widgetID: String?
}

struct BoardStudioView: View {
    @ObservedObject var settings: SettingsStore
    let quota: QuotaStore
    let app: AppModel
    @Binding var model: StudioDraftModel
    @Binding var selection: StudioSelection
    var snapshot = false
    /// 出图用：积木盒的落点。
    var addAtInSnapshot: GridSlot? = nil
    @Environment(\.settingsTheme) private var theme
    @SwiftUI.State private var addAt: GridSlot?
    @SwiftUI.State private var importing = false
    @SwiftUI.State private var importCode = ""
    @SwiftUI.State private var importError = false
    @SwiftUI.State private var notice: String?
    /// 从积木盒拖出来的那块和指针位置（窗口坐标）。
    @SwiftUI.State private var carried: (kind: WidgetKind, point: CGPoint)?
    @SwiftUI.State private var canvasFrame = CGRect.zero
    @Environment(\.displayScale) private var displayScale

    /// 没接副屏时没有「当前副屏」，先用带鱼屏模拟；接上后自动换成真的比例。
    private var screen: StudioScreen {
        selection.screen == .connected && settings.boardTargetSize == nil ? .ultrawide : selection.screen
    }
    private var screens: [StudioScreen] {
        StudioScreen.allCases.filter { $0 != .connected || settings.boardTargetSize != nil }
    }
    private var selected: String? { selection.widgetID }
    private var pixels: CGSize { screen.size(target: settings.boardTargetSize) }
    private var canvas: BoardCanvas { BoardCanvas(screen: pixels) }
    private var layout: BoardLayout { model.draft.layout(for: canvas.profile) }
    private var index: Int {
        layout.index(id: selection.pageID, fallback: selection.fallbackRole)
    }
    private var page: BoardPage { layout.pages[index] }
    private var selectedWidget: BoardWidget? { page.widgets.first { $0.id == selected } }
    private var dirty: Bool { model.draft != settings.board }
    private var target: GridSlot? {
        guard selectedWidget == nil, let slot = addAt ?? addAtInSnapshot, layout.grid.canPlace(slot, in: page.widgets) else { return nil }
        return slot
    }

    var body: some View {
        GeometryReader { proxy in
            workspace(proxy.size)
                .overlay(alignment: .topLeading) { floating(in: proxy.frame(in: .global).origin) }
        }
        .onPreferenceChange(StudioCanvasFrame.self) { canvasFrame = $0 }
        .onAppear { if !snapshot { app.turnStudioPage = turnPage } }
        .onDisappear { if !snapshot { app.turnStudioPage = nil } }
        .onChange(of: page.id) { _, _ in
            if selectedWidget == nil { resetSelection() }
            addAt = nil
        }
        .onChange(of: screen) { _, _ in resetSelection(); addAt = nil }
        .onExitCommand { if selected != nil { resetSelection() } else { addAt = nil } }
        .sheet(isPresented: $importing) { importPanel }
    }

    /// 手里那块跟着指针走；在画面上方时画面里会亮出落点。
    @ViewBuilder private func floating(in origin: CGPoint) -> some View {
        if let carried {
            StudioWidgetBox.thumb(carried.kind, settings: settings, quota: quota, scale: displayScale)
                .padding(8)
                .background(RoundedRectangle(cornerRadius: 12, style: .continuous).fill(theme.panel))
                .overlay(RoundedRectangle(cornerRadius: 12, style: .continuous).strokeBorder(theme.accent.opacity(0.6)))
                .shadow(color: theme.shadowTint.opacity(0.35), radius: 12, y: 8)
                .opacity(landing == nil ? 0.95 : 0.8)
                .position(x: carried.point.x - origin.x, y: carried.point.y - origin.y)
                .allowsHitTesting(false).accessibilityHidden(true)
        }
    }

    private var landing: GridSlot? { carried.flatMap { landing($0.kind, at: $0.point) } }

    private func landing(_ kind: WidgetKind, at point: CGPoint) -> GridSlot? {
        guard canvasFrame.width > 0, canvasFrame.contains(point) else { return nil }
        let zoom = canvasFrame.width / canvas.size.width
        return StudioDraftModel.landing(kind, at: CGPoint(x: (point.x - canvasFrame.minX) / zoom, y: (point.y - canvasFrame.minY) / zoom),
                                        engine: MagneticGridEngine(grid: layout.grid, canvas: canvas.size).fitted(page), widgets: page.widgets)
    }

    private func dropCarried(_ kind: WidgetKind, at point: CGPoint) {
        carried = nil
        guard canvasFrame.contains(point) else { return }
        guard let slot = landing(kind, at: point) else { noRoom(); return }
        place(kind, at: slot)
    }

    private func workspace(_ size: CGSize) -> some View {
        let natural = (size.width - 56) * canvas.size.height / max(1, canvas.size.width)
        let room = size.height - 36 - 32 - 120 - 300
        let stageHeight = max(110, min(natural, room))
        return VStack(alignment: .leading, spacing: 16) {
            toolbar
            stagePanel(height: stageHeight)
            console.frame(maxHeight: .infinity)
        }
    }

    // MARK: 顶部：预设与草稿操作

    private var toolbar: some View {
        HStack(spacing: 8) {
            SettingsSegments(choices: BoardPreset.allCases, value: Binding(
                get: { model.draft.preset },
                set: { model.selectPreset($0); resetSelection() }), label: \.studioTitle)
                .accessibilityLabel(L("预设", "Preset"))
            Spacer(minLength: 8)
            Button { model.undo(); notice = nil } label: { Image(systemName: "arrow.uturn.backward") }
                .buttonStyle(SettingsButtonStyle(padding: 0, width: 32))
                .keyboardShortcut("z", modifiers: .command)
                .disabled(model.undoStack.isEmpty)
                .accessibilityLabel(L("撤销", "Undo")).help(L("撤销", "Undo"))
            Button { model.redo(); notice = nil } label: { Image(systemName: "arrow.uturn.forward") }
                .buttonStyle(SettingsButtonStyle(padding: 0, width: 32))
                .keyboardShortcut("z", modifiers: [.command, .shift])
                .disabled(model.redoStack.isEmpty)
                .accessibilityLabel(L("重做", "Redo")).help(L("重做", "Redo"))
            Button(L("恢复原版", "Restore")) { model.restore(canvas.profile); resetSelection() }
                .buttonStyle(SettingsButtonStyle())
                .disabled(layout == BoardLayout.official(model.draft.preset, profile: canvas.profile))
            if dirty {
                Button(L("放弃", "Discard")) {
                    model.discard(to: settings.board)
                    selection.pageID = settings.activeBoardPage.id
                    resetSelection()
                }
                .buttonStyle(SettingsButtonStyle())
            }
            Button {
                notice = model.apply(using: settings.applyBoard) ? nil : L("未能应用，草稿仍保留。", "Could not apply. Draft kept.")
            } label: {
                if dirty { Text(L("应用到副屏", "Apply to display")) }
                else { Label(L("已同步", "In sync"), systemImage: "checkmark") }
            }
            .buttonStyle(SettingsButtonStyle(tone: .primary))
            .disabled(!dirty)
        }
        .frame(height: 36)
    }

    // MARK: 舞台

    private func stagePanel(height: CGFloat) -> some View {
        SettingsGroup {
            HStack(spacing: 8) {
                SettingsChoice(title: L("模拟屏幕", "Preview screen"), choices: screens, value: Binding(get: { screen }, set: { selection.screen = $0 }),
                               display: L("模拟 · ", "Preview · ") + screenLabel(screen), label: screenLabel)
                Spacer(minLength: 8)
                pageTabs
                SettingsIconButton(symbol: "plus", title: L("新页", "Add page"), action: addPage)
                    .disabled(layout.pages.count >= BoardDocument.maxPages)
                SettingsActionMenu(title: L("页面与分享", "Page & sharing"), actions: pageActions)
            }
            .padding(.horizontal, 16).padding(.top, 14)
            StudioStage(page: page, canvas: canvas, grid: layout.grid, settings: settings, quota: quota,
                        selected: selected, select: select, move: move, resize: resize, add: openAdd, target: target,
                        bringingIn: carried != nil, landing: landing)
                .frame(height: height)
                .padding(12)
                .settingsInset()
                .padding(.horizontal, 16).padding(.top, 12)
            readout
                .padding(.horizontal, 20).padding(.top, 10).padding(.bottom, 14)
        }
    }

    private func screenLabel(_ screen: StudioScreen) -> String {
        let size = screen.size(target: settings.boardTargetSize)
        let dims = "\(Int(size.width))×\(Int(size.height))"
        switch screen {
        case .connected: return L("当前副屏 ", "Current ") + dims
        case .ultrawide: return L("带鱼 ", "Ultrawide ") + dims
        default: return "\(screen.title) · " + dims
        }
    }

    @ViewBuilder private var pageTabs: some View {
        let pages = Binding(get: { index }, set: { selectPage($0, in: layout) })
        if layout.pages.count <= 4 {
            SettingsSegments(choices: Array(layout.pages.indices), value: pages) { layout.pages[$0].title(at: $0) }
                .accessibilityLabel(L("页面", "Page"))
        } else {
            SettingsChoice(title: L("页面", "Page"), choices: Array(layout.pages.indices), value: pages) {
                layout.pages[$0].title(at: $0)
            }
        }
    }

    private var readout: some View {
        HStack(spacing: 8) {
            if let notice {
                Label(notice, systemImage: "info.circle").foregroundStyle(theme.accentText)
            } else {
                Text(selectedWidget == nil
                     ? L("点画面里的积木来编辑 · 从积木盒拖一块进来", "Click a widget to edit · drag one in from the box below")
                     : L("拖动换位置 · 拉边上的手柄改大小", "Drag to move · pull a handle to resize"))
                    .foregroundStyle(theme.text2)
            }
            // 原版额度页上没选条目的来源不画卡，从这里点进去编辑。
            let hidden = StudioStage.hiddenWidgets(page, canvas: canvas, settings: settings, quota: quota)
            if !hidden.isEmpty {
                Text(L("未显示：", "Not shown: ")).foregroundStyle(theme.text3).padding(.leading, 8)
                ForEach(hidden) { widget in
                    Button(widget.studioTitle) { select(widget.id) }
                        .buttonStyle(SettingsButtonStyle(height: 26, padding: 10))
                }
            }
            Spacer(minLength: 8)
            Text(L("\(layout.grid.columns) × \(layout.grid.rows) 磁吸网格", "\(layout.grid.columns) × \(layout.grid.rows) snap grid"))
                .foregroundStyle(theme.text3).fixedSize()
        }
        .font(settingsFont(13)).lineLimit(1)
    }

    // MARK: 下方面板：选中时是「当前积木」，没选时是积木盒

    private var console: some View {
        SettingsGroup {
            Group {
                if let widget = selectedWidget {
                    BoardWidgetInspector(widget: widget, settings: settings, quota: quota, snapshot: snapshot,
                                         grid: layout.grid, retier: retier, change: update, delete: deleteWidget, close: resetSelection)
                } else {
                    StudioWidgetBox(settings: settings, quota: quota, target: target, empty: page.widgets.isEmpty, add: add,
                                    drag: { carried = ($0, $1) }, drop: { dropCarried($0, at: $1) }, snapshot: snapshot)
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        }
    }

    private func startImport() {
        importCode = ""; importError = false
        DispatchQueue.main.async { importing = true }
    }

    private var importPanel: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text(L("导入版式码", "Import layout code")).font(settingsFont(17, 640))
            TextEditor(text: $importCode).font(settingsFont(13))
                .scrollContentBackground(.hidden)
                .frame(height: 110).padding(10).settingsInset(radius: 12)
                .accessibilityLabel(L("版式码", "Layout code"))
            if importError {
                Text(L("版式码无效，草稿没有改动。", "Invalid layout code. Draft unchanged."))
                    .font(settingsFont(13)).foregroundStyle(theme.danger)
            }
            HStack {
                Spacer()
                Button(L("取消", "Cancel")) { importing = false }.buttonStyle(SettingsButtonStyle())
                Button(L("导入到草稿", "Import to draft")) { load() }.buttonStyle(SettingsButtonStyle(tone: .primary))
            }
        }
        .padding(20).frame(width: 420)
        .foregroundStyle(theme.text)
        .background(theme.panelTop)
        .environment(\.settingsTheme, theme)
    }

    private func turnPage(_ step: Int) {
        selectPage(layout.turned(from: index, by: step), in: layout)
    }

    private func selectPage(_ index: Int, in layout: BoardLayout) {
        if layout.pages.indices.contains(index) { selection.pageID = layout.pages[index].id }
    }

    private func select(_ id: String) { selection.widgetID = id; addAt = nil; notice = nil }
    private func resetSelection() { selection.widgetID = nil; notice = nil }

    private func openAdd(_ slot: GridSlot?) {
        resetSelection()
        addAt = slot
    }

    private func update(_ widget: BoardWidget, coalesce: String? = nil) {
        var edited = page
        guard let i = edited.widgets.firstIndex(where: { $0.id == widget.id }), edited.widgets[i] != widget else { return }
        edited.widgets[i] = widget
        savePage(edited, coalesce: coalesce)
    }

    private func move(_ widget: BoardWidget, _ slot: GridSlot) {
        switch layout.grid.drop(widget, at: slot, in: page.widgets) {
        case .place(let placed)?:
            relocate(widget, placed)
        case .swap(let other, let mine, let theirs)?:
            var edited = page
            guard let a = edited.widgets.firstIndex(where: { $0.id == widget.id }),
                  let b = edited.widgets.firstIndex(where: { $0.id == other }) else { return }
            edited.widgets[a].slot = mine
            edited.widgets[b].slot = theirs
            select(widget.id)
            savePage(edited)
        case nil:
            noRoom()
        }
    }

    private func relocate(_ widget: BoardWidget, _ slot: GridSlot) {
        guard layout.grid.canPlace(slot, in: page.widgets, ignoring: widget.id) else { noRoom(); return }
        var edited = widget
        edited.slot = slot
        select(widget.id)
        update(edited)
    }

    private func resize(_ widget: BoardWidget, _ axis: StudioDraftModel.Axis, _ fromLeading: Bool, _ span: Int) {
        let slot = StudioDraftModel.resizedSlot(widget, to: span, axis: axis, fromLeading: fromLeading,
                                                grid: layout.grid, widgets: page.widgets)
        relocate(widget, slot)
        let accepted = axis == .horizontal ? slot.colSpan : slot.rowSpan
        if accepted != span {
            notice = L("已到可用边界 · \(slot.colSpan)×\(slot.rowSpan)", "Reached available space · \(slot.colSpan)×\(slot.rowSpan)")
        }
    }

    private func retier(_ widget: BoardWidget, _ size: WidgetSize) {
        guard let slot = layout.grid.retiered(widget, to: size, in: page.widgets) else {
            notice = L("这一页放不下这个大小，先挪开或缩小旁边的积木", "No room for that size here. Move or shrink a neighbour first")
            return
        }
        relocate(widget, slot)
    }

    private func add(_ kind: WidgetKind) {
        let span = layout.grid.span(for: .medium, kind: kind)
        let preferred = GridSlot(col: target?.col ?? 0, row: target?.row ?? 0, colSpan: span.columns, rowSpan: span.rows)
        let unit = GridSlot(col: preferred.col, row: preferred.row, colSpan: 1, rowSpan: 1)
        let slot: GridSlot?
        if let target {
            slot = layout.grid.canPlace(preferred, in: page.widgets) ? preferred : target
        } else {
            slot = layout.grid.nearest(preferred, in: page.widgets) ?? layout.grid.nearest(unit, in: page.widgets)
        }
        addAt = nil
        guard let slot else { noRoom(); return }
        place(kind, at: slot)
    }

    private func place(_ kind: WidgetKind, at slot: GridSlot) {
        guard layout.grid.canPlace(slot, in: page.widgets) else { noRoom(); return }
        let widget = BoardWidget(kind: kind, surface: kind.defaultSurface, slot: slot)
        var edited = page
        edited.widgets.append(widget)
        savePage(edited)
        select(widget.id)
    }

    private func deleteWidget(_ widget: BoardWidget) {
        var edited = page
        edited.widgets.removeAll { $0.id == widget.id }
        savePage(edited)
        resetSelection()
    }

    private func savePage(_ page: BoardPage, coalesce: String? = nil) {
        var edited = layout
        edited.changePage(page)
        // 合并只在同一预设、同一比例、同一页的同一处文字里生效。
        let key = coalesce.map { "\(model.draft.preset.rawValue)|\(canvas.profile.rawValue)|\(page.id)|\($0)" }
        model.save(edited, for: canvas.profile, coalesce: key)
    }

    private func addPage() {
        var edited = layout
        guard edited.pages.count < BoardDocument.maxPages else { return }
        edited.pages.append(BoardPage())
        model.save(edited, for: canvas.profile)
        selectPage(edited.pages.count - 1, in: edited)
    }

    private func deletePage() {
        var edited = layout
        let deleted = index
        guard edited.pages.count > 1 else { return }
        edited.pages.remove(at: deleted)
        model.save(edited, for: canvas.profile)
        selectPage(min(deleted, edited.pages.count - 1), in: edited)
    }

    private var pageActions: [SettingsActionMenu.Action] {
        var actions: [SettingsActionMenu.Action] = [
            .init(title: L("重置本页", "Reset page"), symbol: "arrow.counterclockwise", run: resetPage),
        ]
        if model.draft.hasShelved(for: canvas.profile) {
            actions.append(.init(title: L("换用升级前另一套版式", "Use other pre-update layout"),
                                 symbol: "arrow.left.arrow.right") { model.swapShelved(canvas.profile); resetSelection() })
        }
        actions += [
            .init(title: L("复制版式码", "Copy layout code"), symbol: "doc.on.doc", run: copy),
            .init(title: L("导入版式码", "Import layout code"), symbol: "square.and.arrow.down", run: startImport),
            .init(title: L("删除本页", "Delete page"), symbol: "trash", danger: true,
                  enabled: layout.pages.count > 1, run: deletePage),
        ]
        return actions
    }

    private func resetPage() {
        var edited = layout
        let official = BoardLayout.official(model.draft.preset, profile: canvas.profile)
        edited.pages[index] = official.pages.first { $0.id == page.id } ?? BoardPage(id: page.id, role: page.role)
        model.save(edited, for: canvas.profile)
        resetSelection()
    }

    private func copy() {
        guard let code = model.draft.code(), BoardSettings(code: code) != nil else {
            notice = L("版式太大，无法复制。", "Layout too large to share.")
            return
        }
        NSPasteboard.general.clearContents()
        if NSPasteboard.general.setString(code, forType: .string) { notice = L("已复制版式码", "Layout code copied") }
    }

    private func load() {
        guard let imported = BoardSettings(code: importCode.trimmingCharacters(in: .whitespacesAndNewlines)) else {
            importError = true; return
        }
        model.edit(imported)
        resetSelection()
        importing = false
    }

    private func noRoom() { notice = L("空间不足，积木保留原位。", "Not enough space. Position unchanged.") }
}

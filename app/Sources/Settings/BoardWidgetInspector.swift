import SwiftUI

/// 「当前积木」面板：上面一行是名称、占格、底板和删除；下面是这块显示什么。
/// 位置和大小只在上面的画面里拖，不再给加减按钮。和全局设置重复的项默认「跟随」，改了才算这块自己的。
struct BoardWidgetInspector: View {
    let widget: BoardWidget
    @ObservedObject var settings: SettingsStore
    @ObservedObject var quota: QuotaStore
    let snapshot: Bool
    let change: (BoardWidget, String?) -> Void
    let delete: (BoardWidget) -> Void
    let close: () -> Void
    @Environment(\.settingsTheme) private var theme

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            header
            Rectangle().fill(theme.hairline).frame(height: 1).accessibilityHidden(true)
            SettingsScroll(snapshot: snapshot) {
                VStack(alignment: .leading, spacing: 0) { options }
                    .frame(maxWidth: .infinity, alignment: .leading)
            }
        }
    }

    private var header: some View {
        HStack(spacing: 12) {
            StudioWidgetGlyph(kind: widget.kind, on: true)
            VStack(alignment: .leading, spacing: 3) {
                HStack(spacing: 8) {
                    Text(widget.studioTitle).font(settingsFont(16, 680)).foregroundStyle(theme.text).lineLimit(1)
                    Text(L("\(widget.slot.colSpan) 列 × \(widget.slot.rowSpan) 行", "\(widget.slot.colSpan) col × \(widget.slot.rowSpan) row"))
                        .font(settingsFont(13, 600)).foregroundStyle(theme.accentText)
                        .padding(.horizontal, 8).frame(height: 22)
                        .background(Capsule().fill(theme.selectionFill))
                }
                Text(L("在上面拖动换位置，拉四边的手柄改大小", "Drag above to move · pull an edge handle to resize"))
                    .font(settingsFont(13)).foregroundStyle(theme.text3).lineLimit(1)
            }
            Spacer(minLength: 12)
            Text(L("底板", "Surface")).font(settingsFont(13, 560)).foregroundStyle(theme.text2).fixedSize()
            SettingsSegments(choices: [WidgetSurface.card, .transparent], value: Binding(
                get: { widget.surface },
                set: { var edited = widget; edited.surface = $0; change(edited, nil) }), compact: true) {
                    $0 == .card ? L("卡片", "Card") : L("透明", "Clear")
                }
                .accessibilityLabel(L("底板", "Surface"))
            Button { delete(widget) } label: { Label(L("删除", "Delete"), systemImage: "trash") }
                .buttonStyle(SettingsButtonStyle(tone: .danger))
            SettingsIconButton(symbol: "xmark", title: L("完成，回到积木盒", "Done, back to widgets"), action: close)
                .keyboardShortcut(.cancelAction)
        }
        .padding(.horizontal, 20).padding(.vertical, 14)
    }

    private func row<Content: View>(_ title: String, @ViewBuilder content: () -> Content) -> some View {
        HStack(spacing: 12) {
            Text(title).font(settingsFont(14, 560)).lineLimit(1).fixedSize()
            Spacer(minLength: 12)
            content()
        }
        .padding(.horizontal, 20)
        .frame(minHeight: 48)
    }

    // MARK: 显示内容

    @ViewBuilder private var options: some View {
        switch widget.kind {
        case .statusOverview:
            row(L("标题", "Title")) {
                SettingsField(title: L("标题", "Title"), value: text(\.customTitle, limit: BoardDocument.maxTitleCharacters),
                              snapshot: snapshot, placeholder: L("今日速览", "Today"), height: 32)
                    .frame(maxWidth: 220)
                    .disabled(!widget.config.showTitle)
                SettingsSwitch(title: L("显示标题", "Show title"), isOn: config(\.showTitle))
            }
            SettingsHairline()
            checks([(L("更新时间", "Updated"), \.showUpdated), (L("偏快提醒", "Fast pace"), \.showFastWarn),
                    (L("今日消费", "Today’s spend"), \.showTodayCost), (L("周期与变化", "Period & change"), \.showCostPeriodAndDelta)])
        case .clock:
            row(L("对齐", "Align")) {
                SettingsSegments(choices: [.leading, .center, .trailing], value: config(\.align), compact: true) {
                    switch $0 {
                    case .leading: L("左", "Left")
                    case .center: L("中", "Center")
                    case .trailing: L("右", "Right")
                    }
                }
            }
            SettingsHairline()
            row(L("显示日期", "Show date")) {
                SettingsSwitch(title: L("显示日期", "Show date"), isOn: config(\.showDate))
            }
            SettingsHairline()
            row(L("显示星期", "Show weekday")) {
                SettingsSwitch(title: L("显示星期", "Show weekday"), isOn: config(\.showWeekday))
            }
        case .quotaProvider:
            quotaOptions
        case .musicCover:
            row(L("构图", "Artwork")) {
                SettingsSegments(choices: [nil, CoverStyle.fullBleed, .framed], value: config(\.cover), compact: true) {
                    $0?.shortTitle ?? L("跟随", "Default")
                }
            }
        case .musicControls:
            checks([(L("时钟", "Clock"), \.showClock), (L("专辑名", "Album"), \.showAlbum),
                    (L("翻译按钮", "Translation button"), \.showTranslationToggle)])
        case .musicLyrics:
            row(L("右侧", "Shows")) {
                SettingsSegments(choices: [.followGlobal, .lyrics, .spectrum], value: config(\.displayMode), compact: true) {
                    switch $0 {
                    case .followGlobal: L("跟随", "Default")
                    case .lyrics: L("歌词", "Lyrics")
                    case .spectrum: L("频谱", "Spectrum")
                    }
                }
            }
            SettingsHairline()
            row(L("翻译", "Translation")) {
                SettingsSegments(choices: [nil, true, false], value: config(\.showTranslation), compact: true) {
                    switch $0 {
                    case true?: L("显示", "Show")
                    case false?: L("隐藏", "Hide")
                    case nil: L("跟随", "Default")
                    }
                }
            }
        case .costOverview:
            periodRow
            SettingsHairline()
            row(L("显示总环", "Show ring")) {
                SettingsSwitch(title: L("显示总环", "Show ring"), isOn: config(\.showRing))
            }
        case .costDetail:
            row(L("样式", "Style")) {
                SettingsChoice(title: L("样式", "Style"), choices: [nil, .columns, .ranking, .trend, .bars],
                               value: config(\.style), compact: true, label: styleName)
            }
            SettingsHairline()
            periodRow
            SettingsHairline()
            sourceChecks
        }
    }

    private var periodRow: some View {
        row(L("周期", "Period")) {
            SettingsSegments(choices: [nil, .week, .month], value: config(\.periodOverride), compact: true) {
                $0?.title ?? L("跟随", "Default")
            }
            .accessibilityLabel(L("周期", "Period"))
        }
    }

    private func checks(_ items: [(String, WritableKeyPath<WidgetConfig, Bool>)]) -> some View {
        let cols = items.count >= 3 ? [GridItem(.flexible(), spacing: 16), GridItem(.flexible(), spacing: 16), GridItem(.flexible())]
            : [GridItem(.flexible(), spacing: 16), GridItem(.flexible())]
        return LazyVGrid(columns: cols, alignment: .leading, spacing: 4) {
            ForEach(items, id: \.0) { title, key in SettingsCheck(title: title, isOn: config(key)) }
        }
        .padding(.horizontal, 20).padding(.vertical, 10)
    }

    private var sourceChecks: some View {
        let chosen = widget.config.spendSources ?? CostProvider.allCases
        return LazyVGrid(columns: [GridItem(.flexible(), spacing: 16), GridItem(.flexible(), spacing: 16), GridItem(.flexible())],
                         alignment: .leading, spacing: 4) {
            ForEach(CostProvider.allCases, id: \.self) { provider in
                let on = chosen.contains(provider)
                SettingsCheck(title: provider.displayName, isOn: Binding(get: { on }, set: { value in
                    var next = CostProvider.allCases.filter { $0 == provider ? value : chosen.contains($0) }
                    if next.isEmpty { next = chosen }
                    var edited = widget
                    edited.config.spendSources = next == CostProvider.allCases ? nil : next
                    change(edited, nil)
                }))
                .disabled(on && chosen.count == 1)
            }
        }
        .padding(.horizontal, 20).padding(.vertical, 10)
    }

    private func styleName(_ style: WidgetCostStyle?) -> String {
        switch style {
        case .columns: L("三列", "Columns")
        case .ranking: L("排行", "Ranking")
        case .trend: L("趋势", "Trend")
        case .bars: L("柱条", "Bars")
        case nil: L("跟随", "Default")
        }
    }

    // MARK: 额度积木：全宽左右双栏，消除右侧大片空白；条目默认跟随额度页，点一下就改成这块自己的

    private var quotaOptions: some View {
        let provider = widget.config.provider
        let known = settings.quotaSeen.filter { QuotaSelection.provider($0) == provider.rawValue }
        let own = widget.config.selectedItems
        let chosen = widget.config.quotaIDs(global: settings.quotaSelected)
        let items = chosen + known.filter { !chosen.contains($0) }
        return HStack(alignment: .top, spacing: 0) {
            VStack(alignment: .leading, spacing: 0) {
                row(L("服务", "Provider")) {
                    SettingsChoice(title: L("服务", "Provider"), choices: QuotaProvider.allCases, value: Binding(
                        get: { provider },
                        set: {
                            var edited = widget
                            edited.config.provider = $0
                            edited.config.selectedItems = nil
                            change(edited, nil)
                        }), compact: true, label: \.settingsName)
                }
                SettingsHairline()
                row(L("显示档位铭牌", "Show plan badge")) {
                    SettingsSwitch(title: L("显示档位铭牌", "Show plan badge"), isOn: config(\.showPlanBadge))
                }
                if let legacy = widget.config.legacyPlanBadge {
                    SettingsHairline()
                    HStack(spacing: 8) {
                        Text(L("升级前本块铭牌：\(legacy)", "Pre-update badge: \(legacy)"))
                            .font(settingsFont(12, 560)).foregroundStyle(theme.text2)
                            .lineLimit(1).truncationMode(.tail)
                        Spacer(minLength: 6)
                        Button(L("设为账号铭牌", "Use for account")) { change(settings.adoptLegacyPlanBadge(widget), nil) }
                            .buttonStyle(SettingsButtonStyle(height: 26, padding: 10))
                    }
                    .padding(.horizontal, 20).padding(.vertical, 10)
                }
            }
            .frame(maxWidth: .infinity, alignment: .topLeading)

            Rectangle().fill(theme.hairline).frame(width: 1).accessibilityHidden(true)

            VStack(alignment: .leading, spacing: 10) {
                HStack(spacing: 8) {
                    Text(L("显示条目", "Items")).font(settingsFont(14, 560)).lineLimit(1)
                    Spacer(minLength: 8)
                    if own == nil {
                        Text(L("跟随额度页", "Same as Usage page")).font(settingsFont(13)).foregroundStyle(theme.text2)
                    } else {
                        Button(L("恢复跟随", "Use Usage page")) {
                            var edited = widget
                            edited.config.selectedItems = nil
                            change(edited, nil)
                        }
                        .buttonStyle(SettingsButtonStyle(height: 28, padding: 10))
                    }
                }
                if items.isEmpty {
                    Text(L("还没有读到这家的条目", "No items read yet")).font(settingsFont(13)).foregroundStyle(theme.text2)
                } else {
                    FlowChips(spacing: 6, trailing: false) {
                        ForEach(items, id: \.self) { id in
                            let order = chosen.firstIndex(of: id).map { $0 + 1 }
                            SettingsOrderChip(title: itemTitle(id), order: order, muted: own == nil) { toggleItem(id, from: chosen) }
                                .disabled(order == nil && chosen.count >= QuotaSelection.perProvider)
                        }
                    }
                    .frame(maxWidth: .infinity, alignment: .leading)
                }
            }
            .padding(.horizontal, 20).padding(.vertical, 14)
            .frame(maxWidth: .infinity, alignment: .topLeading)
        }
        .fixedSize(horizontal: false, vertical: true)
    }

    private func itemTitle(_ id: String) -> String {
        quota.snapshot?.items.first { $0.id == id }?.title ?? settings.quotaTitles[id] ?? QuotaStore.fallbackTitle(id)
    }

    private func toggleItem(_ id: String, from selection: [String]) {
        guard let next = QuotaSelection.toggling(id, in: selection) else { return }
        var edited = widget
        edited.config.selectedItems = next
        change(edited, nil)
    }

    private func config<Value>(_ key: WritableKeyPath<WidgetConfig, Value>) -> Binding<Value> {
        Binding(get: { widget.config[keyPath: key] }, set: { value in
            var edited = widget
            edited.config[keyPath: key] = value
            change(edited, nil)
        })
    }

    private func text(_ key: WritableKeyPath<WidgetConfig, String?>, limit: Int? = nil) -> Binding<String> {
        Binding(get: { widget.config[keyPath: key] ?? "" }, set: { value in
            var edited = widget
            let clipped = limit.map { String(value.prefix(max($0, widget.config[keyPath: key]?.count ?? 0))) } ?? value
            edited.config[keyPath: key] = clipped.isEmpty ? nil : clipped
            change(edited, "text-\(widget.id)-\(key.hashValue)")
        })
    }
}

extension CoverStyle {
    var shortTitle: String { self == .fullBleed ? L("贴边", "Bleed") : L("留边", "Inset") }
}

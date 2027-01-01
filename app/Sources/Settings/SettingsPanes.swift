import AppKit
import SwiftUI

// MARK: - 外观与字体

struct SettingsAppearance: View {
    @ObservedObject var settings: SettingsStore
    var snapshot = false
    @Environment(\.settingsTheme) private var theme
    private static let colors: [UInt32] = [0xF5F5F7, 0xFAE9CD, 0xF7D0CC, 0xD4E9DE, 0xC9DDF6, 0xDCD3F1]
    private static let defaultColor: UInt32 = 0xF5F5F7

    var body: some View {
        VStack(alignment: .leading, spacing: 24) {
            SettingsSection(title: L("背景主题", "Theme")) {
                SettingsGroup {
                    HStack(alignment: .top, spacing: 12) {
                        ForEach(Backdrop.allCases) { swatch($0) }
                    }
                    .padding(.horizontal, 16).padding(.top, 16).padding(.bottom, 18)
                }
            }
            SettingsSection(title: L("字体", "Typeface"), meta: GlobalFont.displayName(settings.globalFont)) {
                SettingsGroup {
                    HStack(alignment: .center, spacing: 0) {
                        specimen
                        VStack(spacing: 0) {
                            SettingsItem(title: L("全局字体", "Global font")) {
                                SettingsChoice(title: L("全局字体", "Global font"),
                                               choices: FontChoices.global(current: settings.globalFont, snapshot: snapshot),
                                               value: $settings.globalFont) {
                                    GlobalFont.displayName($0)
                                }
                            }
                            SettingsHairline()
                            let weight = Int(settings.fontWeightAdjust)
                            SettingsItem(title: L("粗细", "Weight")) {
                                SettingsSlider(title: L("粗细", "Weight"),
                                               reading: weight == 0 ? L("标准", "Standard") : (weight > 0 ? "+\(weight)" : "\(weight)"),
                                               start: L("细", "Thin"), end: L("粗", "Bold"),
                                               value: $settings.fontWeightAdjust, range: -3...3, steps: true)
                                    .frame(maxWidth: 360)
                            }
                            SettingsHairline()
                            let isAlimama = GlobalFont.isBundled(settings.globalFont)
                            SettingsItem(title: L("圆角", "Roundness"),
                                         status: isAlimama ? nil : SettingsStatus(text: L("仅阿里妈妈方圆体支持", "Alimama FangYuanTi only"), tone: .idle)) {
                                SettingsSlider(title: L("圆角", "Roundness"), reading: "\(Int(settings.fontBevel))",
                                               start: L("方", "Square"), end: L("圆", "Round"),
                                               value: $settings.fontBevel, range: 1...100)
                                    .frame(maxWidth: 360)
                                    .disabled(!isAlimama)
                                    .opacity(isAlimama ? 1 : 0.45)
                            }
                            SettingsHairline()
                            SettingsItem(title: L("日文假名", "Japanese kana")) {
                                SettingsChoice(title: L("日文假名", "Japanese kana"), choices: FontChoices.japanese,
                                               value: $settings.japaneseFont) {
                                    $0 == JapaneseFont.bundled ? "Rounded M+ 1c" : $0
                                }
                            }
                        }
                    }
                    .fixedSize(horizontal: false, vertical: true)
                }
            }
            SettingsSection(title: L("夜读文字色", "Cocoa text color"), meta: theme.dark ? nil : L("只在夜读主题生效", "Cocoa theme only")) {
                SettingsGroup {
                    HStack(spacing: 16) {
                        ForEach(Self.colors, id: \.self) { colorDot($0) }
                        Spacer(minLength: 8)
                        customColor
                        Button(L("恢复默认", "Reset")) { settings.textColor = Color(hex: Self.defaultColor) }
                            .buttonStyle(SettingsButtonStyle())
                    }
                    .padding(.horizontal, 20).frame(minHeight: 60)
                }
            }
        }
    }

    private var specimen: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("Aa 75%").font(settingsFont(46, 640 + settings.fontWeightAdjust * 50, bevel: settings.fontBevel))
                .lineLimit(1).minimumScaleFactor(0.7)
            HStack(spacing: 0) {
                Text(L("夏天 · ", "Summer · ")).font(settingsFont(15, 560))
                Text("なつのうた").font(.custom(settings.japaneseFont, size: 15))
            }
            .foregroundStyle(theme.text2).lineLimit(1)
        }
        .padding(.horizontal, 20).padding(.vertical, 18)
        .frame(width: 260, alignment: .leading)
        .frame(maxHeight: .infinity)
        .settingsInset()
        .padding([.leading, .vertical], 12)
        .accessibilityElement(children: .combine)
    }

    private func colorDot(_ code: UInt32) -> some View {
        let color = Color(hex: code)
        let active = NSColor(settings.textColor).usingColorSpace(.sRGB) == NSColor(color).usingColorSpace(.sRGB)
        return Button { settings.textColor = color } label: {
            Circle().fill(color).frame(width: 28, height: 28)
                .overlay(Circle().strokeBorder(theme.swatchRing))
                .padding(3)
                .overlay(Circle().strokeBorder(active ? theme.accent : .clear, lineWidth: 2))
        }
        .buttonStyle(.plain)
        .accessibilityLabel(String(format: "#%06X", code))
        .accessibilityAddTraits(active ? .isSelected : [])
    }

    @ViewBuilder private var customColor: some View {
        HStack(spacing: 8) {
            Text(L("自定义", "Custom")).font(settingsFont(13, 640))
            if snapshot {
                Circle().fill(settings.textColor).frame(width: 18, height: 18)
                    .overlay(Circle().strokeBorder(theme.swatchRing))
            } else {
                ColorPicker(L("自定义文字色", "Custom text color"), selection: $settings.textColor, supportsOpacity: false)
                    .labelsHidden()
            }
        }
        .padding(.leading, 14).padding(.trailing, 8).frame(height: 32)
        .background(Capsule().fill(theme.ink06))
    }

    private func swatch(_ backdrop: Backdrop) -> some View {
        let selected = settings.backdrop == backdrop
        let shape = RoundedRectangle(cornerRadius: 14, style: .continuous)
        return Button { settings.backdrop = backdrop } label: {
            VStack(alignment: .leading, spacing: 10) {
                Group {
                    if backdrop == .system {
                        HStack(spacing: 0) {
                            sample(SettingsTheme(.night), half: true)
                            sample(SettingsTheme(.light), half: true)
                        }
                    } else {
                        sample(SettingsTheme(backdrop), half: false)
                    }
                }
                .frame(height: 84).clipShape(shape)
                .overlay(shape.strokeBorder(theme.text.opacity(0.08)))
                .padding(3)
                .overlay {
                    RoundedRectangle(cornerRadius: 17, style: .continuous)
                        .strokeBorder(selected ? theme.accent : .clear, lineWidth: 2)
                }
                VStack(alignment: .leading, spacing: 2) {
                    Text(backdrop.title).font(settingsFont(14, 640)).foregroundStyle(theme.text)
                    Text(swatchNote(backdrop)).font(settingsFont(13)).foregroundStyle(theme.text2)
                }
                .lineLimit(1).padding(.leading, 7)
            }
            .frame(maxWidth: .infinity)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityAddTraits(selected ? .isSelected : [])
    }

    private func swatchNote(_ backdrop: Backdrop) -> String {
        switch backdrop {
        case .night: L("暖棕深底", "Warm cocoa")
        case .light: L("奶油暖白", "Warm cream")
        case .butter: L("柔和暖黄", "Soft yellow")
        case .pink: L("樱粉卡片", "Petal pink")
        case .system: L("随系统深浅", "Matches macOS")
        }
    }

    private func sample(_ colors: SettingsTheme, half: Bool) -> some View {
        HStack(spacing: 10) {
            Circle().strokeBorder(colors.accent.opacity(0.15), lineWidth: 4)
                .overlay {
                    Circle().inset(by: 2).trim(from: 0, to: 0.72)
                        .stroke(colors.wash, style: StrokeStyle(lineWidth: 4, lineCap: .round))
                        .rotationEffect(.degrees(-90))
                }
                .frame(width: 26, height: 26)
            if !half {
                GeometryReader { g in
                    VStack(alignment: .leading, spacing: 6) {
                        Capsule().fill(colors.text.opacity(0.75)).frame(width: g.size.width * 0.85, height: 5)
                        Capsule().fill(colors.text.opacity(0.30)).frame(width: g.size.width * 0.55, height: 5)
                    }
                    .frame(maxHeight: .infinity)
                }
            }
        }
        .padding(.horizontal, half ? 0 : 12)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(colors.panel))
        .padding(half ? 10 : 14)
        .background(colors.background)
    }
}

// MARK: - 音乐播放

struct SettingsMusic: View {
    @ObservedObject var settings: SettingsStore
    var snapshot = false
    @Environment(\.settingsTheme) private var theme

    private struct Source: Identifiable {
        let id: String
        let name: String
        let symbol: String
        let colors: (UInt32, UInt32)
    }

    private var sources: [Source] {
        [Source(id: SourceCatalog.neteaseBundleID, name: L("网易云音乐", "NetEase Music"), symbol: "opticaldisc.fill", colors: (0xE5383B, 0xF2545B)),
         Source(id: SourceFilterLogic.appleMusicBundleID, name: "Apple Music", symbol: "music.note", colors: (0xFA2D55, 0xFF6482)),
         Source(id: SourceFilterLogic.spotifyBundleID, name: "Spotify", symbol: "dot.radiowaves.left.and.right", colors: (0x1AAE52, 0x36C96E)),
         Source(id: SourceFilterLogic.qqMusicBundleID, name: L("QQ 音乐", "QQ Music"), symbol: "music.quarternote.3", colors: (0x21B26F, 0xF2C230))]
    }

    /// 优先直接读取 macOS 上已安装应用的真实图标；本机未安装或离屏出图时回退到低饱和音乐符号块。
    @ViewBuilder private func sourceIcon(_ source: Source) -> some View {
        let appURL = snapshot ? nil : NSWorkspace.shared.urlForApplication(withBundleIdentifier: source.id)
        if let appURL {
            Image(nsImage: NSWorkspace.shared.icon(forFile: appURL.path))
                .resizable()
                .interpolation(.high)
                .aspectRatio(contentMode: .fit)
                .frame(width: 32, height: 32)
                .accessibilityHidden(true)
        } else {
            let installed = snapshot ? source.id != SourceFilterLogic.qqMusicBundleID : false
            SettingsTile(mark: "", colors: source.colors, symbol: source.symbol)
                .opacity(installed ? 1 : 0.45)
                .saturation(installed ? 1 : 0.4)
        }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 24) {
            SettingsSection(title: L("画面", "Picture")) {
                SettingsGroup {
                    SettingsItem(title: L("封面构图", "Artwork")) {
                        SettingsSegments(choices: CoverStyle.allCases, value: $settings.coverStyle, label: \.title)
                    }
                    SettingsHairline()
                    SettingsItem(title: L("背景染色", "Backdrop tint")) {
                        SettingsSegments(choices: CoverTint.allCases, value: $settings.coverTint, label: \.title)
                    }
                    SettingsHairline()
                    SettingsItem(title: L("右侧区域", "Right side")) {
                        SettingsSegments(choices: MusicRight.allCases, value: $settings.musicRight, label: \.title)
                    }
                }
            }
            SettingsSection(title: L("歌词与待机", "Lyrics & idle")) {
                SettingsGroup {
                    SettingsItem(title: L("外文歌显示中文翻译", "Show lyric translations")) {
                        SettingsSwitch(title: L("外文歌显示中文翻译", "Show lyric translations"), isOn: $settings.lyricsTranslation)
                    }
                    SettingsHairline()
                    SettingsItem(title: L("没在播放时切到额度页", "Show Usage when nothing plays")) {
                        SettingsSwitch(title: L("没在播放时切到额度页", "Show Usage when nothing plays"), isOn: $settings.idleShowsQuota)
                    }
                }
            }
            SettingsSection(title: L("播放来源", "Players"), meta: L("只显示打开的应用", "Only switched-on apps show up"), trailing: {
                Text(L("全部应用", "All apps")).font(settingsFont(13, 560)).foregroundStyle(theme.text2)
                SettingsSwitch(title: L("全部应用", "All apps"), isOn: Binding(
                    get: { settings.allowedSources.isEmpty },
                    set: { settings.allowedSources = $0 ? [] : sources.prefix(2).map(\.id) }))
            }) {
                SettingsGroup {
                    ForEach(Array(sources.enumerated()), id: \.element.id) { index, source in
                        if index > 0 { SettingsHairline(leading: 62) }
                        SettingsItem(title: source.name, status: status(source.id), leading: { sourceIcon(source) }) {
                            SettingsSwitch(title: source.name, isOn: Binding(
                                get: { settings.allowedSources.isEmpty || settings.allowedSources.contains(source.id) },
                                set: { on in
                                    if on { settings.allowedSources.append(source.id) }
                                    else { settings.allowedSources.removeAll { $0 == source.id } }
                                }))
                            .disabled(settings.allowedSources.isEmpty
                                      || (settings.allowedSources == [source.id]))
                        }
                    }
                }
            }
        }
    }

    private func status(_ id: String) -> SettingsStatus {
        let running = snapshot ? [SourceCatalog.neteaseBundleID].contains(id)
            : NSWorkspace.shared.runningApplications.contains { $0.bundleIdentifier == id }
        let installed = snapshot ? id != "com.tencent.QQMusicMac"
            : NSWorkspace.shared.urlForApplication(withBundleIdentifier: id) != nil
        if running { return SettingsStatus(text: L("运行中", "Running")) }
        return SettingsStatus(text: installed ? L("未运行", "Not running") : L("未安装", "Not installed"), tone: .idle)
    }
}

// MARK: - 额度与消费

struct SettingsUsage: View {
    @ObservedObject var settings: SettingsStore
    @ObservedObject var quota: QuotaStore
    @ObservedObject var cost: CostStore
    var snapshot = false
    @Environment(\.settingsTheme) private var theme

    private var providers: [QuotaProvider] {
        QuotaProvider.allCases.filter { provider in
            (QuotaProvider.cliProviders.contains(provider) || settings.enabledExtraProviders.contains(provider.rawValue))
                && settings.quotaSeen.contains { QuotaStore.provider(ofItem: $0) == provider }
        }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 24) {
            SettingsGroup {
                SettingsItem(title: Copy.s3_pages, detail: Copy.s3_pages_d, leading: { SettingsTile(mark: "", symbol: "rectangle.stack") }) {
                    SettingsSwitch(title: Copy.s3_pages, isOn: $settings.showsAIPages)
                }
                SettingsHairline()
                SettingsItem(title: L("时间卡边框", "Time card frame"), detail: L("额度、消费两页左边的时间和今天", "Around the clock and today's spend on Usage and Spend")) {
                    SettingsSwitch(title: L("时间卡边框", "Time card frame"), isOn: $settings.timeCardFrame)
                }
            }
            SettingsSection(title: L("额度页", "Usage page"), trailing: {
                SettingsSegments(choices: [false, true], value: $settings.quotaShowUsed) {
                    $0 ? L("显示已用", "Show used") : L("显示剩余", "Show left")
                }
            }) {
                SettingsGroup {
                    if providers.isEmpty {
                        SettingsItem(title: L("还没有读到额度条目", "No usage items yet")) { EmptyView() }
                    }
                    ForEach(Array(providers.enumerated()), id: \.element) { index, provider in
                        if index > 0 { SettingsHairline(leading: 62) }
                        providerRow(provider)
                    }
                }
            }
            SettingsSection(title: L("消费页", "Spend page"), meta: scanText, trailing: {
                Button { cost.rescan() } label: {
                    Label(L("重新扫描本机记录", "Rescan local records"), systemImage: "arrow.clockwise")
                }
                .buttonStyle(SettingsButtonStyle())
                .disabled(cost.scanInFlight)
            }) {
                SettingsGroup {
                    HStack(spacing: 0) {
                        SettingsItem(title: L("统计周期", "Period")) {
                            SettingsSegments(choices: CostPeriod.allCases, value: $settings.costPeriod, label: \.longTitle)
                        }
                        Rectangle().fill(theme.text.opacity(0.07)).frame(width: 1, height: 28)
                        SettingsItem(title: L("默认样式", "Default style")) {
                            SettingsSegments(choices: CostStyle.allCases, value: $settings.costStyle, label: \.title)
                        }
                    }
                }
            }
            CostAccountSettings(settings: settings, result: cost.result(at: Date()), snapshot: snapshot)
        }
    }

    private var scanText: String {
        if snapshot { return L("3 家 · 2 分钟前扫描", "3 apps · scanned 2 min ago") }
        if cost.scanInFlight { return L("正在扫描…", "Scanning…") }
        if !cost.incompleteRoots.isEmpty { return L("部分记录未读取", "Some records unavailable") }
        guard let result = cost.result(at: Date()) else { return L("还没扫描", "Not scanned yet") }
        let count = result.period(settings.costPeriod).accounts.values.filter { !$0.isEmpty }.count
        let minutes = max(0, Int(Date().timeIntervalSince(result.finishedAt) / 60))
        let when = minutes < 1 ? L("刚刚", "just now") : L("\(minutes) 分钟前", "\(minutes) min ago")
        return L("\(count) 家 · \(when)扫描", "\(count) apps · scanned \(when)")
    }

    private func providerRow(_ provider: QuotaProvider) -> some View {
        let selected = settings.quotaSelected.filter { QuotaStore.provider(ofItem: $0) == provider }
        let known = settings.quotaSeen.filter { QuotaStore.provider(ofItem: $0) == provider }
        let rest = known.filter { !selected.contains($0) }
        return HStack(alignment: .center, spacing: 12) {
            SettingsBrand.tile(provider)
            VStack(alignment: .leading, spacing: 3) {
                Text(provider.settingsName).font(settingsFont(15, 560)).lineLimit(1)
                Text(selected.count > 1 ? L("已选 \(selected.count) 项 · 拖动排序", "\(selected.count) on · drag to reorder")
                     : L("已选 \(selected.count) 项", "\(selected.count) on"))
                    .font(settingsFont(13)).foregroundStyle(theme.text2).lineLimit(1)
            }
            .layoutPriority(1)
            Spacer(minLength: 8)
            FlowChips(spacing: 6) {
                ForEach(Array(selected.enumerated()), id: \.element) { index, id in
                    let chip = SettingsOrderChip(title: title(id), order: index + 1) { toggle(id) }
                    if snapshot {
                        chip
                    } else {
                        chip.draggable(id)
                            .dropDestination(for: String.self) { items, _ in
                                guard let moved = items.first else { return false }
                                return reorder(moved, before: id)
                            }
                    }
                }
                ForEach(rest, id: \.self) { id in
                    SettingsOrderChip(title: title(id), order: nil) { toggle(id) }
                        .disabled(selected.count >= QuotaSelection.perProvider)
                }
            }
            .frame(maxWidth: 520, alignment: .trailing)
        }
        .padding(.horizontal, 20).padding(.vertical, 12)
        .frame(minHeight: 60)
    }

    private func title(_ id: String) -> String {
        quota.snapshot?.items.first { $0.id == id }?.title ?? settings.quotaTitles[id] ?? QuotaStore.fallbackTitle(id)
    }

    private func toggle(_ id: String) {
        if let next = QuotaSelection.toggling(id, in: settings.quotaSelected) { settings.quotaSelected = next }
    }

    private func reorder(_ moved: String, before target: String) -> Bool {
        var order = settings.quotaSelected
        guard moved != target, QuotaStore.provider(ofItem: moved) == QuotaStore.provider(ofItem: target),
              let from = order.firstIndex(of: moved) else { return false }
        order.remove(at: from)
        guard let to = order.firstIndex(of: target) else { return false }
        order.insert(moved, at: from <= to ? to + 1 : to)
        settings.quotaSelected = order
        return true
    }
}

/// 靠右（或靠左）排、放不下就换行的标签组。
struct FlowChips: Layout {
    var spacing: CGFloat = 6
    var trailing = true

    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        let rows = arrange(width: proposal.width ?? .infinity, subviews: subviews)
        let width = rows.map { $0.width }.max() ?? 0
        let height = rows.reduce(0) { $0 + $1.height } + spacing * CGFloat(max(0, rows.count - 1))
        return CGSize(width: proposal.width.map { min($0, width) } ?? width, height: height)
    }

    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        var y = bounds.minY
        for row in arrange(width: bounds.width, subviews: subviews) {
            var x = trailing ? bounds.maxX - row.width : bounds.minX
            for index in row.items {
                let size = subviews[index].sizeThatFits(.unspecified)
                subviews[index].place(at: CGPoint(x: x, y: y + (row.height - size.height) / 2), proposal: .unspecified)
                x += size.width + spacing
            }
            y += row.height + spacing
        }
    }

    private struct Row { var items: [Int] = []; var width: CGFloat = 0; var height: CGFloat = 0 }

    private func arrange(width: CGFloat, subviews: Subviews) -> [Row] {
        var rows = [Row()]
        for index in subviews.indices {
            let size = subviews[index].sizeThatFits(.unspecified)
            let extra = rows[rows.count - 1].items.isEmpty ? size.width : size.width + spacing
            if rows[rows.count - 1].width + extra > width, !rows[rows.count - 1].items.isEmpty {
                rows.append(Row())
            }
            let gap = rows[rows.count - 1].items.isEmpty ? 0 : spacing
            rows[rows.count - 1].items.append(index)
            rows[rows.count - 1].width += size.width + gap
            rows[rows.count - 1].height = max(rows[rows.count - 1].height, size.height)
        }
        return rows.filter { !$0.items.isEmpty }
    }
}

// MARK: - 屏幕与通用

struct SettingsDisplay: View {
    @ObservedObject var settings: SettingsStore
    @ObservedObject var app: AppModel
    var snapshot = false
    @Environment(\.settingsTheme) private var theme

    var body: some View {
        VStack(alignment: .leading, spacing: 24) {
            SettingsSection(title: L("目标副屏", "Second display")) {
                SettingsGroup {
                    SettingsItem(title: app.displayState.title ?? targetTitle, status: targetStatus, leading: {
                        SettingsTile(mark: "", symbol: "display")
                    }) {
                        if let action = app.displayState.action {
                            Button(action) { app.fixDisplay(settings: settings) }.buttonStyle(SettingsButtonStyle(tone: .primary))
                        }
                        // 正常时，或除了按钮上那块还有别的可选时，才给「更换」。
                        if app.displayState == .ready || app.displays.filter({ !$0.isPrimary }).count > (app.displayState.offer == nil ? 0 : 1) {
                        SettingsChoice(title: L("目标屏幕", "Target display"),
                                       choices: [""] + app.displays.filter { !$0.isPrimary }.map(\.uuid),
                                       value: Binding(get: { settings.targetDisplayUUID ?? "" }, set: {
                                           let id = $0
                                           settings.chooseDisplay(id.isEmpty ? nil : id, name: app.displays.first { $0.uuid == id }?.name)
                                           app.displaysChanged()
                                       }), display: L("更换", "Change"), label: displayName)
                        }
                    }
                    SettingsHairline(leading: 62)
                    SettingsItem(title: Copy.a2_t, detail: settings.evictorEnabled && !app.axTrusted && app.axAsked ? Copy.a3_w : nil,
                                 status: allowStatus(settings.evictorEnabled), leading: {
                        SettingsTile(mark: "", symbol: "macwindow.on.rectangle")
                    }) {
                        allowButton(settings.evictorEnabled)
                        SettingsSwitch(title: Copy.a2_t, isOn: $settings.evictorEnabled)
                    }
                    SettingsHairline(leading: 62)
                    SettingsItem(title: L("阻止光标移入副屏", "Keep pointer off second display"),
                                 status: allowStatus(settings.cursorFenceEnabled), leading: {
                        SettingsTile(mark: "", symbol: "cursorarrow.slash")
                    }) {
                        allowButton(settings.cursorFenceEnabled)
                        SettingsSwitch(title: L("阻止光标移入副屏", "Keep pointer off second display"), isOn: $settings.cursorFenceEnabled)
                    }
                    SettingsHairline(leading: 62)
                    SettingsItem(title: L("面板位置", "Panel position"), leading: { SettingsTile(mark: "", symbol: "pin") }) {
                        Button(L("重新固定到副屏", "Re-pin to display"), action: app.repin).buttonStyle(SettingsButtonStyle())
                    }
                    SettingsHairline(leading: 62)
                    SettingsItem(title: Copy.x1_t, leading: { SettingsTile(mark: "", symbol: "questionmark.circle") }) {
                        Button(Copy.x1_b, action: app.showGuide).buttonStyle(SettingsButtonStyle())
                    }
                }
            }
            SettingsSection(title: L("快捷键", "Shortcuts"), meta: shortcutSummary) {
                SettingsGroup {
                    SettingsItem(title: L("启用全局翻页快捷键", "Global page shortcuts")) {
                        SettingsSwitch(title: L("启用全局翻页快捷键", "Global page shortcuts"), isOn: $settings.hotKeysEnabled)
                    }
                    SettingsHairline()
                    SettingsItem(title: L("修饰键", "Modifier")) {
                        SettingsSegments(choices: HotKeyModifier.allCases, value: $settings.hotKeyModifier, label: \.symbol)
                            .disabled(!settings.hotKeysEnabled)
                            .opacity(settings.hotKeysEnabled ? 1 : 0.45)
                    }
                    SettingsHairline()
                    SettingsItem(title: L("翻页按键", "Page keys")) {
                        SettingsSegments(choices: HotKeyKeys.allCases, value: $settings.hotKeyKeys, label: \.title)
                            .disabled(!settings.hotKeysEnabled)
                            .opacity(settings.hotKeysEnabled ? 1 : 0.45)
                    }
                }
            }
            SettingsSection(title: L("系统", "System")) {
                SettingsGroup {
                    SettingsItem(title: L("开机自动启动", "Launch at login"),
                                 status: app.autostartBlocked ? SettingsStatus(text: L("被系统设置的「登录项」关掉了", "Turned off in System Settings › Login Items"), tone: .warn) : nil) {
                        if app.autostartBlocked {
                            Button(L("去打开", "Open")) { Autostart.openSystemSettings() }.buttonStyle(SettingsButtonStyle())
                        }
                        LoginSwitch(app: app)
                    }
                    SettingsHairline()
                    UpdateRow(updates: UpdateChecker.shared, automatic: $settings.autoCheckUpdates)
                }
            }
        }
    }

    private var shortcutSummary: String {
        guard settings.hotKeysEnabled else { return L("已关闭", "Off") }
        let m = settings.hotKeyModifier.symbol
        return "\(m)\(settings.hotKeyKeys.previousSymbol) / \(m)\(settings.hotKeyKeys.nextSymbol)"
    }

    private var targetTitle: String {
        if let id = settings.targetDisplayUUID, let display = app.displays.first(where: { $0.uuid == id }) { return display.name }
        return app.targetName ?? L("未检测到副屏", "No second display")
    }

    private var targetStatus: SettingsStatus {
        guard let size = settings.boardTargetSize else {
            return SettingsStatus(text: app.displayState.reason ?? L("未连接", "Not connected"), tone: .warn)
        }
        let mode = settings.targetDisplayUUID == nil ? L("自动选择", "Automatic") : L("已指定", "Pinned")
        return SettingsStatus(text: "\(Int(size.width))×\(Int(size.height)) · " + mode)
    }

    private func displayName(_ id: String) -> String {
        if id.isEmpty { return L("自动 · 最小的非主屏", "Automatic · smallest second display") }
        guard let display = app.displays.first(where: { $0.uuid == id }) else {
            return L("已记住的屏幕 · 未连接", "Saved display · disconnected")
        }
        return "\(display.name) · \(Int(display.frame.width))×\(Int(display.frame.height))"
    }

    /// 开关开着、系统还没允许：先说还差一步，点过「去允许」改说在列表里怎么找。
    private func allowStatus(_ on: Bool) -> SettingsStatus? {
        on && !app.axTrusted ? SettingsStatus(text: app.axAsked ? Copy.a3_t : Copy.a2_w, tone: .warn) : nil
    }
    @ViewBuilder private func allowButton(_ on: Bool) -> some View {
        if on, !app.axTrusted {
            Button(app.axAsked ? Copy.a3_b : Copy.a2_b) {
                if app.axAsked { AppModel.openAccessibilitySettings() } else { app.requestAccessibility() }
            }
            .buttonStyle(SettingsButtonStyle(tone: .primary))
        }
    }
}

/// 版本和更新：平时写现在的版本，有新版本时按钮换成去下载。
private struct UpdateRow: View {
    @ObservedObject var updates: UpdateChecker
    @Binding var automatic: Bool

    var body: some View {
        SettingsItem(title: L("版本 ", "Version ") + UpdateChecker.current, status: status) {
            if updates.newVersion != nil {
                Button(L("去下载", "Download")) { updates.openPage() }.buttonStyle(SettingsButtonStyle(tone: .primary))
            } else {
                Button(L("检查更新", "Check now")) { updates.check() }.buttonStyle(SettingsButtonStyle())
                    .disabled(updates.state == .checking)
            }
        }
        SettingsHairline()
        SettingsItem(title: L("每天自动检查更新", "Check for updates daily")) {
            SettingsSwitch(title: L("每天自动检查更新", "Check for updates daily"), isOn: $automatic)
        }
    }

    private var status: SettingsStatus? {
        switch updates.state {
        case .idle: nil
        case .checking: SettingsStatus(text: L("正在检查", "Checking"), tone: .idle)
        case .latest: SettingsStatus(text: L("已经是最新版", "Up to date"))
        case .newer(let v): SettingsStatus(text: L("有新版本 \(v)", "Version \(v) is available"), tone: .warn)
        case .failed: SettingsStatus(text: L("没查到，稍后再试", "Couldn’t check. Try again later"), tone: .warn)
        }
    }
}

import AppKit
import SwiftUI

/// 新用户引导：只在主屏，四步，随时能关。关掉、跳过、走完都算看过；半路退出下次打开接着来。
final class GuideWindowController: NSObject, NSWindowDelegate {
    private var window: NSWindow?
    private var settings: SettingsStore?

    func show(settings: SettingsStore, app: AppModel, quota: QuotaStore, music: NowPlayingStore, preview: @escaping () -> Void) {
        self.settings = settings
        if window == nil {
            let w = NSWindow(contentRect: NSRect(origin: .zero, size: GuideView.size),
                             styleMask: [.titled, .closable, .fullSizeContentView], backing: .buffered, defer: false)
            w.title = Copy.x1_t
            w.titleVisibility = .hidden
            w.titlebarAppearsTransparent = true
            w.isReleasedWhenClosed = false
            w.isMovableByWindowBackground = true
            w.delegate = self
            w.contentView = NSHostingView(rootView: GuideView(settings: settings, app: app, quota: quota, music: music,
                                                              preview: preview, close: { [weak w] in w?.close() }))
            if let s = Displays.screen(for: Displays.primaryID()) {
                w.setFrameOrigin(NSPoint(x: s.visibleFrame.midX - w.frame.width / 2, y: s.visibleFrame.midY - w.frame.height / 2))
            }
            window = w
        }
        app.refreshSystemState()
        NSApp.activate()
        window?.makeKeyAndOrderFront(nil)
    }

    /// 丢掉整个窗口：再看一遍时从第一步开始。
    func windowWillClose(_ notification: Notification) {
        if settings?.needsGuide == true { settings?.finishGuide() }
        window = nil
    }
}

struct GuideView: View {
    static let size = CGSize(width: 760, height: 540)
    @ObservedObject var settings: SettingsStore
    @ObservedObject var app: AppModel
    @ObservedObject var quota: QuotaStore
    let music: NowPlayingStore
    var preview: () -> Void = {}
    var close: () -> Void = {}
    /// 离屏出图：画出窗口的三个圆点，时钟定在这一刻。
    var fixedNow: Date?
    var fixedSong: MusicVM?
    @SwiftUI.State var step = 1
    @SwiftUI.State private var picked: String?
    /// 用户自己拨过「显示两页」，就不再替他决定。
    @SwiftUI.State private var touchedPages = false

    private var theme: SettingsTheme { SettingsTheme(settings.backdrop, dark: settings.systemIsDark) }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 8) {
                if fixedNow != nil {
                    ForEach([UInt32(0xFF5F57), 0xFEBC2E, 0x28C840], id: \.self) { Circle().fill(Color(hex: $0)).frame(width: 12, height: 12) }
                }
                Spacer()
                SettingsSegments(choices: Lang.allCases, value: $settings.language) { $0 == .zh ? "中文" : "EN" }
                    .accessibilityLabel(L("界面语言", "Language"))
            }
            .padding(.leading, 20).padding(.trailing, 32).frame(height: 60)
            page.padding(.horizontal, 40).padding(.bottom, 28)
        }
        .foregroundStyle(theme.text).font(settingsFont(15))
        .frame(width: Self.size.width, height: Self.size.height)
        .background(theme.background)
        .ignoresSafeArea()
        .environment(\.settingsTheme, theme).environment(\.colorScheme, theme.dark ? .dark : .light)
        .toggleStyle(SettingsToggleStyle())
        .onChange(of: step) { _, now in
            if now == 2 { settings.selectBoardPage(role: .music) }
            if now == 3 { quota.refreshIfOld(); hideUnusedPages() }
        }
        .onChange(of: quota.snapshot?.problems) { hideUnusedPages() }
    }

    private var page: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 6) {
                ForEach(1...4, id: \.self) { i in
                    Capsule().fill(i <= step ? theme.accent : theme.text.opacity(0.14)).frame(width: 28, height: 4)
                }
                Text(Copy.g_step(n: step)).font(settingsFont(13)).foregroundStyle(theme.text2).padding(.leading, 6)
            }
            .accessibilityElement(children: .combine)
            Text(title).font(settingsFont(26, 700)).padding(.top, 14).accessibilityAddTraits(.isHeader)
            Text(sub).font(settingsFont(15)).foregroundStyle(theme.text2).lineSpacing(4)
                .fixedSize(horizontal: false, vertical: true).padding(.top, 8)
            content.padding(.top, 22)
            if let foot {
                Text(foot).font(settingsFont(13)).foregroundStyle(theme.text2).lineSpacing(4)
                    .fixedSize(horizontal: false, vertical: true).padding(.top, 14).padding(.horizontal, 4)
            }
            Spacer(minLength: 12)
            buttons
        }
    }

    // MARK: 每一步说什么

    private var screens: [DisplayInfo] { app.displays.filter { !$0.isPrimary }.sorted { $0.frame.width * $0.frame.height < $1.frame.width * $1.frame.height } }
    private var recommended: String? { TargetResolver.candidate(in: app.displays)?.uuid }
    /// 第一步选中的那块：自己点的，其次正在用的，再次推荐的。
    private var chosen: DisplayInfo? {
        [picked, settings.targetDisplayUUID, recommended].compactMap { $0 }.lazy.compactMap { id in screens.first { $0.uuid == id } }.first
    }
    private var mirrored: Bool { screens.isEmpty && app.displayState == .mirrored }

    private var title: String {
        switch step {
        case 1: screens.isEmpty ? (mirrored ? Copy.s1m_t : Copy.s1n_t) : Copy.s1_t
        case 2: Copy.s2_t
        case 3: Copy.s3_t
        default: Copy.s4_t
        }
    }
    private var sub: String {
        switch step {
        case 1: screens.isEmpty ? (mirrored ? Copy.s1m_s : Copy.s1n_s) : Copy.s1_s
        case 2: Copy.s2_s
        case 3: Copy.s3_s
        default: settings.activeBoard.pages.count > 1 ? Copy.s4_s : Copy.s4_s1
        }
    }
    private var foot: String? {
        switch step {
        case 2: Copy.s2_f
        case 3: QuotaProvider.cliProviders.contains { quota.connection($0) == .signedOut } ? Copy.s3_f : nil
        case 4: Copy.s4_f
        default: nil
        }
    }

    @ViewBuilder private var content: some View {
        switch step {
        case 1: if !screens.isEmpty { tiles } else if mirrored { mirrorPair } else { checks }
        case 2: GuideMusic(settings: settings, music: music, fixedSong: fixedSong)
        case 3: tools
        default: turning
        }
    }

    private var buttons: some View {
        HStack(spacing: 8) {
            Button(Copy.g_skip, action: close).buttonStyle(SettingsButtonStyle(tone: .plain, height: 36, padding: 4))
            Spacer()
            if step > 1 {
                Button(Copy.g_back) { step -= 1 }.buttonStyle(SettingsButtonStyle(height: 36, padding: 18))
            } else if screens.isEmpty {
                Button(Copy.s1n_alt, action: preview).buttonStyle(SettingsButtonStyle(height: 36, padding: 18))
            }
            Button(step == 1 ? (screens.isEmpty ? Copy.s1n_go : Copy.s1_go) : step == 4 ? Copy.g_done : Copy.g_next, action: primary)
                .buttonStyle(SettingsButtonStyle(tone: .primary, height: 36, padding: 22))
                .keyboardShortcut(.defaultAction)
                .disabled(step == 1 && !screens.isEmpty && chosen == nil)
        }
    }

    private func primary() {
        switch step {
        case 1:
            guard !screens.isEmpty else { AppModel.openDisplaySettings(); return }
            guard let chosen else { return }
            app.useDisplay(chosen, settings: settings)
            step = 2
        case 4: close()
        default: step += 1
        }
    }

    // MARK: 1 选屏

    @ViewBuilder private var tiles: some View {
        let row = HStack(alignment: .top, spacing: 16) {
            GuideScreenTile(name: Copy.s1_main, detail: Copy.s1_main_d, size: fit(app.displays.first { $0.isPrimary }?.frame.size, width: 168), dim: true)
            ForEach(screens, id: \.uuid) { screen in
                let on = screen.uuid == chosen?.uuid
                Button { picked = screen.uuid } label: {
                    GuideScreenTile(name: screen.name, detail: "\(Int(screen.frame.width))×\(Int(screen.frame.height))",
                                    size: fit(screen.frame.size, width: screens.count > 1 ? 168 : 288), on: on,
                                    tag: screen.uuid == recommended ? Copy.s1_rec : nil, now: fixedNow)
                }
                .buttonStyle(.plain).accessibilityAddTraits(on ? .isSelected : [])
                .frame(width: screens.count > 2 ? 212 : nil)
            }
        }
        if screens.count > 2 { ScrollView(.horizontal) { row.padding(2) }.scrollIndicators(.automatic).padding(-2) } else { row }
    }

    /// 屏幕小样：按真实比例缩进格子里。
    private func fit(_ size: CGSize?, width: CGFloat) -> CGSize {
        guard let size, size.width > 0, size.height > 0 else { return CGSize(width: 168, height: 105) }
        let k = min(width / size.width, 105 / size.height)
        return CGSize(width: size.width * k, height: size.height * k)
    }

    private var checks: some View {
        SettingsGroup {
            GuideRow(symbol: "cable.connector", title: Copy.s1n_r1) { EmptyView() }
            SettingsHairline(leading: 64)
            GuideRow(symbol: "rectangle.on.rectangle", title: Copy.s1n_r2) { EmptyView() }
            SettingsHairline(leading: 64)
            GuideRow(symbol: "questionmark", title: Copy.s1n_r3) { EmptyView() }
        }
    }

    private var mirrorPair: some View {
        HStack(spacing: 16) {
            SettingsGroup { pair(same: true); caption(Copy.s1m_a, Copy.s1m_a_d) }
            SettingsGroup { pair(same: false); caption(Copy.s1m_b, Copy.s1m_b_d) }
        }
    }
    private func caption(_ title: String, _ detail: String) -> some View {
        VStack(alignment: .leading, spacing: 3) {
            Text(title).font(settingsFont(15, 640))
            Text(detail).font(settingsFont(13)).foregroundStyle(theme.text2)
        }
        .padding(.horizontal, 20).padding(.vertical, 14).frame(maxWidth: .infinity, alignment: .leading)
    }
    private func pair(same: Bool) -> some View {
        func screen(_ size: CGSize, window: CGSize) -> some View {
            RoundedRectangle(cornerRadius: 7, style: .continuous).fill(theme.text.opacity(0.16)).frame(width: size.width, height: size.height)
                .overlay(RoundedRectangle(cornerRadius: 3, style: .continuous).fill(theme.text.opacity(0.35)).frame(width: window.width, height: window.height))
        }
        return HStack(alignment: .bottom, spacing: 14) {
            screen(CGSize(width: 120, height: 75), window: CGSize(width: 62, height: 38))
            if same { screen(CGSize(width: 130, height: 30), window: CGSize(width: 32, height: 18)) }
            else { GuideClock(size: CGSize(width: 130, height: 30), radius: 7, now: fixedNow) }
        }
        .frame(maxWidth: .infinity).frame(height: 120).settingsInset()
        .padding(.top, 14).padding(.horizontal, 14).accessibilityHidden(true)
    }

    // MARK: 3 AI 额度和花费

    private var tools: some View {
        SettingsGroup {
            ForEach(QuotaProvider.cliProviders, id: \.self) { provider in
                let state = quota.connection(provider)
                GuideRow(title: provider == .claude ? "Claude Code" : QuotaStore.providerName(provider), status: SettingsStatus(state)) {
                    SettingsBrand.tile(provider).saturation(state == .missing ? 0 : 1).opacity(state == .missing ? 0.5 : 1)
                } trailing: {
                    if state == .signedOut {
                        Button(Copy.s3_go) { if LoginLauncher.open(provider) { quota.refreshSoon() } }.buttonStyle(SettingsButtonStyle())
                    }
                }
                SettingsHairline(leading: provider == QuotaProvider.cliProviders.last ? 20 : 64)
            }
            GuideRow(symbol: "rectangle.stack", title: Copy.s3_pages, detail: Copy.s3_pages_d) {
                SettingsSwitch(title: Copy.s3_pages, isOn: Binding(get: { settings.showsAIPages }, set: { touchedPages = true; settings.showsAIPages = $0 }))
            }
        }
    }

    /// 第一次装、三家都没有：默认只留 Music。再看一遍引导时不动用户的页。
    private func hideUnusedPages() {
        guard step >= 3, settings.needsGuide, !touchedPages, settings.showsAIPages,
              QuotaProvider.cliProviders.allSatisfy({ quota.connection($0) == .missing }) else { return }
        settings.showsAIPages = false
    }

    // MARK: 4 翻页

    private var turning: some View {
        let keys = settings.hotKeyKeys, mark = settings.hotKeyModifier.symbol
        // 平时只给两种；用户在设置里选过别的，也照实显示。
        let modifiers: [HotKeyModifier] = [.option, .controlOption] + ([.option, .controlOption].contains(settings.hotKeyModifier) ? [] : [settings.hotKeyModifier])
        return SettingsGroup {
            GuideRow(symbol: "keyboard", title: Copy.s4_key + "  \(mark) \(keys.previousSymbol) / \(mark) \(keys.nextSymbol)", detail: Copy.s4_key_d) {
                SettingsSegments(choices: modifiers, value: $settings.hotKeyModifier, label: \.symbol)
                    .disabled(!settings.hotKeysEnabled).opacity(settings.hotKeysEnabled ? 1 : 0.45)
                SettingsSwitch(title: Copy.s4_key, isOn: $settings.hotKeysEnabled)
            }
            SettingsHairline(leading: 64)
            GuideRow(symbol: "cursorarrow", title: Copy.s4_mouse, detail: Copy.s4_mouse_d) { EmptyView() }
            SettingsHairline(leading: 64)
            GuideRow(title: Copy.s4_bar, detail: Copy.s4_bar_d) {
                RoundedRectangle(cornerRadius: 9, style: .continuous).fill(theme.text.opacity(0.08)).frame(width: 30, height: 30)
                    .overlay(Image(nsImage: AppDelegate.menuBarGlyph).renderingMode(.template).foregroundStyle(theme.text)).accessibilityHidden(true)
            } trailing: { EmptyView() }
            SettingsHairline(leading: 64)
            GuideRow(symbol: "power", title: Copy.s4_login, detail: Copy.s4_login_d) { LoginSwitch(app: app) }
        }
    }
}

/// 第二步单独订阅播放状态，免得整个引导每次换歌都重画。
private struct GuideMusic: View {
    @ObservedObject var settings: SettingsStore
    @ObservedObject var music: NowPlayingStore
    let fixedSong: MusicVM?
    @SwiftUI.State private var before: [String]?

    var body: some View {
        let vm = fixedSong ?? music.vm(now: Date()), got = vm.phase == .track
        SettingsGroup {
            GuideRow(title: got ? vm.title : Copy.s2_wait, status: got ? SettingsStatus(text: Copy.s2_got + " · " + vm.sourceName) : nil) {
                if got, let art = vm.artwork {
                    Image(nsImage: art).resizable().aspectRatio(contentMode: .fill).frame(width: 40, height: 40)
                        .clipShape(RoundedRectangle(cornerRadius: 9, style: .continuous)).accessibilityHidden(true)
                } else { SettingsTile(mark: "", size: 40, symbol: "music.note") }
            } trailing: { EmptyView() }
            .padding(.vertical, 6)
            SettingsHairline(leading: 20)
            GuideRow(symbol: "checkmark", title: Copy.s2_r1, detail: Copy.s2_r1_d) { EmptyView() }
            SettingsHairline(leading: 64)
            GuideRow(symbol: "globe", title: Copy.s2_r2, detail: Copy.s2_r2_d) {
                SettingsSwitch(title: Copy.s2_r2, isOn: Binding(get: { settings.allowedSources.isEmpty }, set: { all in
                    if all { before = settings.allowedSources; settings.allowedSources = [] }
                    else { settings.allowedSources = before ?? SourceFilterLogic.defaultAllowedSources(netease: SourceCatalog.neteaseBundleID) }
                }))
            }
        }
    }
}

extension SettingsStatus {
    /// 引导和账号页说同一套话。
    init(_ state: QuotaStore.Connection) {
        switch state {
        case .reading: self.init(text: Copy.u2_t, tone: .idle)
        case .connected: self.init(text: Copy.s3_ok)
        case .signedOut: self.init(text: Copy.s3_out, tone: .warn)
        case .missing: self.init(text: Copy.s3_no, tone: .idle)
        case .failed: self.init(text: Copy.u3_t, tone: .warn)
        }
    }
}

/// 开机自动启动的开关，引导和设置共用。
struct LoginSwitch: View {
    @ObservedObject var app: AppModel
    var body: some View {
        SettingsSwitch(title: Copy.s4_login, isOn: Binding(get: { app.autostartOn }, set: { on in
            DispatchQueue.global().async {
                Autostart.set(on)
                DispatchQueue.main.async { app.refreshSystemState() }
            }
        }))
    }
}

/// 引导里的一行：说明可以折两行。
private struct GuideRow<Leading: View, Trailing: View>: View {
    let title: String
    var detail: String? = nil
    var status: SettingsStatus? = nil
    @ViewBuilder var leading: Leading
    @ViewBuilder var trailing: Trailing
    @Environment(\.settingsTheme) private var theme

    var body: some View {
        HStack(spacing: 14) {
            leading
            VStack(alignment: .leading, spacing: 3) {
                Text(title).font(settingsFont(15, 560)).lineLimit(1)
                if let detail { Text(detail).font(settingsFont(13)).foregroundStyle(theme.text2).fixedSize(horizontal: false, vertical: true) }
                if let status { SettingsStatusLabel(status: status) }
            }
            Spacer(minLength: 8)
            trailing
        }
        .padding(.horizontal, 20).frame(minHeight: 60)
    }
}

extension GuideRow where Leading == SettingsTile {
    init(symbol: String, title: String, detail: String? = nil, @ViewBuilder trailing: () -> Trailing) {
        self.init(title: title, detail: detail, leading: { SettingsTile(mark: "", symbol: symbol) }, trailing: trailing)
    }
}

private struct GuideScreenTile: View {
    let name: String, detail: String, size: CGSize
    var on = false
    var tag: String?
    var dim = false
    var now: Date?
    @Environment(\.settingsTheme) private var theme

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: 20, style: .continuous)
        VStack(alignment: .leading, spacing: 12) {
            Group {
                if on { GuideClock(size: size, radius: 8, now: now) }
                else { RoundedRectangle(cornerRadius: 8, style: .continuous).fill(theme.text.opacity(0.10)).frame(width: size.width, height: size.height) }
            }
            .frame(maxWidth: .infinity).frame(height: 132).settingsInset()
            HStack(spacing: 8) {
                Text(name).font(settingsFont(15, 640)).lineLimit(1)
                if let tag {
                    Text(tag).font(settingsFont(12, 640)).foregroundStyle(theme.accentText).lineLimit(1).fixedSize()
                        .padding(.horizontal, 8).frame(height: 20).background(Capsule().fill(theme.selectionFill))
                }
                Spacer(minLength: 0)
                if on { Image(systemName: "checkmark.circle.fill").font(.system(size: 18)).foregroundStyle(theme.accent).accessibilityHidden(true) }
            }
            Text(detail).font(settingsFont(13)).foregroundStyle(theme.text2).lineLimit(1).padding(.top, -6)
        }
        .padding(14).padding(.bottom, 2)
        .background(shape.fill(theme.panel))
        .overlay(shape.strokeBorder(on ? theme.accent : theme.text.opacity(0.06), lineWidth: on ? 2 : 1))
        .opacity(dim ? 0.6 : 1)
        .contentShape(shape)
        .accessibilityElement(children: .combine)
    }
}

/// 选中的那块屏上会出现什么：真的时钟页缩小。
private struct GuideClock: View {
    let size: CGSize, radius: CGFloat
    var now: Date?
    var body: some View {
        let canvas = BoardCanvas(screen: CGSize(width: size.width * 10, height: size.height * 10)).size
        SkyClock(now: now ?? Date(), hint: nil, size: canvas)
            .frame(width: canvas.width, height: canvas.height)
            .scaleEffect(min(size.width / canvas.width, size.height / canvas.height))
            .frame(width: size.width, height: size.height)
            .environment(\.motion, .still).environment(\.colorScheme, .dark)
            .clipShape(RoundedRectangle(cornerRadius: radius, style: .continuous))
            .accessibilityHidden(true).allowsHitTesting(false)
    }
}

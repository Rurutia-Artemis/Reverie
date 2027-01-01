import SwiftUI
import AppKit
import ApplicationServices

/// 主屏上的设置窗口；副屏上不放任何需要打字或弹系统面板的控件。
final class SettingsWindowController {
    private var window: NSWindow?
    var isKey: Bool { window?.isKeyWindow == true }

    func show(settings: SettingsStore, app: AppModel, quota: QuotaStore, cost: CostStore, pane: SettingsPane? = nil) {
        if let pane { app.settingsPane = pane }
        if window == nil {
            let w = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 1160, height: 760),
                             styleMask: [.titled, .closable, .miniaturizable, .resizable, .fullSizeContentView], backing: .buffered, defer: false)
            w.title = L("Reverie 设置", "Reverie Settings")
            w.titleVisibility = .hidden
            w.titlebarAppearsTransparent = true
            w.isReleasedWhenClosed = false
            w.contentMinSize = NSSize(width: 980, height: 680)
            w.contentView = NSHostingView(rootView: SettingsView(settings: settings, app: app, quota: quota, cost: cost))
            window = w
        }
        // 固定开在主屏（菜单栏所在的那块）。
        if let s = Displays.screen(for: Displays.primaryID()), let w = window {
            let v = s.visibleFrame
            w.setFrameOrigin(NSPoint(x: v.midX - w.frame.width / 2, y: v.midY - w.frame.height / 2))
        }
        app.refreshSystemState()
        NSApp.activate()
        window?.makeKeyAndOrderFront(nil)
    }
}

/// 副屏、授权、自启这些系统状态，给设置窗口和菜单栏看。
final class AppModel: ObservableObject {
    @Published var settingsPane = SettingsPane(rawValue: ProcessInfo.processInfo.environment["REVERIE_SETTINGS"] ?? "") ?? .account
    @Published var remoteServer: RemoteServer?
    @Published var status: String? = nil
    @Published var displays: [DisplayInfo] = []
    @Published var targetName: String? = nil
    /// 副屏现在是什么情况：设置、引导、菜单说同一套话。
    @Published var displayState = DisplayState.none
    /// 点过「去允许」，系统提示已经弹过，改说下一步怎么做。
    @Published var axAsked = false
    @Published var axTrusted = AXIsProcessTrusted()
    @Published var autostartOn = false
    /// 开机启动在系统设置里被关掉了，要用户去那里重新允许。
    @Published var autostartBlocked = false
    var turnStudioPage: ((Int) -> Void)?
    var repin: () -> Void = {}
    var displaysChanged: () -> Void = {}
    var showGuide: () -> Void = {}

    /// 用户点了才换屏。
    func useDisplay(_ screen: DisplayInfo, settings: SettingsStore) {
        settings.chooseDisplay(screen.uuid, name: screen.name)
        displaysChanged()
    }
    /// 副屏提示上的那一个按钮：旁边有别的屏就改用它，否则带去系统的显示器设置。
    func fixDisplay(settings: SettingsStore) {
        if let screen = displayState.offer { useDisplay(screen, settings: settings) } else { Self.openDisplaySettings() }
    }
    static func openDisplaySettings() {
        if let url = URL(string: "x-apple.systempreferences:com.apple.Displays-Settings.extension") { NSWorkspace.shared.open(url) }
    }
    /// 系统自己的「辅助功能」提示；只在用户点了要用它的功能后才弹。
    func requestAccessibility() {
        axAsked = true
        axTrusted = AXIsProcessTrustedWithOptions([kAXTrustedCheckOptionPrompt.takeUnretainedValue() as String: true] as CFDictionary)
    }
    static func openAccessibilitySettings() {
        if let url = URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility") { NSWorkspace.shared.open(url) }
    }

    /// 每次查完登录项都会调，参数是「有没有被系统关掉」。
    var loginItemChecked: (Bool) -> Void = { _ in }

    func refreshSystemState() {
        axTrusted = AXIsProcessTrusted()
        DispatchQueue.global().async {
            let on = Autostart.isOn, blocked = Autostart.isBlocked
            DispatchQueue.main.async {
                self.autostartOn = on; self.autostartBlocked = blocked
                self.loginItemChecked(blocked)
            }
        }
    }
}

/// 旧启动参数和菜单入口仍可用；只在左栏显示六项。
enum SettingsPane: String, Identifiable {
    case studio, appearance, music, quota, account, screen, remote, general

    static let visible: [Self] = [.studio, .appearance, .music, .quota, .account, .screen]
    var id: String { rawValue }
    var category: Self { self == .remote || self == .general ? .screen : self }

    var title: String {
        switch category {
        case .studio: L("版式工作台", "Layout Studio")
        case .appearance: L("外观与字体", "Look & Type")
        case .music: L("音乐播放", "Music")
        case .quota: L("额度与消费", "Usage & Spend")
        case .account: L("账号与接口", "Accounts & APIs")
        case .screen, .remote, .general: L("屏幕与通用", "Display & System")
        }
    }
}

struct SettingsView: View {
    @ObservedObject var settings: SettingsStore
    @ObservedObject var app: AppModel
    @ObservedObject var quota: QuotaStore
    @ObservedObject var cost: CostStore
    var snapshot = false
    var addAtInSnapshot: GridSlot?
    var initialProvider: QuotaProvider
    @SwiftUI.State private var studio: StudioDraftModel
    @SwiftUI.State private var studioSelection: StudioSelection
    @SwiftUI.State private var hoveredCategory: SettingsPane?
    @Environment(\.accessibilityReduceMotion) private var noMotion
    @Namespace private var railHighlight

    init(settings: SettingsStore, app: AppModel, quota: QuotaStore, cost: CostStore,
         snapshot: Bool = false, preview: BoardSettings? = nil, initialSelection: String? = nil,
         initialProvider: QuotaProvider = .deepseek, addAtInSnapshot: GridSlot? = nil) {
        self.settings = settings
        self.app = app
        self.quota = quota
        self.cost = cost
        self.snapshot = snapshot
        self.addAtInSnapshot = addAtInSnapshot
        self.initialProvider = initialProvider
        _studio = SwiftUI.State(initialValue: StudioDraftModel(applied: settings.board, preview: preview))
        let activePage = settings.activeBoardPage
        _studioSelection = SwiftUI.State(initialValue: StudioSelection(pageID: activePage.id,
                                                                      fallbackRole: activePage.role,
                                                                      widgetID: initialSelection))
    }

    private var pane: SettingsPane { app.settingsPane.category }
    private var dirty: Bool { studio.draft != settings.board }
    private var theme: SettingsTheme { SettingsTheme(settings.backdrop, dark: settings.systemIsDark) }

    var body: some View {
        HStack(alignment: .top, spacing: 28) {
            rail
            content
        }
        .padding(.horizontal, 32).padding(.bottom, 24)
        .foregroundStyle(theme.text)
        .font(settingsFont(15))
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(theme.background)
        .overlay(alignment: .topTrailing) {
            SettingsSegments(choices: Lang.allCases, value: $settings.language) { $0 == .zh ? "中文" : "EN" }
                .accessibilityLabel(L("界面语言", "Language"))
                .padding(.trailing, 32).padding(.top, 14)
        }
        .overlay(alignment: .topLeading) {
            if snapshot {
                HStack(spacing: 8) {
                    ForEach([UInt32(0xFF5F57), 0xFEBC2E, 0x28C840], id: \.self) {
                        Circle().fill(Color(hex: $0)).frame(width: 12, height: 12)
                    }
                }
                .padding(.leading, 20).padding(.top, 20).accessibilityHidden(true)
            }
        }
        .environment(\.settingsTheme, theme)
        .environment(\.colorScheme, theme.dark ? .dark : .light)
        .toggleStyle(SettingsToggleStyle())
        .id(settings.globalFont)
        .onChange(of: settings.board) { before, after in
            if studio.draft == before { studio.discard(to: after) }
        }
    }

    private var rail: some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(L("设置", "Settings")).font(settingsFont(26, 700))
                .frame(height: 40).padding(.leading, 12).padding(.bottom, 16)
                .accessibilityAddTraits(.isHeader)
            ForEach(SettingsPane.visible) { category in
                railItem(category)
            }
            Spacer(minLength: 16)
            deviceCard
        }
        .padding(.top, 56)
        .frame(width: 204)
    }

    private func railLabel(_ category: SettingsPane, selected: Bool, meta showMeta: Bool) -> some View {
        HStack(spacing: 0) {
            Text(category.title).font(settingsFont(15, selected ? 640 : 560)).lineLimit(1).fixedSize()
            Spacer(minLength: 4)
            HStack(spacing: 6) {
                if category == .studio && dirty { Circle().fill(theme.accent).frame(width: 7, height: 7) }
                if showMeta { Text(meta(category)).font(settingsFont(13)).foregroundStyle(theme.text3).lineLimit(1) }
            }
            .fixedSize()
        }
    }

    private func railItem(_ category: SettingsPane) -> some View {
        let selected = category == pane
        let shape = RoundedRectangle(cornerRadius: 22, style: .continuous)
        return Button {
            withAnimation(noMotion ? nil : .spring(duration: 0.42, bounce: 0)) { app.settingsPane = category }
        } label: {
            HStack(spacing: 12) {
                SettingsRailIcon(pane: category)
                    .stroke(style: StrokeStyle(lineWidth: 1.6, lineCap: .round, lineJoin: .round))
                    .frame(width: 18, height: 18)
                    .foregroundStyle(selected ? theme.accent : theme.text2)
                // 分页名优先：英文名较长时先藏右侧摘要，名字不截断。
                ViewThatFits(in: .horizontal) {
                    railLabel(category, selected: selected, meta: true)
                    railLabel(category, selected: selected, meta: false)
                }
            }
            .padding(.leading, 12).padding(.trailing, 14).frame(height: 44)
            .background {
                if selected {
                    shape.fill(theme.panel)
                        .shadow(color: theme.shadowTint.opacity(theme.dark ? 0.25 : 0.05), radius: 1, y: 1)
                        .shadow(color: theme.shadowTint.opacity(theme.dark ? 0.18 : 0.07), radius: 14, y: 10)
                        .matchedGeometryEffect(id: "category", in: railHighlight)
                } else if hoveredCategory == category {
                    shape.fill(theme.text.opacity(SettingsTheme.hoverOpacity))
                }
            }
            .contentShape(shape)
        }
        .buttonStyle(.plain)
        .onHover { inside in
            withAnimation(noMotion ? nil : .easeOut(duration: 0.15)) {
                if inside { hoveredCategory = category }
                else if hoveredCategory == category { hoveredCategory = nil }
            }
        }
        .accessibilityAddTraits(selected ? .isSelected : [])
        .accessibilityValue(meta(category))
    }

    /// 侧栏右侧的短提示：只说这一页现在是什么状态。
    private func meta(_ category: SettingsPane) -> String {
        switch category {
        case .studio: return dirty ? L("草稿", "Draft") : settings.board.preset.studioTitle
        case .appearance: return settings.backdrop.title
        case .music:
            return settings.allowedSources.isEmpty ? L("全部来源", "All")
                : L("\(settings.allowedSources.count) 个来源", "\(settings.allowedSources.count) apps")
        case .quota: return settings.costPeriod.title
        case .account:
            let count = QuotaProvider.cliProviders.count + settings.enabledExtraProviders.count
            return L("\(count) 家", "\(count)")
        default:
            return settings.boardTargetSize == nil ? L("未连接", "Offline")
                : settings.evictorEnabled ? L("已接管", "Managed") : L("已连接", "Connected")
        }
    }

    private var deviceCard: some View {
        let size = settings.boardTargetSize
        let name = size == nil ? app.displayState.title ?? L("未检测到副屏", "No second display") : app.targetName ?? L("副屏", "Second display")
        let detail = size.map { "\(Int($0.width))×\(Int($0.height)) · " + (settings.evictorEnabled ? L("已接管", "Managed") : L("已连接", "Connected")) }
            ?? { switch app.displayState {
                case .choose(let screen), .replaced(_, let screen): screen.name
                case .gone(let name): name ?? L("插上副屏后自动显示", "Shows up when connected")
                case .mirrored: Copy.s1m_a_d
                case .none, .ready: L("插上副屏后自动显示", "Shows up when connected")
            } }()
        return VStack(alignment: .leading, spacing: 4) {
            HStack(spacing: 8) {
                Circle().fill(size == nil ? theme.accent : theme.ok).frame(width: 8, height: 8).padding(.horizontal, 3)
                Text(name).font(settingsFont(13, 640)).lineLimit(size == nil ? 2 : 1)
            }
            Text(detail).font(settingsFont(13)).foregroundStyle(theme.text2).lineLimit(1)
                .padding(.leading, 22)
        }
        .padding(.horizontal, 16).padding(.vertical, 14)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(RoundedRectangle(cornerRadius: 20, style: .continuous).fill(theme.text.opacity(0.045)))
        .accessibilityElement(children: .combine)
    }

    private var content: some View {
        Group {
            if pane == .studio {
                BoardStudioView(settings: settings, quota: quota, app: app, model: $studio,
                                selection: $studioSelection, snapshot: snapshot, addAtInSnapshot: addAtInSnapshot)
                    .padding(.top, 64)
            } else if snapshot {
                paneContent.padding(.top, 64)
            } else {
                ScrollView {
                    paneContent.padding(.top, 64).padding(.bottom, 8).padding(.horizontal, 2)
                }
                .scrollBounceBehavior(.basedOnSize)
                .scrollIndicators(.never)
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
    }

    @ViewBuilder private var paneContent: some View {
        VStack(alignment: .leading, spacing: 24) {
            switch pane {
            case .appearance: SettingsAppearance(settings: settings, snapshot: snapshot)
            case .music: SettingsMusic(settings: settings, snapshot: snapshot)
            case .quota: SettingsUsage(settings: settings, quota: quota, cost: cost, snapshot: snapshot)
            case .account: SettingsAccounts(settings: settings, quota: quota, snapshot: snapshot, initialProvider: initialProvider)
            case .screen: SettingsDisplay(settings: settings, app: app, snapshot: snapshot)
            default: EmptyView()
            }
        }
        .frame(maxWidth: .infinity, alignment: .topLeading)
    }
}

private struct SettingsRailIcon: Shape {
    let pane: SettingsPane

    func path(in rect: CGRect) -> Path {
        var path = Path()
        func line(_ points: [CGPoint]) {
            guard let first = points.first else { return }
            path.move(to: first)
            for p in points.dropFirst() { path.addLine(to: p) }
        }
        func point(_ x: CGFloat, _ y: CGFloat) -> CGPoint { CGPoint(x: x, y: y) }
        func box(_ x: CGFloat, _ y: CGFloat, _ w: CGFloat, _ h: CGFloat, _ r: CGFloat = 2) {
            path.addRoundedRect(in: CGRect(x: x, y: y, width: w, height: h), cornerSize: CGSize(width: r, height: r))
        }
        func ring(_ x: CGFloat, _ y: CGFloat, _ d: CGFloat) {
            path.addEllipse(in: CGRect(x: x, y: y, width: d, height: d))
        }
        switch pane {
        case .studio: box(1.2, 2, 15.6, 14); line([point(7, 2), point(7, 16)]); line([point(7, 8), point(17, 8)])
        case .appearance:
            ring(5, 5, 8)
            for i in 0..<8 {
                let angle = Double(i) * .pi / 4
                line([point(9 + cos(angle) * 6.4, 9 + sin(angle) * 6.4), point(9 + cos(angle) * 8, 9 + sin(angle) * 8)])
            }
        case .music:
            line([point(7, 13), point(7, 4), point(16, 2), point(16, 11)])
            path.addEllipse(in: CGRect(x: 2, y: 12, width: 5, height: 4))
            path.addEllipse(in: CGRect(x: 11, y: 10, width: 5, height: 4))
        case .quota:
            path.addArc(center: point(9, 9), radius: 7.3, startAngle: .degrees(-90), endAngle: .degrees(0), clockwise: true)
            line([point(9, 1.7), point(9, 9), point(16.3, 9)])
            path.move(to: point(12, 1.8))
            path.addQuadCurve(to: point(16.2, 6), control: point(15.3, 2.7))
        case .account:
            ring(6, 1.6, 6)
            path.move(to: point(2.7, 15.8))
            path.addQuadCurve(to: point(15.3, 15.8), control: point(9, 4.8))
            path.closeSubpath()
        default:
            box(1, 2, 16, 11)
            line([point(9, 13), point(9, 16)]); line([point(5, 16), point(13, 16)])
        }
        return path.applying(CGAffineTransform(scaleX: rect.width / 18, y: rect.height / 18))
    }
}

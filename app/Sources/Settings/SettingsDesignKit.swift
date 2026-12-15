import SwiftUI

/// 主屏表面独立于副屏的 Palette，主题同步但不更改副屏颜色。
struct SettingsTheme {
    let backdrop: Backdrop
    let background, panelTop, panelBottom, inset, text, text2, text3, accent, accentEnd: Color

    init(_ backdrop: Backdrop, dark: Bool = false) {
        self.backdrop = backdrop == .system ? (dark ? .night : .light) : backdrop
        let values: [UInt32]
        switch self.backdrop {
        case .night: values = [0x23201D, 0x2F2B26, 0x2A2622, 0x26221E, 0xF5F1E9, 0xCBC0B4, 0xC4B9AC, 0xFF824D, 0xFFA577]
        case .butter: values = [0xF3E6C4, 0xFFF9EB, 0xFCF2DA, 0xEDE0BC, 0x2B2114, 0x5D4E35, 0x594B37, 0xD96528, 0xF08A4B]
        case .pink: values = [0xF5D9E3, 0xFFF6F9, 0xFCEBF1, 0xEFCEDB, 0x2D1922, 0x5D3747, 0x653E4E, 0xDF4B77, 0xF4789D]
        case .light, .system: values = [0xF7F2E8, 0xFFFDF8, 0xFBF6EE, 0xF0EAE0, 0x211D17, 0x5E554B, 0x5C5147, 0xE26A2C, 0xF58D54]
        }
        background = Color(hex: values[0]); panelTop = Color(hex: values[1]); panelBottom = Color(hex: values[2])
        inset = Color(hex: values[3]); text = Color(hex: values[4]); text2 = Color(hex: values[5])
        text3 = Color(hex: values[6]); accent = Color(hex: values[7]); accentEnd = Color(hex: values[8])
    }

    var dark: Bool { backdrop == .night }
    static let controlOpacity = 0.07
    static let indicatorOpacity = 0.08
    static let selectionOpacity = 0.13
    static let hoverOpacity = 0.045
    var ink06: Color { text.opacity(Self.controlOpacity) }
    var ink08: Color { text.opacity(Self.indicatorOpacity) }
    var selectionFill: Color { accent.opacity(Self.selectionOpacity) }
    var border: Color { text.opacity(0.10) }
    var onPrimary: Color { dark ? background : panelTop }
    var accentText: Color {
        switch backdrop {
        case .night: Color(hex: 0xFFA577)
        case .pink: Color(hex: 0x8B1D42)
        case .butter: Color(hex: 0x843114)
        default: Color(hex: 0x923713)
        }
    }
    static let dangerOpacity = 0.10
    var dangerFill: Color { danger.opacity(Self.dangerOpacity) }
    var danger: Color {
        switch backdrop {
        case .light, .system: Color(hex: 0x8F2230)
        case .butter: Color(hex: 0x851E2A)
        case .pink: Color(hex: 0x7E182B)
        case .night: Color(hex: 0xFFA8AA)
        }
    }
    /// 分段控件里选中那一格、开关圆钮下的浮起面。
    var raised: Color { dark ? Color(hex: 0x46403A) : panelTop }
    /// 状态点里的「正常」，只用于圆点，不用于文字。
    var ok: Color { dark ? Color(hex: 0x7FD796) : Color(hex: 0x2F8A4E) }
    var hairline: Color { text.opacity(0.07) }
    var shadowTint: Color { dark ? .black : Color(hex: 0x503719) }
    /// 开关圆钮、滑杆圆钮、舞台把手。
    var knob: Color { Color(hex: 0xFFFFFF) }
    /// 品牌色图标块、强调色勾选里的白色图形（不是正文）。
    var onBrand: Color { Color(hex: 0xFFFFFF) }
    /// 主题色板样片的描边。
    var swatchRing: Color { Color(hex: 0x000000).opacity(0.12) }
    /// 额度顺序标签的序号圆：本块自选用深强调色，跟随额度页用次要文字色；数字都用 `onPrimary`。
    func orderFill(muted: Bool) -> Color { muted ? text2 : accentText }
    var wash: LinearGradient { LinearGradient(colors: [accent, accentEnd], startPoint: .leading, endPoint: .trailing) }
    var panel: LinearGradient { LinearGradient(colors: [panelTop, panelBottom], startPoint: .topLeading, endPoint: .bottomTrailing) }
}

private struct SettingsThemeKey: EnvironmentKey {
    static let defaultValue = SettingsTheme(.light)
}

extension EnvironmentValues {
    var settingsTheme: SettingsTheme {
        get { self[SettingsThemeKey.self] }
        set { self[SettingsThemeKey.self] = newValue }
    }
}

func settingsFont(_ size: CGFloat, _ weight: Double = 480, bevel: Double = 60) -> Font {
    (GlobalFont.font(family: typeSettings.globalFont, size: size, weight: weight, bevel: bevel)
        ?? .custom("STYuanti-SC-Regular", size: size)).monospacedDigit()
}

// MARK: - 三层：窗底 → 分组面板（行间细线）→ 米色预览底

/// 段落：标题在面板外，右侧可放这一段的总开关或操作。
struct SettingsSection<Trailing: View, Content: View>: View {
    let title: String
    var meta: String? = nil
    @ViewBuilder var trailing: Trailing
    @ViewBuilder var content: Content
    @Environment(\.settingsTheme) private var theme

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack(spacing: 12) {
                Text(title).font(settingsFont(17, 640)).lineLimit(1).fixedSize().accessibilityAddTraits(.isHeader)
                if let meta { Text(meta).font(settingsFont(13)).foregroundStyle(theme.text2).lineLimit(1) }
                Spacer(minLength: 8)
                HStack(spacing: 8) { trailing }
            }
            .frame(minHeight: 32)
            content
        }
    }
}

extension SettingsSection where Trailing == EmptyView {
    init(title: String, meta: String? = nil, @ViewBuilder content: () -> Content) {
        self.init(title: title, meta: meta, trailing: { EmptyView() }, content: content)
    }
}

/// 分组面板：圆角 20、浅渐变、柔和投影，行与行之间用 `SettingsHairline` 分开。
struct SettingsGroup<Content: View>: View {
    @ViewBuilder var content: Content
    @Environment(\.settingsTheme) private var theme

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: 20, style: .continuous)
        VStack(alignment: .leading, spacing: 0) { content }
            .frame(maxWidth: .infinity, alignment: .leading)
            .background {
                shape.fill(theme.panel)
                    .shadow(color: theme.shadowTint.opacity(theme.dark ? 0.25 : 0.05), radius: 1, y: 1)
                    .shadow(color: theme.shadowTint.opacity(theme.dark ? 0.18 : 0.07), radius: 14, y: 10)
            }
            .overlay(shape.strokeBorder(theme.text.opacity(0.06)).allowsHitTesting(false))
            .clipShape(shape)
    }
}

/// 行间细线；有图标块的行从文字处开始。
struct SettingsHairline: View {
    var leading: CGFloat = 20
    @Environment(\.settingsTheme) private var theme
    var body: some View {
        Rectangle().fill(theme.hairline).frame(height: 1)
            .padding(.leading, leading).padding(.trailing, 20)
            .accessibilityHidden(true)
    }
}

struct SettingsStatus: Equatable {
    enum Tone { case ok, warn, idle }
    let text: String
    var tone: Tone = .ok
}

/// 状态：圆点 + 文字。提醒用强调色圆点和深橙字，正常用绿点和次级字。
struct SettingsStatusLabel: View {
    let status: SettingsStatus
    @Environment(\.settingsTheme) private var theme
    var body: some View {
        HStack(spacing: 6) {
            Circle().fill(dot).frame(width: 7, height: 7)
            Text(status.text).font(settingsFont(13, 560)).lineLimit(1)
                .foregroundStyle(status.tone == .warn ? theme.accentText : theme.text2)
        }
        .help(status.text)
    }
    private var dot: Color {
        switch status.tone {
        case .ok: theme.ok
        case .warn: theme.accent
        case .idle: theme.text.opacity(0.28)
        }
    }
}

/// 一行：可选图标块，标题，可选说明或状态，右侧控件。
struct SettingsItem<Leading: View, Trailing: View>: View {
    let title: String
    var detail: String? = nil
    var status: SettingsStatus? = nil
    var minHeight: CGFloat? = nil
    @ViewBuilder var leading: Leading
    @ViewBuilder var trailing: Trailing
    @Environment(\.settingsTheme) private var theme

    var body: some View {
        HStack(spacing: 12) {
            leading
            VStack(alignment: .leading, spacing: 3) {
                Text(title).font(settingsFont(15, 560)).lineLimit(1)
                if let detail { Text(detail).font(settingsFont(13)).foregroundStyle(theme.text2).lineLimit(1) }
                if let status { SettingsStatusLabel(status: status) }
            }
            .layoutPriority(1)
            Spacer(minLength: 8)
            HStack(spacing: 8) { trailing }
        }
        .padding(.horizontal, 20)
        .frame(minHeight: minHeight ?? (detail == nil && status == nil ? 52 : 56))
    }
}

extension SettingsItem where Leading == EmptyView {
    init(title: String, detail: String? = nil, status: SettingsStatus? = nil, minHeight: CGFloat? = nil,
         @ViewBuilder trailing: () -> Trailing) {
        self.init(title: title, detail: detail, status: status, minHeight: minHeight, leading: { EmptyView() }, trailing: trailing)
    }
}

/// 只读值：纯文字，不加底。
struct SettingsValue: View {
    let text: String
    @Environment(\.settingsTheme) private var theme
    var body: some View { Text(text).font(settingsFont(15)).foregroundStyle(theme.text2).lineLimit(1) }
}

/// 图标块：品牌色渐变方块里一个字或符号。
struct SettingsTile: View {
    let mark: String
    var colors: (UInt32, UInt32)? = nil
    var size: CGFloat = 30
    var symbol: String? = nil
    @Environment(\.settingsTheme) private var theme

    var body: some View {
        RoundedRectangle(cornerRadius: size * 0.3, style: .continuous)
            .fill(colors.map { LinearGradient(colors: [Color(hex: $0.0), Color(hex: $0.1)], startPoint: .topLeading, endPoint: .bottomTrailing) }
                  ?? LinearGradient(colors: [theme.text.opacity(0.08)], startPoint: .top, endPoint: .bottom))
            .frame(width: size, height: size)
            .overlay {
                Group {
                    if let symbol { Image(systemName: symbol).font(.system(size: size * 0.5, weight: .medium)) }
                    else { Text(mark).font(settingsFont(size * 0.46, 700)) }
                }
                .foregroundStyle(colors == nil ? theme.text2 : theme.onBrand)
            }
            .accessibilityHidden(true)
    }
}

/// 品牌色只用于图标块，界面其余颜色都走 SettingsTheme。
enum SettingsBrand {
    static func tile(_ provider: QuotaProvider) -> SettingsTile {
        switch provider {
        case .claude: SettingsTile(mark: "✳", colors: (0xFF7A3D, 0xFFA25E))
        case .codex: SettingsTile(mark: "C", colors: (0x2F7BFF, 0x64B5FF))
        case .antigravity: SettingsTile(mark: "A", colors: (0x7B5CFF, 0xA58CFF))
        default: SettingsTile(mark: String(provider.settingsName.prefix(1)).uppercased())
        }
    }
}

/// 勾选圈：内容子项用，比开关轻。
struct SettingsCheck: View {
    let title: String
    @Binding var isOn: Bool
    @Environment(\.settingsTheme) private var theme
    @Environment(\.isEnabled) private var enabled

    var body: some View {
        Button { isOn.toggle() } label: {
            HStack(spacing: 10) {
                ZStack {
                    Circle().strokeBorder(theme.text.opacity(isOn ? 0 : 0.25), lineWidth: 1.5)
                    if isOn {
                        Circle().fill(theme.wash)
                        Image(systemName: "checkmark").font(.system(size: 10, weight: .bold)).foregroundStyle(theme.onBrand)
                    }
                }
                .frame(width: 20, height: 20)
                Text(title).font(settingsFont(14)).foregroundStyle(isOn ? theme.text : theme.text2).lineLimit(1)
                Spacer(minLength: 0)
            }
            .frame(minHeight: 30).contentShape(Rectangle())
            .opacity(enabled ? 1 : 0.5)
        }
        .buttonStyle(.plain)
        .accessibilityLabel(title)
        .accessibilityValue(isOn ? L("已选", "Selected") : L("未选", "Not selected"))
    }
}

/// 顺序标签：选中的带序号，未选的是虚线框加号。
struct SettingsOrderChip: View {
    let title: String
    let order: Int?
    var muted = false
    let action: () -> Void
    @Environment(\.settingsTheme) private var theme
    @Environment(\.isEnabled) private var enabled

    var body: some View {
        Button(action: action) {
            HStack(spacing: 6) {
                if let order {
                    Text("\(order)").font(settingsFont(12, 700)).foregroundStyle(theme.onPrimary)
                        .frame(width: 20, height: 20).background(Circle().fill(theme.orderFill(muted: muted)))
                } else {
                    Text("+").font(settingsFont(15, 560)).foregroundStyle(theme.text3).frame(width: 14)
                }
                Text(title).font(settingsFont(13, order == nil ? 560 : 640)).lineLimit(1)
                    .foregroundStyle(order == nil ? theme.text2 : muted ? theme.text : theme.accentText)
            }
            .padding(.leading, order == nil ? 8 : 6).padding(.trailing, 12).frame(height: 30)
            .background(Capsule().fill(order == nil ? Color.clear : muted ? theme.ink06 : theme.selectionFill))
            .overlay {
                if order == nil {
                    Capsule().strokeBorder(theme.text.opacity(0.22), style: StrokeStyle(lineWidth: 1, dash: [3, 3]))
                }
            }
            .contentShape(Capsule())
            .opacity(enabled ? 1 : 0.45)
        }
        .buttonStyle(.plain)
        .fixedSize()
        .accessibilityLabel(title)
        .accessibilityValue(order.map { L("第 \($0) 项", "Position \($0)") } ?? L("未选", "Not selected"))
    }
}

// MARK: - 控件

enum SettingsButtonTone { case ghost, primary, selected, danger, plain }

struct SettingsButtonStyle: ButtonStyle {
    var tone: SettingsButtonTone = .ghost
    var height: CGFloat = 32
    var padding: CGFloat = 14
    var width: CGFloat? = nil
    @Environment(\.settingsTheme) private var theme
    @Environment(\.isEnabled) private var enabled
    @Environment(\.accessibilityReduceMotion) private var noMotion
    @SwiftUI.State private var hovered = false

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(settingsFont(13, 640))
            .lineLimit(1)
            .foregroundStyle(ink)
            .padding(.horizontal, padding)
            .frame(width: width).frame(minHeight: height)
            .background {
                Capsule().fill(fill).overlay {
                    Capsule().fill(hoverInk.opacity(enabled && hovered ? SettingsTheme.hoverOpacity : 0))
                }
            }
            .overlay(Capsule().strokeBorder(tone == .selected ? theme.accent.opacity(0.55) : .clear))
            .overlay(Capsule().fill(theme.text.opacity(configuration.isPressed ? 0.10 : 0)).allowsHitTesting(false))
            .contentShape(Capsule())
            .scaleEffect(configuration.isPressed && !noMotion ? 0.97 : 1)
            .opacity(enabled ? 1 : 0.45)
            .onHover { hovered = $0 }
            .animation(noMotion ? nil : .easeOut(duration: 0.15), value: hovered)
            .animation(noMotion ? nil : .spring(duration: 0.24, bounce: 0), value: configuration.isPressed)
    }

    private var hoverInk: Color { tone == .primary ? theme.onPrimary : theme.text }

    private var fill: Color {
        switch tone {
        case .primary: enabled ? theme.text : theme.ink08
        case .ghost: theme.ink06
        case .selected: theme.selectionFill
        case .danger: theme.dangerFill
        case .plain: .clear
        }
    }

    private var ink: Color {
        switch tone {
        case .primary: enabled ? theme.onPrimary : theme.text2
        case .selected: theme.accentText
        case .danger: theme.danger
        case .ghost, .plain: theme.text
        }
    }
}

/// 图标按钮：32 圆形。
struct SettingsIconButton: View {
    let symbol: String
    let title: String
    var size: CGFloat = 32
    let action: () -> Void
    var body: some View {
        Button(action: action) { Image(systemName: symbol).font(.system(size: 13, weight: .semibold)) }
            .buttonStyle(SettingsButtonStyle(height: size, padding: 0, width: size))
            .accessibilityLabel(title).help(title)
    }
}

struct SettingsSegments<Value: Hashable>: View {
    let choices: [Value]
    @Binding var value: Value
    var compact = false
    var controlHeight: CGFloat? = nil
    var label: (Value) -> String
    @Environment(\.settingsTheme) private var theme
    @Environment(\.accessibilityReduceMotion) private var noMotion
    @Namespace private var indicator

    var body: some View {
        HStack(spacing: 2) {
            ForEach(choices, id: \.self) { choice in
                let on = choice == value
                Button {
                    withAnimation(noMotion ? nil : .spring(duration: 0.42, bounce: 0)) { value = choice }
                } label: {
                    Text(label(choice))
                        .font(settingsFont(13, on ? 640 : 560))
                        .foregroundStyle(on ? theme.text : theme.text2)
                        .lineLimit(1).fixedSize(horizontal: true, vertical: false)
                        .padding(.horizontal, compact ? 9 : 12)
                        .frame(height: (controlHeight ?? (compact ? 28 : 32)) - 6)
                        .background {
                            if on {
                                Capsule().fill(theme.raised)
                                    .shadow(color: theme.shadowTint.opacity(theme.dark ? 0.35 : 0.14), radius: 1.5, y: 1)
                                    .matchedGeometryEffect(id: "segment", in: indicator)
                            }
                        }
                        .contentShape(Capsule())
                }
                .buttonStyle(.plain)
                .accessibilityAddTraits(on ? .isSelected : [])
            }
        }
        .padding(3)
        .background(Capsule().fill(theme.ink06))
        .fixedSize()
    }
}

struct SettingsChoice<Value: Hashable>: View {
    let title: String
    let choices: [Value]
    @Binding var value: Value
    var compact = false
    /// 按钮上固定显示的字；空时显示当前值。
    var display: String? = nil
    var label: (Value) -> String

    @SwiftUI.State private var open = false
    @Environment(\.settingsTheme) private var theme

    var body: some View {
        Button { open.toggle() } label: {
            HStack(spacing: 6) {
                Text(display ?? label(value)).lineLimit(1)
                Image(systemName: "chevron.down").font(.system(size: 10, weight: .semibold)).foregroundStyle(theme.text2)
            }
        }
        .buttonStyle(SettingsButtonStyle(height: compact ? 28 : 32, padding: compact ? 10 : 14))
        .fixedSize()
        .accessibilityLabel(title)
        .accessibilityValue(label(value))
        .popover(isPresented: $open, arrowEdge: .bottom) {
            Group {
                if choices.count > 8 {
                    ScrollView { options }.frame(maxHeight: 320)
                } else {
                    options
                }
            }
            .padding(8).frame(minWidth: 180).background(theme.panelTop)
            .environment(\.settingsTheme, theme)
        }
    }

    private var options: some View {
        VStack(alignment: .leading, spacing: 2) {
            ForEach(choices, id: \.self) { choice in
                Button { value = choice; open = false } label: {
                    HStack {
                        Text(label(choice))
                        Spacer()
                        if choice == value { Image(systemName: "checkmark").font(.system(size: 11, weight: .bold)) }
                    }
                    .frame(maxWidth: .infinity, alignment: .leading)
                }
                .buttonStyle(SettingsButtonStyle(tone: choice == value ? .selected : .plain))
            }
        }
    }
}

/// 弹出的一列操作（⋯ 菜单）。
struct SettingsActionMenu: View {
    struct Action: Identifiable {
        let id = UUID()
        let title: String
        var symbol: String? = nil
        var danger = false
        var enabled = true
        let run: () -> Void
    }
    let title: String
    var symbol = "ellipsis"
    let actions: [Action]
    @SwiftUI.State private var open = false
    @Environment(\.settingsTheme) private var theme

    var body: some View {
        SettingsIconButton(symbol: symbol, title: title) { open.toggle() }
            .popover(isPresented: $open, arrowEdge: .bottom) {
                VStack(alignment: .leading, spacing: 2) {
                    ForEach(actions) { action in
                        Button {
                            open = false
                            action.run()
                        } label: {
                            HStack(spacing: 8) {
                                if let symbol = action.symbol { Image(systemName: symbol).frame(width: 16) }
                                Text(action.title)
                                Spacer(minLength: 0)
                            }
                            .frame(maxWidth: .infinity, alignment: .leading)
                        }
                        .buttonStyle(SettingsButtonStyle(tone: action.danger ? .danger : .plain))
                        .disabled(!action.enabled)
                    }
                }
                .padding(8).frame(minWidth: 190).background(theme.panelTop)
                .environment(\.settingsTheme, theme)
            }
    }
}

struct SettingsToggleStyle: ToggleStyle {
    var compact = false
    var iconOnly = false
    @Environment(\.settingsTheme) private var theme
    @Environment(\.isEnabled) private var enabled
    @Environment(\.accessibilityReduceMotion) private var noMotion

    func makeBody(configuration: Configuration) -> some View {
        let width: CGFloat = compact ? 36 : 44
        let height: CGFloat = compact ? 21 : 26
        Button {
            withAnimation(noMotion ? nil : .spring(duration: 0.28, bounce: 0)) { configuration.isOn.toggle() }
        } label: {
            HStack(spacing: 8) {
                if !iconOnly {
                    configuration.label.font(settingsFont(compact ? 14 : 15, 560))
                        .lineLimit(1)
                    Spacer(minLength: 4)
                }
                Capsule().fill(theme.text.opacity(0.14))
                    .overlay { Capsule().fill(theme.wash).opacity(configuration.isOn ? 1 : 0) }
                    .overlay(alignment: configuration.isOn ? .trailing : .leading) {
                        Circle().fill(configuration.isOn || !theme.dark ? theme.knob : theme.text)
                            .frame(width: height - 4, height: height - 4).padding(2)
                            .shadow(color: theme.shadowTint.opacity(0.22), radius: 1.5, y: 1)
                    }
                    .frame(width: width, height: height)
            }
            .foregroundStyle(theme.text).opacity(enabled ? 1 : 0.5)
            .frame(minHeight: compact ? 28 : 32).contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityValue(configuration.isOn ? L("开启", "On") : L("关闭", "Off"))
    }
}

/// 只有开关的行尾。
struct SettingsSwitch: View {
    let title: String
    @Binding var isOn: Bool
    var body: some View {
        Toggle(title, isOn: $isOn).toggleStyle(SettingsToggleStyle(iconOnly: true)).accessibilityLabel(title)
    }
}

struct SettingsField: View {
    let title: String
    @Binding var value: String
    var secure = false
    var snapshot = false
    var placeholder: String? = nil
    var leadingSymbol: String? = nil
    var height: CGFloat = 36
    @Environment(\.settingsTheme) private var theme
    @FocusState private var focused: Bool

    var body: some View {
        HStack(spacing: 8) {
            if let leadingSymbol {
                Image(systemName: leadingSymbol).font(.system(size: 12, weight: .semibold)).foregroundStyle(theme.text3)
            }
            input
        }
        .font(settingsFont(14)).lineLimit(1)
        .textFieldStyle(.plain).focusEffectDisabled()
        .foregroundStyle(theme.text)
        .padding(.horizontal, 12).frame(height: height)
        .background(RoundedRectangle(cornerRadius: 12, style: .continuous).fill(theme.inset.opacity(0.6)))
        .overlay(RoundedRectangle(cornerRadius: 12, style: .continuous)
            .strokeBorder(focused ? theme.accent : theme.text.opacity(0.13)).allowsHitTesting(false))
        .accessibilityLabel(title)
    }

    @ViewBuilder private var input: some View {
        let prompt = placeholder ?? title
        if snapshot {
            Text(value.isEmpty ? prompt : secure ? "••••••••" : value)
                .foregroundStyle(value.isEmpty ? theme.text3 : theme.text)
                .frame(maxWidth: .infinity, alignment: .leading)
        } else if secure {
            SecureField("", text: $value, prompt: Text(prompt).foregroundStyle(theme.text3))
                .focused($focused)
        } else {
            TextField("", text: $value, prompt: Text(prompt).foregroundStyle(theme.text3))
                .focused($focused)
        }
    }
}

/// 滑杆本体：两端短字，渐变填充，白色圆钮。
struct SettingsSlider: View {
    let title: String
    let reading: String
    let start: String
    let end: String
    @Binding var value: Double
    let range: ClosedRange<Double>
    var steps = false
    @Environment(\.settingsTheme) private var theme

    /// 两端字统一宽度，几条滑杆的轨道才对齐；英文词（Square、Round）比单个汉字宽。
    private var labelWidth: CGFloat { Lang.current == .en ? 52 : 28 }

    private var fraction: Double { (value - range.lowerBound) / (range.upperBound - range.lowerBound) }

    var body: some View {
        HStack(spacing: 10) {
            Text(start).lineLimit(1).frame(width: labelWidth, alignment: .trailing)
            GeometryReader { proxy in
                let width = max(1, proxy.size.width - 20)
                ZStack(alignment: .leading) {
                    Capsule().fill(theme.text.opacity(0.10)).frame(height: 6).padding(.horizontal, 10)
                    if steps {
                        let count = Int(range.upperBound - range.lowerBound)
                        ForEach(0...count, id: \.self) { tick in
                            Circle().fill(theme.text.opacity(0.22)).frame(width: 4, height: 4)
                                .offset(x: width * Double(tick) / Double(max(1, count)) + 8)
                        }
                    }
                    Capsule().fill(theme.wash).frame(width: max(0, width * fraction), height: 6).offset(x: 10)
                    Circle().fill(theme.knob).frame(width: 20, height: 20)
                        .shadow(color: theme.shadowTint.opacity(0.25), radius: 2, y: 1)
                        .offset(x: width * fraction)
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .leading)
                .contentShape(Rectangle())
                .gesture(DragGesture(minimumDistance: 0).onChanged {
                    let f = min(1, max(0, ($0.location.x - 10) / width))
                    value = (range.lowerBound + f * (range.upperBound - range.lowerBound)).rounded()
                })
            }
            .frame(height: 24)
            .accessibilityElement(children: .ignore)
            .accessibilityLabel(title).accessibilityValue(reading)
            .accessibilityAdjustableAction { direction in
                switch direction {
                case .increment: value = min(range.upperBound, value + 1)
                case .decrement: value = max(range.lowerBound, value - 1)
                @unknown default: break
                }
            }
            Text(end).lineLimit(1).frame(width: labelWidth, alignment: .leading)
        }
        .font(settingsFont(13)).foregroundStyle(theme.text2)
        .help(reading)
    }
}

struct SettingsInset: ViewModifier {
    var radius: CGFloat = 14
    @Environment(\.settingsTheme) private var theme
    func body(content: Content) -> some View {
        content.background(RoundedRectangle(cornerRadius: radius, style: .continuous).fill(theme.inset))
    }
}

extension View {
    func settingsInset(radius: CGFloat = 14) -> some View { modifier(SettingsInset(radius: radius)) }
}

/// 窗口里可滚动；离屏快照不画滚动视图里的内容，所以快照时直接平铺并裁掉多出的部分。
struct SettingsScroll<Content: View>: View {
    let snapshot: Bool
    @ViewBuilder var content: Content
    var body: some View {
        if snapshot {
            Color.clear
                .overlay(alignment: .top) { VStack(spacing: 0) { content }.fixedSize(horizontal: false, vertical: true) }
                .clipped()
        } else {
            ScrollView { content }.scrollIndicators(.never).scrollBounceBehavior(.basedOnSize)
        }
    }
}

import SwiftUI
import AppKit

extension Color {
    init(hex: UInt32, _ a: Double = 1) {
        self.init(.sRGB, red: Double((hex >> 16) & 0xFF) / 255, green: Double((hex >> 8) & 0xFF) / 255,
                  blue: Double(hex & 0xFF) / 255, opacity: a)
    }
}

/// 配色主题：黑（夜读）、白（浅色）、奶黄、淡粉，跟随系统在黑和白之间切。音乐页永远跟封面取色，奶黄和淡粉只改额度和消费页。
enum Backdrop: String, CaseIterable, Identifiable {
    case night, light, butter, pink, system
    var id: String { rawValue }
    var title: String {
        switch self {
        case .night: return L("夜读", "Cocoa")
        case .light: return L("纸白", "Paper")
        case .butter: return L("奶黄", "Butter")
        case .pink: return L("淡粉", "Petal")
        case .system: return L("跟随系统", "System")
        }
    }
    func resolved(systemIsDark: Bool) -> Palette {
        switch self {
        case .night: return .night
        case .light: return .light
        case .butter: return .butter
        case .pink: return .pink
        case .system: return systemIsDark ? .night : .light
        }
    }
}

/// 一套配色。界面里不直接写白色黑色，轨道、描边、分隔都用 ink（深色主题是白，浅色主题是黑）。
struct Palette: Equatable, Sendable {
    var name: String
    var isLight = false
    var bg: Color
    var text = Color(hex: 0xF5F5F7)
    var text2 = Color(hex: 0x9C9CA3)
    var text3 = Color(hex: 0x6B6B72)
    var panelTop: Color
    var panelBottom: Color
    var capsuleTop: Color
    var capsuleBottom: Color
    var ink = Color.white
    var inkScale = 1.0
    var warn = Color(hex: 0xFFC04D)
    var glowWarm = 0.14
    var glowCool = 0.14
    var albumGlow = 1.0          // 封面氛围光强度倍数
    var shadow = 1.0             // 阴影强度倍数
    var panelShadow = 0.0        // 卡片投影（浅色主题靠它分层）
    var playFill = Color.white
    var playIcon = Color(hex: 0x111114)
    var bottomShade = Color.black.opacity(0.35)

    static let night = Palette(name: "night", bg: Color(hex: 0x07080A), panelTop: Color(hex: 0x17181D), panelBottom: Color(hex: 0x0E0F12),
                               capsuleTop: Color(hex: 0x1B1C22), capsuleBottom: Color(hex: 0x111216))
    static let light = Palette(name: "light", isLight: true, bg: Color(hex: 0xFFFFFF),
                               text: Color(hex: 0x1D1D1F), text2: Color(hex: 0x6E6E73), text3: Color(hex: 0xA1A1A6),
                               panelTop: Color(hex: 0xFFFFFF), panelBottom: Color(hex: 0xFBFBFA),
                               capsuleTop: Color(hex: 0xFFFFFF), capsuleBottom: Color(hex: 0xF5F5F4),
                               ink: Color(hex: 0x1D1D1F), inkScale: 0.6, warn: Color(hex: 0xC27400),
                               glowWarm: 0.13, glowCool: 0.11, albumGlow: 0.7, shadow: 0.3, panelShadow: 0.07,
                               playFill: Color(hex: 0x1D1D1F), playIcon: .white, bottomShade: .clear)
    /// 奶黄：底和卡片都带一层暖黄，次要文字偏棕；彩色数字和圆环不变。
    static let butter = Palette(name: "butter", isLight: true, bg: Color(hex: 0xF3E6C4),
                                text: Color(hex: 0x1D1D1F), text2: Color(hex: 0x786B52), text3: Color(hex: 0xAE9F80),
                                panelTop: Color(hex: 0xFFF8E6), panelBottom: Color(hex: 0xFCF1D8),
                                capsuleTop: Color(hex: 0xFFF8E6), capsuleBottom: Color(hex: 0xF7EBCD),
                                ink: Color(hex: 0x3A2C10), inkScale: 0.6, warn: Color(hex: 0xC27400),
                                glowWarm: 0.13, glowCool: 0.11, albumGlow: 0.7, shadow: 0.3, panelShadow: 0.10,
                                playFill: Color(hex: 0x1D1D1F), playIcon: .white, bottomShade: .clear)

    /// 淡粉：取自音乐页柔和粉色调（#F2A0BC 一带），底更柔、卡片近白带粉；彩色数字和圆环不变。
    static let pink = Palette(name: "pink", isLight: true, bg: Color(hex: 0xF4C9D6),
                              text: Color(hex: 0x1D1D1F), text2: Color(hex: 0x87596B), text3: Color(hex: 0xBC93A3),
                              panelTop: Color(hex: 0xFFF3F7), panelBottom: Color(hex: 0xFCE6EE),
                              capsuleTop: Color(hex: 0xFFF3F7), capsuleBottom: Color(hex: 0xF9DFE8),
                              ink: Color(hex: 0x3D1526), inkScale: 0.6, warn: Color(hex: 0xC2410C),
                              glowWarm: 0.13, glowCool: 0.11, albumGlow: 0.7, shadow: 0.3, panelShadow: 0.10,
                              playFill: Color(hex: 0x1D1D1F), playIcon: .white, bottomShade: .clear)

    /// 音乐页用的配色：奶黄、淡粉在音乐页按白处理（背景跟封面走，不铺底色）。
    var forMusic: Palette { name == "butter" || name == "pink" ? .light : self }

    /// 上屏时用：奶黄、淡粉把音乐页那套白也织进同一套颜色里，每一页按自己环境里的明暗取哪一套（`pageScheme`）。
    /// 翻进、翻出音乐页就不用换全局配色，整棵视图不重建，翻页途中两页各用各的颜色。
    var onScreen: Palette { name == "butter" ? .wovenButter : name == "pink" ? .wovenPink : self }
    /// 拆回一页实际用的那套固定颜色。
    func plain(music: Bool) -> Palette {
        guard woven else { return self }
        return music ? .light : name == "butter" ? .butter : .pink
    }
    /// 一页该用的明暗；不是织过的配色就照旧。
    func pageScheme(music: Bool, else now: ColorScheme) -> ColorScheme { woven ? music ? .dark : .light : now }

    var woven = false
    private var wovenShade = Color.clear
    private static let wovenButter = weave(.butter), wovenPink = weave(.pink)
    private static func weave(_ p: Palette) -> Palette {
        func two(_ k: KeyPath<Palette, Color>) -> Color { pair(p[keyPath: k], music: Palette.light[keyPath: k]) }
        var out = p
        out.woven = true
        out.bg = two(\.bg); out.text = two(\.text); out.text2 = two(\.text2); out.text3 = two(\.text3)
        out.panelTop = two(\.panelTop); out.panelBottom = two(\.panelBottom); out.capsuleTop = two(\.capsuleTop); out.capsuleBottom = two(\.capsuleBottom)
        out.ink = two(\.ink); out.warn = two(\.warn); out.playFill = two(\.playFill); out.playIcon = two(\.playIcon); out.bottomShade = two(\.bottomShade)
        out.wovenShade = pair(.black.opacity(p.panelShadow), music: .black.opacity(Palette.light.panelShadow))
        return out
    }
    private static func pair(_ base: Color, music: Color) -> Color {
        let a = NSColor(base), b = NSColor(music)
        return Color(nsColor: NSColor(name: nil) { $0.bestMatch(from: [.aqua, .darkAqua]) == .darkAqua ? b : a })
    }
    /// 卡片投影的颜色。
    var panelShade: Color { woven ? wovenShade : .black.opacity(panelShadow) }
}

/// 视觉常量：v2 定稿（design/directions/DIRECTIONS.md）。字号只从这里取；颜色随配色走。
enum T {
    private nonisolated(unsafe) static var displayPalette = Palette.night
    /// 只在同步渲染工作台缩略图的调用栈生效，不写实体副屏色值。
    @TaskLocal static var previewPalette: Palette?
    static var palette: Palette {
        get { previewPalette ?? displayPalette }
        set { displayPalette = newValue }
    }
    /// 设置里的「主文字颜色」，只在深色配色下生效；浅色配色用它自己的深色文字。
    nonisolated(unsafe) static var customText = Color(hex: 0xF5F5F7)

    static var bg: Color { palette.bg }
    static var text: Color { palette.isLight ? palette.text : customText }
    static var text2: Color { palette.text2 }
    static var text3: Color { palette.text3 }
    /// 音乐页铺了封面色，次要文字用半透明的主文字色，灰色压在彩色上会发脏。
    static var textOnCover: Color { text.opacity(palette.isLight ? 0.62 : 0.68) }
    static var warn: Color { palette.warn }
    /// 消费比上周少时的绿色（浅色底用深一档）。
    static var good: Color { palette.isLight ? Color(hex: 0x12A877) : Color(hex: 0x1FCF94) }
    static var panelTop: Color { palette.panelTop }
    static var panelBottom: Color { palette.panelBottom }
    static let like = Color(hex: 0xFF375F)

    /// 轨道、描边、半透明底用的墨色；opacity 按深色主题写，浅色主题自动减淡。
    /// 提示里「点了就能修好」的黄按钮和按钮上的字，四套主题同一种。
    static let noticeFill = Color(hex: 0xFFC04D), onNotice = Color(hex: 0x1A1206)
    static func ink(_ opacity: Double) -> Color { palette.ink.opacity(opacity * palette.inkScale) }
    static func shadow(_ opacity: Double) -> Color { Color.black.opacity(opacity * palette.shadow) }
    /// 彩色大数字：深色主题上浅下深的渐变；浅色主题用实色，免得浅的那头看不清。
    static func numberColors(_ c1: Color, _ c2: Color) -> [Color] { palette.isLight ? [c1, c1] : [c2, c1] }
    /// 封面取色压成深色（白色播放键上的图标用），太浅的颜色也能看清。
    static func deep(_ c: Color) -> Color {
        guard let n = NSColor(c).usingColorSpace(.sRGB) else { return Color(hex: 0x111114) }
        return Color(nsColor: n.blended(withFraction: 0.55, of: .black) ?? n)
    }
    /// 圆底上的图标用黑还是白。
    static func readable(on c: Color) -> Color {
        guard let n = NSColor(c).usingColorSpace(.sRGB) else { return Color(hex: 0x111114) }
        let lum = 0.2126 * n.redComponent + 0.7152 * n.greenComponent + 0.0722 * n.blueComponent
        return lum > 0.6 ? Color(hex: 0x111114) : .white
    }
    static func unitColor(_ c1: Color, _ c2: Color) -> Color { (palette.isLight ? c1 : c2).opacity(0.8) }
    /// 封面取出来的颜色在浅色背景上可能太浅（进度条、波形图标），浅色主题下按亮度压暗。
    static func onBackground(_ c: Color) -> Color {
        guard palette.isLight, let n = NSColor(c).usingColorSpace(.sRGB) else { return c }
        let lum = 0.2126 * n.redComponent + 0.7152 * n.greenComponent + 0.0722 * n.blueComponent
        guard lum > 0.55 else { return c }
        return Color(nsColor: n.blended(withFraction: min(0.4, lum - 0.55), of: .black) ?? n)
    }

    /// 封面色做点缀（律动条、歌词和专辑左边的竖线）：背景本身就铺着封面色，点缀要和它拉开。
    /// 浅色底上压暗、提饱和；深色底上提亮。沙色、米色这类淡封面也不会和背景糊成一片。
    static func accent(_ c: Color) -> Color {
        guard let n = NSColor(c).usingColorSpace(.sRGB) else { return c }
        var h: CGFloat = 0, s: CGFloat = 0, b: CGFloat = 0, a: CGFloat = 0
        n.getHue(&h, saturation: &s, brightness: &b, alpha: &a)
        if s < 0.08 { return palette.isLight ? Color(white: 0.35) : Color(white: 0.85) }   // 黑白封面：用中性灰
        return palette.isLight
            ? Color(hue: h, saturation: max(s, 0.55), brightness: min(b, 0.62))
            : Color(hue: h, saturation: min(max(s, 0.45), 0.85), brightness: max(b, 0.88))
    }

    enum Board {
        static let inset: CGFloat = 24
        static let compactInset: CGFloat = 16
        static let spacing: CGFloat = 12
        static let gridTint = Color(hex: 0x64A8EC)
        static let subtleGrid = gridTint.opacity(0.36)
        static let balance: CGFloat = 84
        static let coverShade = 0.14
    }

    /// 2304×528 带鱼屏的字号（2026-12-07 定稿）。最小 24，大数字 64 起。
    enum Size {
        static let min: CGFloat = 24        // 全界面最小字号
        static let meta: CGFloat = 24
        static let clock: CGFloat = 40       // 音乐页歌名上方的时间
        static let clockDate: CGFloat = 26
        static let railClock: CGFloat = 46   // 额度、消费页左栏底部的时间
        static let pageTitle: CGFloat = 46
        static let railLabel: CGFloat = 26   // 左栏小标题（今天、本周比上周）
        static let railValue: CGFloat = 44   // 左栏大数字（今天）
        static let railValue2: CGFloat = 34  // 左栏次要数字（本周比上周、今天）
        static let trackTitle: CGFloat = 72
        static let trackArtist: CGFloat = 36
        static let album: CGFloat = 26
        static let lyricCurrent: CGFloat = 70
        static let lyricOther: CGFloat = 44
        static let lyricTranslation: CGFloat = 32
        static let idleClock: CGFloat = 220
        static let idleDate: CGFloat = 46
        static let idleWeekday: CGFloat = 36
        static let provider: CGFloat = 32
        static let planBadge: CGFloat = 24     // 来源名旁边的订阅档位小牌
        static let name: CGFloat = 28          // 额度图例、消费图例里的项目名
        static let bigNumber: CGFloat = 64
        static let balanceNumber: CGFloat = 44   // 额度图例里的余额（Credits、重置次数）：不抢圆环
        static let quotaHero: CGFloat = 76     // 一张卡片只有一项时，圆环中间的数字
        static let unit: CGFloat = 28
        static let costTotal: CGFloat = 80       // 消费「总环」中间的周期总额（不带 $）
        static let costHeroTotal: CGFloat = 124  // 消费「排行」「趋势」左边的周期总额（$ 半号）
        static let costStat: CGFloat = 44        // 「排行」左下的日均、最高；「趋势」左边每家的金额
        static let costRankNo: CGFloat = 64      // 「排行」每条的名次
        static let costRankName: CGFloat = 36    // 「排行」每条的来源名
        static let costRankAmount: CGFloat = 72  // 「排行」每条右边的金额
        static let costSourceName: CGFloat = 30  // 「趋势」左边每家的名字
        static let costDay: CGFloat = 28         // 「趋势」柱上每天的合计
        static let costDayToday: CGFloat = 36    // 「趋势」柱上今天的合计
        static let costRow: CGFloat = 26         // 消费模型明细一行、柱上每天的金额
        static let hit: CGFloat = 72           // 最小热区
    }
}

/// 额度各项的圆环颜色：Claude 暖色系，Codex 冷色系，Antigravity 紫色系。
enum QuotaColors {
    /// 来源本身的主色（档位小牌、左栏提示）：Claude 橙、Codex 蓝、Antigravity 紫。
    static func provider(_ name: String) -> (Color, Color) {
        switch name {
        case "Claude": return (Color(hex: 0xFF5A36), Color(hex: 0xFF9A6E))
        case "Antigravity": return colors(for: "antigravity.weekly")
        default:
            if let extra = ExtraProviderCatalog.all.first(where: { $0.name == name }), let color = extraColor(extra.id) { return color }
            return (Color(hex: 0x2F7BFF), Color(hex: 0x64D2FF))
        }
    }
    static func colors(for id: String) -> (Color, Color) {
        switch id {
        case "claude.fiveHour": return (Color(hex: 0xFF9500), Color(hex: 0xFFC862))
        case "claude.weekly": return (Color(hex: 0xFF5A36), Color(hex: 0xFF9A6E))
        case "codex.weekly": return (Color(hex: 0x2F7BFF), Color(hex: 0x64D2FF))
        case "codex.fiveHour": return (Color(hex: 0x1FCF94), Color(hex: 0x7CF2C8))
        case "codex.codeReview": return (Color(hex: 0x14B8C8), Color(hex: 0x7EE8F0))
        case "codex.credits": return (Color(hex: 0x5865F2), Color(hex: 0x9AA4FF))   // 靛蓝，与浅深底区分度高
        case "antigravity.weekly": return T.palette.isLight ? (Color(hex: 0x6A4BF0), Color(hex: 0xA08CFF)) : (Color(hex: 0x7B5CFF), Color(hex: 0xB7A3FF))
        case "antigravity.fiveHour": return T.palette.isLight ? (Color(hex: 0xB23AE0), Color(hex: 0xDD8CF7)) : (Color(hex: 0xC850F0), Color(hex: 0xF0A8FF))
        default:
            if id.hasPrefix("claude.") { return (Color(hex: 0xFF2D6F), Color(hex: 0xFF7AA2)) }
            if id.hasPrefix("antigravity.") { return (Color(hex: 0x8E6CFF), Color(hex: 0xC9B8FF)) }
            if let source = QuotaProvider(rawValue: QuotaSelection.provider(id)), let color = extraColor(source) { return color }
            return (Color(hex: 0x3AA0FF), Color(hex: 0x9AD4FF))
        }
    }

    private static func extraColor(_ provider: QuotaProvider) -> (Color, Color)? {
        let colors: (light: UInt32, dark: UInt32, tip: UInt32)
        switch provider {
        case .deepseek: colors = (0x3655D1, 0x5D7DF5, 0xA3B4FF)
        case .zai: colors = (0x8F34A8, 0xB653CF, 0xEF9BE9)
        case .moonshot: colors = (0x425B7F, 0x7F9AD0, 0xC9DAF5)
        case .kimi: colors = (0x185F9C, 0x53A9F3, 0x98DAFC)
        case .minimax: colors = (0xB73566, 0xF3608E, 0xFFABC2)
        case .alibaba: colors = (0xC65300, 0xF47B22, 0xFFBA66)
        case .doubao: colors = (0x0071B8, 0x3B9DE7, 0x69DFEB)
        case .mimo: colors = (0xB94C2B, 0xEB754C, 0xFFD391)
        case .sub2api: colors = (0x117364, 0x38AF98, 0x8FE8CB)
        case .siliconflow: colors = (0x5440B9, 0x8E72F2, 0xD1B7FF)
        case .openrouter: colors = (0x393651, 0xA093C0, 0xDBD0EE)
        case .chatbox: colors = (0x155D71, 0x50A8C1, 0x99DFEB)
        case .tripo: colors = (0x566925, 0x9BB64F, 0xD9ED97)
        case .zenmux: colors = (0x9B396A, 0xD573A9, 0xFBC1DF)
        case .stepfun: colors = (0x6437AE, 0xAA70F3, 0xE5BAFF)
        case .longcat: colors = (0x886200, 0xE2AF30, 0xF9DA80)
        case .qwencloud: colors = (0x4C3DBF, 0x7D68F1, 0xB4A2FF)
        case .traecn: colors = (0x13784B, 0x48B579, 0xAAED99)
        case .qoder: colors = (0x076C66, 0x32B6AF, 0x83EDDE)
        case .workbuddy: colors = (0x305A9B, 0x5F96ED, 0xA7CFFF)
        case .manus: colors = (0x765548, 0xCA927B, 0xF3C0A9)
        case .claude, .codex, .antigravity: return nil
        }
        return (Color(hex: T.palette.isLight ? colors.light : colors.dark), Color(hex: colors.tip))
    }
}

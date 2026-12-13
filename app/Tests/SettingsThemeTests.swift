import AppKit
import SwiftUI

func runSettingsThemeTests() {
    let themes: [Backdrop] = [.light, .butter, .pink, .night]
    for backdrop in themes {
        let theme = SettingsTheme(backdrop)
        let colors = [("text", theme.text), ("text2", theme.text2), ("text3", theme.text3), ("accentText", theme.accentText)]
        let surfaces = [("background", theme.background), ("panelTop", theme.panelTop),
                        ("panelBottom", theme.panelBottom), ("inset", theme.inset)]
        var worst = Double.infinity
        var worstDanger = Double.infinity
        for (surfaceName, surface) in surfaces {
            let background = RGB(surface)
            let danger = RGB(theme.danger)
            let dangerBase = danger.over(background, alpha: SettingsTheme.dangerOpacity)
            let dangerRatio = danger.contrast(with: dangerBase)
            worstDanger = min(worstDanger, dangerRatio)
            expectTrue(dangerRatio >= 4.6, "\(backdrop.rawValue) danger on \(surfaceName): \(dangerRatio) < 4.6")
            let control = RGB(theme.text).over(background, alpha: SettingsTheme.controlOpacity)
            let indicator = RGB(theme.text).over(control, alpha: SettingsTheme.indicatorOpacity)
            let selected = RGB(theme.accent).over(background, alpha: SettingsTheme.selectionOpacity)
            let selectedHover = RGB(theme.text).over(selected, alpha: SettingsTheme.hoverOpacity)
            for (name, color) in colors {
                for (layer, base) in [("bare", background), ("control", control), ("indicator", indicator),
                                      ("selected", selected), ("selected hover", selectedHover)] {
                    let ratio = RGB(color).contrast(with: base)
                    worst = min(worst, ratio)
                    expectTrue(ratio >= 4.5, "\(backdrop.rawValue) \(name) on \(surfaceName) (\(layer)): \(ratio) < 4.5")
                }
            }
        }
        // 额度顺序标签：序号数字压在实心圆上（自选／跟随两种底）。
        for muted in [false, true] {
            let ratio = RGB(theme.onPrimary).contrast(with: RGB(theme.orderFill(muted: muted)))
            expectTrue(ratio >= 4.5, "\(backdrop.rawValue) order number (muted \(muted)): \(ratio) < 4.5")
        }
        let active = T.palette
        let stage = StudioPreviewAppearance.palette(basedOn: backdrop.resolved(systemIsDark: false))
        var worstStage = Double.infinity
        T.$previewPalette.withValue(stage) {
            expectEqual(T.palette, stage, "preview uses the scoped palette")
            for ink in [T.text2, T.text3, T.warn] {
                for surface in [stage.bg, stage.panelTop, stage.panelBottom, stage.capsuleBottom] {
                    let ratio = RGB(ink).contrast(with: RGB(surface))
                    worstStage = min(worstStage, ratio)
                    expectTrue(ratio >= 4.5, "\(backdrop.rawValue) miniature text: \(ratio) < 4.5")
                }
            }
        }
        expectEqual(T.palette, active, "even nested previews leave the display palette unchanged")
        print("SettingsThemeTests \(backdrop.rawValue): minimum \(String(format: "%.2f", worst)):1 · danger \(String(format: "%.2f", worstDanger)):1 · miniature \(String(format: "%.2f", worstStage)):1")
    }
}

private struct RGB {
    let r, g, b: Double

    init(_ color: Color) {
        let rgb = NSColor(color).usingColorSpace(.sRGB)!
        r = rgb.redComponent; g = rgb.greenComponent; b = rgb.blueComponent
    }

    private init(r: Double, g: Double, b: Double) { self.r = r; self.g = g; self.b = b }

    func over(_ base: Self, alpha: Double) -> Self {
        let remaining = 1 - alpha
        return Self(r: r * alpha + base.r * remaining, g: g * alpha + base.g * remaining, b: b * alpha + base.b * remaining)
    }

    func contrast(with other: Self) -> Double {
        let first = luminance, second = other.luminance
        return (max(first, second) + 0.05) / (min(first, second) + 0.05)
    }

    private var luminance: Double {
        func linear(_ x: Double) -> Double { x <= 0.04045 ? x / 12.92 : pow((x + 0.055) / 1.055, 2.4) }
        return 0.2126 * linear(r) + 0.7152 * linear(g) + 0.0722 * linear(b)
    }
}

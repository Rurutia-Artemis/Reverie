import SwiftUI
import AppKit
import CoreText

/// 字体只用阿里妈妈方圆体（可变字体，可调粗细与圆角）；日文假名方圆体没有，单独用日文字体。
/// 这个设置值还会发给安卓副屏，所以保留成枚举。
enum FontScheme: String, CaseIterable, Identifiable {
    case alimama
    var id: String { rawValue }
    var title: String { L("阿里妈妈方圆体", "Alimama FangYuanTi") }
}

struct TypeSettings: Equatable {
    var scheme: FontScheme = .alimama
    var weightAdjust: Double = 0      // 方圆体整体粗细，-3…+3，每档 50
    var bevel: Double = 60            // 方圆体圆角，1…100
    var japanese: String = JapaneseFont.bundled
}

/// 渲染时读取的当前字体设置；SettingsStore 改动后同步到这里，并通过发布属性触发重绘。
var typeSettings = TypeSettings()

/// 内嵌的日文圆体（Rounded M+ 1c，和方圆体一样圆）：常规字用 Medium，粗字用 Bold。只注册给本进程。
enum JapaneseFont {
    static let bundled = "Rounded Mplus 1c"
    static let isAvailable: Bool = {
        var ok = false
        for name in ["MPLUSRounded1c-Medium.ttf", "MPLUSRounded1c-Bold.ttf"] {
            let paths = [Bundle.main.resourcePath.map { $0 + "/Fonts/" + name }, Config.projectDir + "/app/Resources/Fonts/" + name].compactMap { $0 }
            if let p = paths.first(where: { FileManager.default.fileExists(atPath: $0) }) {
                ok = CTFontManagerRegisterFontsForURL(URL(fileURLWithPath: p) as CFURL, .process, nil) || ok
            }
        }
        return ok
    }()
}

enum VariableFont {
    static let fileName = "AlimamaFangYuanTiVF-Thin.ttf"
    private static let wght: UInt32 = 0x7767_6874   // 'wght'
    private static let bevl: UInt32 = 0x4245_564C   // 'BEVL'
    private static var cache: [String: Font] = [:]
    private static var nsCache: [String: NSFont] = [:]

    static let baseDescriptor: CTFontDescriptor? = {
        let candidates = [
            Bundle.main.resourcePath.map { $0 + "/Fonts/" + fileName },
            Config.projectDir + "/app/Resources/Fonts/" + fileName,
        ].compactMap { $0 }
        for path in candidates where FileManager.default.fileExists(atPath: path) {
            let url = URL(fileURLWithPath: path) as CFURL
            if let ds = CTFontManagerCreateFontDescriptorsFromURL(url) as? [CTFontDescriptor], let d = ds.first { return d }
        }
        return nil
    }()

    static var isAvailable: Bool { baseDescriptor != nil }

    static func nsFont(size: CGFloat, weight: Double, bevel: Double) -> NSFont? {
        guard let base = baseDescriptor else { return nil }
        let w = min(700, max(200, weight)), b = min(100, max(1, bevel))
        let key = "\(size)-\(w)-\(b)"
        if let f = nsCache[key] { return f }
        var d = CTFontDescriptorCreateCopyWithVariation(base, NSNumber(value: wght), CGFloat(w))
        d = CTFontDescriptorCreateCopyWithVariation(d, NSNumber(value: bevl), CGFloat(b))
        let f = CTFontCreateWithFontDescriptor(d, size, nil) as NSFont
        nsCache[key] = f
        return f
    }

    static func font(size: CGFloat, weight: Double, bevel: Double) -> Font? {
        guard let nf = nsFont(size: size, weight: weight, bevel: bevel) else { return nil }
        let w = min(700, max(200, weight)), b = min(100, max(1, bevel))
        let key = "\(size)-\(w)-\(b)"
        if let f = cache[key] { return f }
        let f = Font(nf)
        cache[key] = f
        return f
    }
}

enum Script { case latin, cjk, kana }

private func scriptOf(_ ch: Character) -> Script {
    for v in ch.unicodeScalars.map(\.value) {
        if (0x3040...0x30FF).contains(v) || (0x31F0...0x31FF).contains(v) || (0xFF66...0xFF9D).contains(v) { return .kana }
        if (0x2E80...0x9FFF).contains(v) || (0xF900...0xFAFF).contains(v) || (0xFF00...0xFF65).contains(v) || (0x3000...0x303F).contains(v) { return .cjk }
    }
    return .latin
}

/// 按当前方案取某个脚本的字体。bold 对应界面里的粗字（标题、数字），否则是常规字。
func schemeFont(_ script: Script, size: CGFloat, bold: Bool, weight: Font.Weight? = nil) -> Font {
    let s = typeSettings
    if script == .kana {
        if s.japanese == JapaneseFont.bundled, JapaneseFont.isAvailable {
            return .custom(bold ? "RoundedMplus1c-Bold" : "RoundedMplus1c-Medium", size: size)
        }
        return .custom(s.japanese, size: size).weight(bold ? .bold : .regular)
    }
    var base: Double = bold ? 640 : 430
    if weight == .heavy || weight == .black { base = 700 }
    if let f = VariableFont.font(size: size, weight: base + s.weightAdjust * 50, bevel: s.bevel) { return f }
    return schemeFontFallback(script, size: size, bold: bold)
}

/// 只有字体文件丢了才会走到这里（构建脚本会把方圆体打进包）。
private func schemeFontFallback(_ script: Script, size: CGFloat, bold: Bool) -> Font {
    script == .cjk ? .custom(bold ? "STYuanti-SC-Bold" : "STYuanti-SC-Regular", size: size)
        : .system(size: size, weight: bold ? .bold : .semibold, design: .rounded)
}

/// 混排文字：中文、日文假名、拉丁与数字各用各的字体。
func tx(_ s: String, _ size: CGFloat, bold: Bool = true, weight: Font.Weight? = nil, cjkTracking: CGFloat = 0, latinTracking: CGFloat = 0) -> Text {
    var out = AttributedString()
    var run = ""
    var runScript: Script? = nil
    func flush() {
        guard !run.isEmpty, let sc = runScript else { return }
        var a = AttributedString(run)
        a.font = schemeFont(sc, size: size, bold: bold, weight: weight)
        a.tracking = sc == .latin ? latinTracking : cjkTracking
        out += a
        run = ""
    }
    for ch in s {
        let sc = scriptOf(ch)
        if runScript == nil { runScript = sc }
        if sc != runScript { flush(); runScript = sc }
        run.append(ch)
    }
    flush()
    return Text(out)
}

/// 纯数字与符号（百分比、时间）。
func num(_ s: String, _ size: CGFloat, weight: Font.Weight = .bold) -> Text {
    Text(s).font(schemeFont(.latin, size: size, bold: weight != .semibold && weight != .medium && weight != .regular, weight: weight).monospacedDigit())
}

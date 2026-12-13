import AppKit
import CoreImage

/// 音乐页背景里封面色的浓淡（设置 → 音乐）。淡 = 旧版的样子。
enum CoverTint: String, CaseIterable, Identifiable {
    case light, normal, strong
    var id: String { rawValue }
    var title: String {
        switch self { case .light: return L("淡", "Light"); case .normal: return L("适中", "Medium"); case .strong: return L("浓", "Rich") }
    }
    /// 模糊封面的饱和度。
    var saturation: Double {
        switch self { case .light: return 1.25; case .normal: return 1.55; case .strong: return 1.9 }
    }
    /// 遮罩里掺多少封面主色：浅色底上是「带颜色的白」，深色底上是「带颜色的黑」，深色封面也能透出色相。
    var tintMix: Double {
        switch self { case .light: return 0; case .normal: return 0.22; case .strong: return 0.38 }
    }
    nonisolated(unsafe) static var current = CoverTint.normal

    /// 盖在模糊封面上的遮罩有多厚：按封面亮度算，保证盖完以后文字仍看得清（浅色底上深字、深色底上白字）。
    /// 淡 沿用旧公式；标准、浓 按「盖完后的亮度」目标反推，封面越接近目标盖得越薄。
    func overlay(luminance lum: Double, lightTheme: Bool) -> Double {
        if lightTheme {
            if self == .light { return min(0.82, max(0.58, 0.9 - lum * 0.4)) }
            let (target, floor) = self == .normal ? (0.84, 0.42) : (0.76, 0.32)
            return min(0.85, max(floor, (target - lum) / max(0.01, 1 - lum)))
        } else {
            if self == .light { return min(0.62, max(0.22, 0.12 + lum * 0.7)) }
            let (target, floor) = self == .normal ? (0.30, 0.15) : (0.38, 0.08)
            return min(0.7, max(floor, 1 - target / max(0.01, lum)))
        }
    }
}

/// 音乐页背景：把封面缩小、重度模糊、稍微提饱和，铺满整页，封面的颜色就从封面往外延展开。
/// 在小图上模糊（96px）再放大显示：只算一次、结果固定，离屏出图也不会出块。
struct CoverBackdrop: Equatable {
    let image: NSImage
    let luminance: Double     // 平均亮度 0–1，决定盖多深的遮罩，保证文字看得清
    private static let ciContext = CIContext(options: [.workingColorSpace: CGColorSpace(name: CGColorSpace.sRGB)!])

    static func make(from cover: NSImage) -> CoverBackdrop? { make(from: cover, tint: CoverTint.current) }

    static func make(from cover: NSImage, tint: CoverTint) -> CoverBackdrop? {
        guard let ci = cover.cgImage(forProposedRect: nil, context: nil, hints: nil).map({ CIImage(cgImage: $0) })
                ?? cover.tiffRepresentation.flatMap({ CIImage(data: $0) }) else { return nil }
        let side: CGFloat = 96
        let scale = side / max(ci.extent.width, ci.extent.height)
        let small = ci.transformed(by: CGAffineTransform(scaleX: scale, y: scale))
        let blurred = small.clampedToExtent()
            .applyingGaussianBlur(sigma: 9)
            .applyingFilter("CIColorControls", parameters: [kCIInputSaturationKey: tint.saturation])
            .cropped(to: small.extent)
        guard let cg = ciContext.createCGImage(blurred, from: small.extent) else { return nil }

        // 平均亮度：CIAreaAverage 出 1×1 像素。
        var px = [UInt8](repeating: 0, count: 4)
        let avg = blurred.applyingFilter("CIAreaAverage", parameters: [kCIInputExtentKey: CIVector(cgRect: small.extent)])
        ciContext.render(avg, toBitmap: &px, rowBytes: 4, bounds: CGRect(x: 0, y: 0, width: 1, height: 1),
                         format: .RGBA8, colorSpace: CGColorSpace(name: CGColorSpace.sRGB))
        let lum = (0.2126 * Double(px[0]) + 0.7152 * Double(px[1]) + 0.0722 * Double(px[2])) / 255
        return CoverBackdrop(image: NSImage(cgImage: cg, size: NSSize(width: cg.width, height: cg.height)), luminance: lum)
    }

    static func == (a: CoverBackdrop, b: CoverBackdrop) -> Bool { a.image === b.image }
}

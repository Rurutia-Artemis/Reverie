// reverie:logic 纯逻辑，单元测试会编进来，不许依赖 SwiftUI / AppKit。
import Foundation

/// 额度页的卡片尺寸规则（2304×528 定稿）：卡宽按项数分配，圆环尺寸按环数。
enum QuotaLayout {
    /// 一项的卡片基准 520，两项以上 720，按比例铺满可用宽度；取整后把余数补给最后一张，总宽严格等于可用宽度。
    /// 卡片最多放大到基准的 1.6 倍（只剩一两张卡时不拉成空长条），铺不满时整排居中，见 `leadingInset`。
    static let maxStretch = 1.6
    static func widths(itemCounts: [Int], available: Double, gap: Double) -> [Double] {
        guard !itemCounts.isEmpty else { return [] }
        let basis = itemCounts.map { $0 <= 1 ? 520.0 : 720.0 }
        let room = available - gap * Double(itemCounts.count - 1)
        let total = basis.reduce(0, +)
        if total * maxStretch <= room { return basis.map { ($0 * maxStretch).rounded(.down) } }
        var out = basis.map { ($0 / total * room).rounded(.down) }
        out[out.count - 1] += room - out.reduce(0, +)
        return out
    }

    /// 整排卡片铺不满时左边留多少，让整排居中。
    static func leadingInset(widths: [Double], available: Double, gap: Double) -> Double {
        guard !widths.isEmpty else { return 0 }
        let used = widths.reduce(0, +) + gap * Double(widths.count - 1)
        return max(0, ((available - used) / 2).rounded(.down))
    }

    /// 同心环：两环以内外径 248；三环、四环外径放大一点、环变细，内圈仍留得出空。
    static func rings(count: Int) -> (outer: Double, line: Double, step: Double) {
        switch count {
        case ...1: return (262, 56, 0)     // 只有一圈（例如 Codex 每周 + 积分）：线更粗
        case 2: return (262, 34, 72)
        case 3: return (262, 26, 54)
        default: return (262, 20, 42)
        }
    }
}

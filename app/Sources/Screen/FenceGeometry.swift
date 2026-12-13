// reverie:logic 纯逻辑，单元测试会编进来，不许依赖 SwiftUI / AppKit。
import CoreGraphics

/// 鼠标锁的几何：光标要进副屏时把它挡在副屏边外。坐标都是 CoreGraphics 全局坐标（主屏左上角为原点，y 向下）。
enum FenceGeometry {
    /// 新位置落在副屏里就给出挡回去的位置，否则 nil（放行）。
    /// 优先贴着副屏四条边外侧、且落在别的屏上的点里离上一个位置最近的那个（光标能沿边滑动），都不行就退回上一个位置。
    static func redirect(_ p: CGPoint, fence: CGRect, last: CGPoint, onOtherScreen: (CGPoint) -> Bool) -> CGPoint? {
        guard fence.contains(p) else { return nil }
        let candidates = [
            CGPoint(x: fence.minX - 1, y: p.y),
            CGPoint(x: fence.maxX, y: p.y),
            CGPoint(x: p.x, y: fence.minY - 1),
            CGPoint(x: p.x, y: fence.maxY),
        ].filter { !fence.contains($0) && onOtherScreen($0) }
        func d2(_ a: CGPoint) -> CGFloat { (a.x - last.x) * (a.x - last.x) + (a.y - last.y) * (a.y - last.y) }
        return candidates.min { d2($0) < d2($1) } ?? last
    }
}

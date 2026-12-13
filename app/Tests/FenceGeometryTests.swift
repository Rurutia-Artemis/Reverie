import Foundation
import CoreGraphics

func runFenceGeometryTests() {
    // 本机实际布局：主屏 3008×1269 在左，带鱼副屏 2304×528 贴在右边、顶对齐。
    let main = CGRect(x: 0, y: 0, width: 3008, height: 1269)
    let fence = CGRect(x: 3008, y: 0, width: 2304, height: 528)
    let onMain: (CGPoint) -> Bool = { main.contains($0) }
    expectEqual(FenceGeometry.redirect(CGPoint(x: 2000, y: 300), fence: fence, last: CGPoint(x: 1990, y: 300), onOtherScreen: onMain), nil,
                "outside the fence passes")
    expectEqual(FenceGeometry.redirect(CGPoint(x: 3020, y: 300), fence: fence, last: CGPoint(x: 3000, y: 290), onOtherScreen: onMain),
                CGPoint(x: 3007, y: 300), "crossing the shared edge is held just left of it, keeping y (slides along the edge)")
    expectEqual(FenceGeometry.redirect(CGPoint(x: 3008, y: 0), fence: fence, last: CGPoint(x: 3007, y: 0), onOtherScreen: onMain),
                CGPoint(x: 3007, y: 0), "top-left corner")
    // 光标已在副屏里且四边外侧都不在别的屏上（例如副屏右下角深处）：退回上一个位置。
    let last = CGPoint(x: 2990, y: 500)
    expectEqual(FenceGeometry.redirect(CGPoint(x: 4000, y: 300), fence: fence, last: last, onOtherScreen: { _ in false }), last,
                "no neighbour screen: back to last point")
    print("FenceGeometryTests passed")
}

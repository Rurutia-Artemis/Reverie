import AppKit

/// 鼠标锁：开着时光标进不了副屏（翻页用快捷键）。用会话级事件监听改写鼠标移动，需要「辅助功能」授权。
final class CursorFence {
    private var tap: CFMachPort?
    private var source: CFRunLoopSource?
    private var fence: CGRect?
    private var last = CGPoint.zero

    var isActive: Bool { tap != nil }

    /// 目标屏换了或锁开关变了就调一次；displayID 为 nil 表示关锁。返回是否真的锁上了（没授权会失败）。
    @discardableResult
    func update(displayID: CGDirectDisplayID?) -> Bool {
        guard let displayID else { stop(); return false }
        fence = CGDisplayBounds(displayID)
        if tap == nil { start() }
        if let f = fence, tap != nil, f.contains(NSEvent.mouseLocationCG) { moveOut(of: f) }
        return tap != nil
    }

    private func start() {
        let types: [CGEventType] = [.mouseMoved, .leftMouseDragged, .rightMouseDragged, .otherMouseDragged]
        let mask = types.reduce(CGEventMask(0)) { $0 | (CGEventMask(1) << $1.rawValue) }
        let me = Unmanaged.passUnretained(self).toOpaque()
        guard let t = CGEvent.tapCreate(tap: .cgSessionEventTap, place: .headInsertEventTap, options: .defaultTap,
                                        eventsOfInterest: mask, callback: { _, type, event, ctx in
            guard let ctx else { return Unmanaged.passUnretained(event) }
            return Unmanaged<CursorFence>.fromOpaque(ctx).takeUnretainedValue().handle(type, event)
        }, userInfo: me) else { return }
        tap = t
        source = CFMachPortCreateRunLoopSource(nil, t, 0)
        CFRunLoopAddSource(CFRunLoopGetMain(), source, .commonModes)
        CGEvent.tapEnable(tap: t, enable: true)
        last = NSEvent.mouseLocationCG
    }

    private func stop() {
        if let t = tap { CGEvent.tapEnable(tap: t, enable: false) }
        if let s = source { CFRunLoopRemoveSource(CFRunLoopGetMain(), s, .commonModes) }
        tap = nil; source = nil; fence = nil
    }

    private func handle(_ type: CGEventType, _ event: CGEvent) -> Unmanaged<CGEvent>? {
        if type == .tapDisabledByTimeout || type == .tapDisabledByUserInput {
            if let t = tap { CGEvent.tapEnable(tap: t, enable: true) }
            return Unmanaged.passUnretained(event)
        }
        guard let f = fence else { return Unmanaged.passUnretained(event) }
        let p = event.location
        if let q = FenceGeometry.redirect(p, fence: f, last: last, onOtherScreen: Self.onOtherScreen(excluding: f)) {
            CGWarpMouseCursorPosition(q)
            CGAssociateMouseAndMouseCursorPosition(1)   // 挪完立刻恢复跟手，否则光标会顿一下
            event.location = q
            last = q
        } else {
            last = p
        }
        return Unmanaged.passUnretained(event)
    }

    /// 锁上那一刻光标已经在副屏里：挪到主屏中央。
    private func moveOut(of f: CGRect) {
        let main = CGDisplayBounds(CGMainDisplayID())
        let q = CGPoint(x: main.midX, y: main.midY)
        CGWarpMouseCursorPosition(q)
        CGAssociateMouseAndMouseCursorPosition(1)
        last = q
    }

    private static func onOtherScreen(excluding f: CGRect) -> (CGPoint) -> Bool {
        { p in
            var ids = [CGDirectDisplayID](repeating: 0, count: 8)
            var n: UInt32 = 0
            guard CGGetDisplaysWithPoint(p, 8, &ids, &n) == .success else { return false }
            return ids.prefix(Int(n)).contains { CGDisplayBounds($0) != f }
        }
    }
}

extension NSEvent {
    /// 当前光标位置换成 CoreGraphics 全局坐标（左上角原点）。
    static var mouseLocationCG: CGPoint { CGEvent(source: nil)?.location ?? .zero }
}

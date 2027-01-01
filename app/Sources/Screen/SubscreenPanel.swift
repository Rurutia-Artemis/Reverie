import SwiftUI
import AppKit

/// 副屏面板：无边框、非激活（点它不抢主屏焦点），屏蔽级盖住副屏的菜单栏。
final class SubscreenPanel: NSPanel {
    init() {
        super.init(contentRect: NSRect(origin: .zero, size: Stage.canvas),
                   styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        level = NSWindow.Level(rawValue: Int(CGShieldingWindowLevel()))
        collectionBehavior = [.canJoinAllSpaces, .stationary, .fullScreenAuxiliary, .ignoresCycle]
        hidesOnDeactivate = false
        becomesKeyOnlyIfNeeded = true
        isOpaque = true
        backgroundColor = .black
        isMovable = false
        hasShadow = false
        animationBehavior = .none
        isReleasedWhenClosed = false
        acceptsMouseMovedEvents = true
        isFloatingPanel = false
    }
    override var canBecomeKey: Bool { false }
    override var canBecomeMain: Bool { false }
}

/// 后台窗口的第一次点击默认只用来激活窗口；这里让它直接触发按钮。
final class FirstMouseHostingView<Content: View>: NSHostingView<Content> {
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
    required init(rootView: Content) { super.init(rootView: rootView) }
    @MainActor required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }
}

enum Displays {
    static func primaryID() -> CGDirectDisplayID { CGMainDisplayID() }

    static func id(of screen: NSScreen) -> CGDirectDisplayID {
        (screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber)?.uint32Value ?? 0
    }

    static func uuid(of id: CGDirectDisplayID) -> String {
        guard let u = CGDisplayCreateUUIDFromDisplayID(id)?.takeRetainedValue() else { return "" }
        return CFUUIDCreateString(nil, u) as String
    }

    static func all() -> [DisplayInfo] {
        NSScreen.screens.map { s in
            let id = id(of: s)
            return DisplayInfo(id: id, uuid: uuid(of: id), name: s.localizedName, frame: s.frame,
                               isPrimary: id == primaryID(), isBuiltin: CGDisplayIsBuiltin(id) != 0)
        }
    }

    /// 正在重复别的屏画面的屏（镜像组里跟着别人的那些）。它们不在 NSScreen 里，只能问 Core Graphics。
    static func mirrored() -> [String] {
        var count: UInt32 = 0
        guard CGGetOnlineDisplayList(0, nil, &count) == .success, count > 1 else { return [] }
        var ids = [CGDirectDisplayID](repeating: 0, count: Int(count))
        guard CGGetOnlineDisplayList(count, &ids, &count) == .success else { return [] }
        return ids.prefix(Int(count)).filter { CGDisplayMirrorsDisplay($0) != kCGNullDirectDisplay }.map(uuid(of:))
    }

    static func screen(for id: CGDirectDisplayID) -> NSScreen? { NSScreen.screens.first { self.id(of: $0) == id } }

    /// 主屏可见区域（CG 坐标）。
    static func primaryVisibleCG() -> CGRect? {
        guard let s = screen(for: primaryID()) else { return nil }
        return ScreenGeometry.appKitToCG(s.visibleFrame, primaryHeight: CGDisplayBounds(primaryID()).height)
    }
}

/// 右上角的栏显不显示，鼠标在画布哪里。
final class ChromeState: ObservableObject {
    @Published var visible = false
    let pointer = BarPointer()
}

/// 盖在面板上的悬停区，不接点击，只用跟踪区域收鼠标（非激活面板也收得到）。
/// 什么时候弹、什么时候收由 `BarPresence` 定：进到右上角就弹，离开 3 秒后收，中途回来就不收。
final class HoverZoneView: NSView {
    var onChange: (Bool) -> Void { get { presence.onChange } set { presence.onChange = newValue } }
    var onMove: (CGPoint?) -> Void = { _ in }
    private let presence = BarPresence()
    private var area: NSTrackingArea?

    override func hitTest(_ point: NSPoint) -> NSView? { nil }

    /// 画布在面板里的位置和缩放（画布按比例居中）。
    private var fit: (look: CornerBarLook, scale: CGFloat, origin: CGPoint) {
        let canvas = BoardCanvas(screen: bounds.size).size
        let s = min(bounds.width / canvas.width, bounds.height / canvas.height)
        return (CornerBarLook(canvas: canvas), s, CGPoint(x: (bounds.width - canvas.width * s) / 2, y: (bounds.height - canvas.height * s) / 2))
    }

    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        if let area { removeTrackingArea(area) }
        area = nil
        guard bounds.width > 0, bounds.height > 0 else { return }
        // 跟踪区取「不收」那一大块，里面再分哪里算弹出。视图坐标原点在左下。
        let (look, s, o) = fit, k = look.keep.union(look.reveal)
        let rect = NSRect(x: o.x + k.minX * s, y: o.y + (look.canvas.height - k.maxY) * s, width: k.width * s, height: k.height * s)
        let a = NSTrackingArea(rect: rect, options: [.mouseEnteredAndExited, .mouseMoved, .activeAlways], owner: self)
        addTrackingArea(a)
        area = a
    }

    override func mouseEntered(with event: NSEvent) { move(event) }
    override func mouseMoved(with event: NSEvent) { move(event) }
    override func mouseExited(with event: NSEvent) { presence.pointer(nil, look: fit.look); onMove(nil) }

    private func move(_ event: NSEvent) {
        let (look, s, o) = fit, p = convert(event.locationInWindow, from: nil)
        let at = CGPoint(x: (p.x - o.x) / s, y: look.canvas.height - (p.y - o.y) / s)
        presence.pointer(at, look: look)
        onMove(presence.visible ? at : nil)
    }
}

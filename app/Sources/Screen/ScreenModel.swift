// reverie:logic 纯逻辑，单元测试会编进来，不许依赖 SwiftUI / AppKit。
import Foundation
import CoreGraphics

/// 一块显示器的描述（AppKit 坐标）。由 AppKit 层从 NSScreen 生成，逻辑层只看这些字段。
struct DisplayInfo: Equatable {
    let id: UInt32
    let uuid: String
    let name: String
    let frame: CGRect
    let isPrimary: Bool      // CGMainDisplayID 那块（菜单栏所在、全局坐标原点）
    let isBuiltin: Bool

    init(id: UInt32, uuid: String, name: String, frame: CGRect, isPrimary: Bool, isBuiltin: Bool = false) {
        self.id = id
        self.uuid = uuid
        self.name = name
        self.frame = frame
        self.isPrimary = isPrimary
        self.isBuiltin = isBuiltin
    }
}

enum TargetResolver {
    /// 解析顺序：记住的 UUID → 名字 → （只在还没记住任何屏时）最小的那块外接非主屏（跳过笔记本内置屏）→ 无。绝不退到主屏。
    /// 记住了某块屏之后它不在就隐藏，不会跑到别的屏上去。
    static func resolve(displays: [DisplayInfo], preferredUUID: String?, preferredName: String) -> DisplayInfo? {
        if let uuid = preferredUUID, !uuid.isEmpty, let hit = displays.first(where: { $0.uuid == uuid && !$0.isPrimary }) {
            return hit
        }
        if !preferredName.isEmpty,
           let byName = displays.filter({ $0.name == preferredName && !$0.isPrimary }).sorted(by: { $0.id < $1.id }).first {
            return byName
        }
        guard preferredUUID == nil || preferredUUID == "" else { return nil }
        return displays
            .filter { !$0.isPrimary && !$0.isBuiltin }
            .sorted { a, b in
                let sa = a.frame.width * a.frame.height, sb = b.frame.width * b.frame.height
                return sa == sb ? a.id < b.id : sa < sb
            }
            .first
    }
}

/// 带鱼屏改版的一次性换屏：只在记住的旧屏已经不在、且非主屏里恰好有一块正好 2304×528（这版画布）、系统名是「USB 横向副屏」的屏时换到它。
/// 记住的屏还在就不动；没有或有不止一块都不猜，交给原规则（隐藏）。别的尺寸、别的名字都不认。
enum UltrawideMigration {
    static let size = CGSize(width: 2304, height: 528)
    static let name = "USB 横向副屏"
    static func target(displays: [DisplayInfo], rememberedUUID: String?) -> DisplayInfo? {
        guard let uuid = rememberedUUID, !uuid.isEmpty, !displays.contains(where: { $0.uuid == uuid }) else { return nil }
        let bars = displays.filter { !$0.isPrimary && $0.frame.size == size && $0.name == name }
        return bars.count == 1 ? bars[0] : nil
    }
}

/// 副屏窗口的状态。副屏在就一直上屏，不因任何窗口或操作（显示桌面、挪不走的窗口）隐藏；只有副屏不在时隐藏。
enum WindowMode: Equatable {
    case takeover(frame: CGRect)
    case targetMissing

    /// 只补充缺屏提示，不把远程服务状态带入窗口状态机。
    func missingTargetStatus(remoteEnabled: Bool, remoteListening: Bool, remoteStatus: String) -> String? {
        guard self == .targetMissing else { return nil }
        if !remoteEnabled { return L("副屏未连接", "Second screen not connected") }
        return L("副屏未连接，安卓推送", "Second screen not connected; Android push ") + (remoteListening ? L("运行中", "running") : remoteStatus)
    }
}

enum WindowEvent: Equatable {
    case displaysChanged(target: DisplayInfo?)
    case stuckChanged(apps: [String])     // 空数组 = 副屏干净；有挪不走的窗口时只在菜单栏提示，Reverie 照样盖在上面
    case selfCheck(frameOK: Bool, visible: Bool)
    case repin
}

enum WindowAction: Equatable {
    case show(frame: CGRect)     // 设屏蔽级、设边界、前置
    case hide
    case status(String?)         // 菜单栏提示；nil 表示清掉
}

struct WindowStateMachine {
    private(set) var mode: WindowMode = .targetMissing
    private var target: DisplayInfo?
    private var stuck: [String] = []

    /// 重定位、自检、重新固定都只提交事件，由这里决定动作；只有接管状态会输出 show。
    mutating func handle(_ event: WindowEvent) -> [WindowAction] {
        switch event {
        case .displaysChanged(let t):
            target = t
            return settle(force: true)
        case .stuckChanged(let apps):
            let before = note
            stuck = apps
            if case .takeover = mode, note != before { return [.status(note)] }
            return []
        case .selfCheck(let frameOK, let visible):
            if case .takeover(let f) = mode, !(frameOK && visible) { return [.show(frame: f)] }
            return []
        case .repin:
            return settle(force: true)
        }
    }

    /// 菜单栏提示：副屏上有挪不走的窗口（被 Reverie 盖住了）。
    private var note: String? {
        stuck.isEmpty ? nil : L("副屏上有挪不走的窗口，被盖住了：", "Windows that can't be moved off the screen are covered: ") + stuck.joined(separator: L("、", ", "))
    }

    private mutating func settle(force: Bool) -> [WindowAction] {
        let next: WindowMode = target.map { .takeover(frame: $0.frame) } ?? .targetMissing
        guard force || next != mode else { return [] }
        let changed = next != mode
        mode = next
        switch next {
        case .targetMissing:
            return changed || force ? [.hide, .status(L("副屏未连接", "Second screen not connected"))] : []
        case .takeover(let f):
            return [.show(frame: f), .status(note)]
        }
    }
}

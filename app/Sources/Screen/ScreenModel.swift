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

extension TargetResolver {
    /// 可以推荐或改用的屏：最小的外接非主屏。笔记本内置屏不推荐，但用户能自己选。
    static func candidate(in displays: [DisplayInfo]) -> DisplayInfo? {
        resolve(displays: displays, preferredUUID: nil, preferredName: "")
    }
}

/// 副屏现在是什么情况。只说清楚、给出下一步，绝不自己换屏。
enum DisplayState: Equatable {
    case ready
    /// 新装，接着屏但用户还没点过「用这块屏」。
    case choose(DisplayInfo)
    /// 从没用过、现在也没有第二块屏。
    case none
    /// 系统把副屏设成了镜像。
    case mirrored
    /// 记住的屏没接上，也没有别的屏可用。
    case gone(name: String?)
    /// 记住的屏没接上，旁边接着另一块。
    case replaced(name: String?, by: DisplayInfo)

    /// `mirrored`：正在重复别的屏画面的那些屏的 UUID（它们不在 `displays` 里）。
    static func of(displays: [DisplayInfo], mirrored: [String], hasTarget: Bool, rememberedUUID: String?, rememberedName: String?) -> Self {
        if hasTarget { return .ready }
        let remembered = rememberedUUID.flatMap { $0.isEmpty ? nil : $0 }
        if let remembered, mirrored.contains(remembered) { return .mirrored }
        if let other = TargetResolver.candidate(in: displays) {
            return remembered == nil ? .choose(other) : .replaced(name: rememberedName, by: other)
        }
        if !mirrored.isEmpty { return .mirrored }
        return remembered == nil ? .none : .gone(name: rememberedName)
    }

    /// 没记下名字的老安装，只能这么叫。
    private static func label(_ name: String?) -> String { name.flatMap { $0.isEmpty ? nil : $0 } ?? L("原来那块屏", "Your usual screen") }

    /// 发生了什么，一句话。
    var title: String? {
        switch self {
        case .ready: nil
        case .choose: Copy.s1_t
        case .none: Copy.s1n_t
        case .mirrored: Copy.s1m_t
        case .gone: Copy.d1_t
        case .replaced(let name, _): Copy.d2_t(Self.label(name))
        }
    }
    /// 为什么，一句话。
    var reason: String? {
        switch self {
        case .ready: nil
        case .choose(let screen): screen.name
        case .none: Copy.s1n_s
        case .mirrored: Copy.s1m_s
        case .gone(let name): Copy.d1_w(Self.label(name))
        case .replaced(_, let other): Copy.d2_w(other.name)
        }
    }
    /// 点了就能用上的那块屏。
    var offer: DisplayInfo? {
        switch self {
        case .choose(let screen), .replaced(_, let screen): screen
        default: nil
        }
    }
    /// 那一个按钮上的字；正常时没有。
    var action: String? {
        switch self {
        case .ready: nil
        case .choose: Copy.s1_go
        case .replaced(_, let other): Copy.d2_b(other.name)
        case .none, .mirrored, .gone: Copy.d1_b
        }
    }
}

/// 刚打开时要不要出窗口：没走完的引导先出；没接上屏时出设置，免得什么都看不到。
/// 开机自动启动和内存偏高后的自动重启不打扰。
enum LaunchWindow: Equatable {
    case guide, settings, none
    static func decide(needsGuide: Bool, hasTarget: Bool, quiet: Bool) -> Self {
        if quiet { return .none }
        return needsGuide ? .guide : hasTarget ? .none : .settings
    }
    /// 已经在运行时又打开一次。
    static func reopened(needsGuide: Bool) -> Self { needsGuide ? .guide : .settings }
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
        if !remoteEnabled { return Copy.d1_t }
        return Copy.d1_t + L("，安卓推送", "; Android push ") + (remoteListening ? L("运行中", "running") : remoteStatus)
    }
}

enum WindowEvent: Equatable {
    case displaysChanged(target: DisplayInfo?)
    /// 空数组 = 副屏干净；有窗口被盖住时只在菜单栏提示，Reverie 照样盖在上面。managed：开了自动挪窗口（还是没挪走）。
    case stuckChanged(apps: [String], managed: Bool = true)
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
    private var managed = true

    /// 重定位、自检、重新固定都只提交事件，由这里决定动作；只有接管状态会输出 show。
    mutating func handle(_ event: WindowEvent) -> [WindowAction] {
        switch event {
        case .displaysChanged(let t):
            target = t
            return settle(force: true)
        case .stuckChanged(let apps, let on):
            let before = note
            stuck = apps
            managed = on
            if case .takeover = mode, note != before { return [.status(note)] }
            return []
        case .selfCheck(let frameOK, let visible):
            if case .takeover(let f) = mode, !(frameOK && visible) { return [.show(frame: f)] }
            return []
        case .repin:
            return settle(force: true)
        }
    }

    /// 菜单栏提示：副屏上有被 Reverie 盖住的窗口；开着自动挪窗口还在的，是挪不走的。
    private var note: String? {
        if stuck.isEmpty { return nil }
        return !managed ? Copy.a1_t(stuck.joined(separator: L("、", ", "))) : L("副屏上有挪不走的窗口，被盖住了：", "Windows that can't be moved off the screen are covered: ") + stuck.joined(separator: L("、", ", "))
    }

    private mutating func settle(force: Bool) -> [WindowAction] {
        let next: WindowMode = target.map { .takeover(frame: $0.frame) } ?? .targetMissing
        guard force || next != mode else { return [] }
        let changed = next != mode
        mode = next
        switch next {
        case .targetMissing:
            return changed || force ? [.hide, .status(Copy.d1_t)] : []
        case .takeover(let f):
            return [.show(frame: f), .status(note)]
        }
    }
}

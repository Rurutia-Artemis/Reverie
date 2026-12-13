// reverie:logic
import Foundation

/// 内存看门狗：每分钟量一次自己占的内存（和「活动监视器」的「内存」一列同一个数）。
/// 正常 80–150 MB，全量重扫消费记录时最高约 270 MB。
/// - 超过 `warnMB`：写 ~/Library/Logs/Reverie/memory.log，菜单栏提示。
/// - 超过 `restartMB`：写日志后以非零码退出，launchd（KeepAlive: SuccessfulExit=false）几秒内重新拉起；
///   消费缓存在磁盘上，重启不会触发全量重扫。宁可重启一次，也不让它把整台机器的内存吃光。
enum MemoryWatch {
    static let warnMB = 600
    static let restartMB = 1536
    static let restartExitCode: Int32 = 75

    enum Verdict: Equatable { case ok, high, restart }

    static func verdict(mb: Int) -> Verdict {
        mb >= restartMB ? .restart : mb >= warnMB ? .high : .ok
    }

    /// 当前进程占用（phys_footprint，MB）；读不到时 nil。
    static func footprintMB() -> Int? {
        var info = task_vm_info_data_t()
        var count = mach_msg_type_number_t(MemoryLayout<task_vm_info_data_t>.size / MemoryLayout<integer_t>.size)
        let kr = withUnsafeMutablePointer(to: &info) {
            $0.withMemoryRebound(to: integer_t.self, capacity: Int(count)) { task_info(mach_task_self_, task_flavor_t(TASK_VM_INFO), $0, &count) }
        }
        guard kr == KERN_SUCCESS else { return nil }
        return Int(info.phys_footprint / 1_048_576)
    }

    static let logPath = ReverieLog.file("memory").path

    /// 追加一行；写不进去（磁盘满、没权限）只返回 false，绝不抛异常打断收尾和重启。
    @discardableResult
    static func log(_ e: String, to path: String = logPath) -> Bool {
        do {
            try ReverieLog.append(e, to: URL(fileURLWithPath: path))
            return true
        } catch {
            return false
        }
    }

    /// 由 launchd 拉起时（com.local.reverie）退出码非零会被自动重启；手动打开的要自己重新打开。
    static func managedByLaunchd(_ env: [String: String]) -> Bool {
        env["XPC_SERVICE_NAME"] == "com.local.reverie"
    }
}

import AppKit
import CoreGraphics
import Foundation

func fail(_ message: String) -> Never {
    fputs("\(message)\n", stderr)
    exit(1)
}
// Keep these predicates side-effect free so locked/missing-display paths can be tested
// without changing displays, launchd, or the user's defaults.
func usesHeadlessCheck(targetPresent: Bool, locked: Bool, asleep: Bool, onConsole: Bool) -> Bool {
    !targetPresent || locked || asleep || !onConsole
}
func healthFailure(pids: Set<Int32>, launchdPID: Int32?,
                   remoteEnabled: Bool, listeningPIDs: Set<Int32>) -> String? {
    guard !pids.isEmpty else { return "Reverie process is not running" }
    guard let pid = launchdPID, pids.contains(pid) else { return "Reverie is not managed by launchd with a live PID" }
    if remoteEnabled && !listeningPIDs.contains(pid) { return "launchd Reverie PID is not listening on TCP 47800...47809" }
    return nil
}
func command(_ path: String, _ args: [String]) -> (Int32, String) {
    let process = Process(), pipe = Pipe()
    process.executableURL = URL(fileURLWithPath: path); process.arguments = args
    process.standardOutput = pipe; process.standardError = FileHandle.nullDevice
    do { try process.run() } catch { return (-1, "") }
    let data = pipe.fileHandleForReading.readDataToEndOfFile()
    process.waitUntilExit()
    return (process.terminationStatus, String(decoding: data, as: UTF8.self))
}
func checkService(remoteEnabled: Bool) {
    var failure = "Reverie process is not running"
    // Listener startup and launchd bootstrap are asynchronous.
    for attempt in 0..<30 {
        let (_, processes) = command("/usr/bin/pgrep", ["-u", String(getuid()), "-x", "Reverie"])
        let pids = Set(processes.split(separator: "\n").compactMap { Int32($0) })
        let (status, job) = command("/bin/launchctl", ["print", "gui/\(getuid())/com.local.reverie"])
        let managedPID = status == 0 ? job.split(separator: "\n").compactMap { line -> Int32? in
            let parts = line.split(whereSeparator: { $0.isWhitespace })
            return parts.count == 3 && parts[0] == "pid" && parts[1] == "=" ? Int32(parts[2]) : nil
        }.first : nil
        var listening = Set<Int32>()
        if remoteEnabled {
            for pid in pids {
                let (s, _) = command("/usr/sbin/lsof", ["-a", "-p", String(pid), "-iTCP:47800-47809", "-sTCP:LISTEN", "-Fn"])
                if s == 0 { listening.insert(pid) }
            }
        }
        if let problem = healthFailure(pids: pids, launchdPID: managedPID,
                                       remoteEnabled: remoteEnabled, listeningPIDs: listening) {
            failure = problem
        } else {
            print("PASS: process running; launchd=managed; Android push=\(remoteEnabled ? "listening" : "disabled")")
            return
        }
        if attempt < 29 { Thread.sleep(forTimeInterval: 0.2) }
    }
    fail(failure)
}
func selfTest() {
    var count = 0
    func check(_ condition: Bool, _ label: String) {
        guard condition else { fail("FAIL: \(label)") }; count += 1
    }
    check(usesHeadlessCheck(targetPresent: false, locked: false, asleep: false, onConsole: true), "missing display")
    check(usesHeadlessCheck(targetPresent: true, locked: true, asleep: false, onConsole: true), "locked")
    check(usesHeadlessCheck(targetPresent: true, locked: false, asleep: true, onConsole: true), "display asleep")
    check(usesHeadlessCheck(targetPresent: true, locked: false, asleep: false, onConsole: false), "switched session")
    check(!usesHeadlessCheck(targetPresent: true, locked: false, asleep: false, onConsole: true), "awake connected target still checks windows")
    check(healthFailure(pids: [], launchdPID: nil, remoteEnabled: false, listeningPIDs: []) != nil, "dead process")
    check(healthFailure(pids: [42], launchdPID: nil, remoteEnabled: false, listeningPIDs: []) != nil, "unmanaged process")
    check(healthFailure(pids: [42], launchdPID: 99, remoteEnabled: false, listeningPIDs: []) != nil, "wrong launchd PID")
    check(healthFailure(pids: [42], launchdPID: 42, remoteEnabled: false, listeningPIDs: []) == nil, "disabled push needs no port")
    check(healthFailure(pids: [42], launchdPID: 42, remoteEnabled: true, listeningPIDs: []) != nil, "enabled push needs port")
    check(healthFailure(pids: [42, 99], launchdPID: 42, remoteEnabled: true, listeningPIDs: [99]) != nil, "another process's listener cannot satisfy check")
    check(healthFailure(pids: [42], launchdPID: 42, remoteEnabled: true, listeningPIDs: [42]) == nil, "managed push healthy")
    print("PASS: \(count) window/service health cases")
}

func array(_ r: CGRect) -> [Double] {
    [Double(r.minX), Double(r.minY), Double(r.width), Double(r.height)]
}
func overlaps(_ r: CGRect, _ target: CGRect, threshold: CGFloat = 8) -> Bool {
    let i = r.intersection(target)
    return !i.isNull && i.width > threshold && i.height > threshold
}
func displayID(_ screen: NSScreen) -> CGDirectDisplayID? {
    (screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber)?.uint32Value
}
// Same candidates as WindowEvictor; standalone so `swift scripts/check-window.swift` works.
let systemOwners: Set<String> = [
    "Dock", "Window Server", "WindowServer", "Control Center", "ControlCenter",
    "Notification Center", "NotificationCenter", "SystemUIServer", "loginwindow",
    "screencaptureui", "Screenshot", "ScreenSaverEngine"
]
let systemBundleIDs: Set<String> = [
    "com.apple.dock", "com.apple.WindowManager", "com.apple.controlcenter", "com.apple.notificationcenterui",
    "com.apple.systemuiserver", "com.apple.loginwindow", "com.apple.screencaptureui", "com.apple.ScreenSaver.Engine",
    "com.apple.Spotlight", "com.apple.TextInputMenuAgent", "com.apple.TextInputSwitcher", "com.apple.wallpaper.agent"
]
let arguments = Array(CommandLine.arguments.dropFirst())
let supported = ["--assert-covers-target", "--assert-healthy", "--assert-no-reverie-on-main", "--assert-target-clean", "--self-test"]
let mode = arguments.first
guard arguments.count <= 1, mode.map({ supported.contains($0) }) ?? true else {
    fail("Usage: swift scripts/check-window.swift [\(supported.joined(separator: " | "))]")
}
if mode == "--self-test" { selfTest(); exit(0) }
func uuid(_ id: CGDirectDisplayID) -> String? {
    guard let u = CGDisplayCreateUUIDFromDisplayID(id)?.takeRetainedValue() else { return nil }
    return CFUUIDCreateString(nil, u) as String
}
// Match TargetResolver exactly: UUID -> configured name -> smallest only before a UUID was saved.
let defaults = UserDefaults(suiteName: "com.local.reverie")
let savedUUID = defaults?.string(forKey: "targetDisplayUUID")
let preferredName = ProcessInfo.processInfo.environment["REVERIE_TARGET_NAME"] ?? ""
// NSScreen can abort when there is no WindowServer session at all.
let session = CGSessionCopyCurrentDictionary() as? [String: Any]
let screens = session == nil ? [] : NSScreen.screens
let externals = screens.compactMap { s -> (id: CGDirectDisplayID, bounds: CGRect, name: String)? in
    guard let id = displayID(s), id != CGMainDisplayID() else { return nil }
    return (id, CGDisplayBounds(id), s.localizedName)
}
let byUUID = externals.first { savedUUID != nil && uuid($0.id) == savedUUID }
let byName = externals.filter { !preferredName.isEmpty && $0.name == preferredName }.min { $0.id < $1.id }
let smallest = (savedUUID?.isEmpty ?? true) ? externals.filter { CGDisplayIsBuiltin($0.id) == 0 }.min {
    let a = $0.bounds.width * $0.bounds.height, b = $1.bounds.width * $1.bounds.height
    return a == b ? $0.id < $1.id : a < b
} : nil
// 与 App 里 UltrawideMigration 同一条规则：老安装记住的旧屏不在、且恰好一块 2304×528、名叫「USB 横向副屏」的非主屏时，App 会换到它，检查也按它来。
let migrationDone = defaults?.object(forKey: "ultrawideMigrationDone") != nil
let bars = externals.filter { $0.bounds.width == 2304 && $0.bounds.height == 528 && $0.name == "USB 横向副屏" }
let migrated = (byUUID == nil && !migrationDone && !(savedUUID?.isEmpty ?? true) && bars.count == 1) ? bars.first : nil
let targetDisplay = byUUID ?? migrated ?? byName ?? smallest
let target = targetDisplay?.bounds
let locked = session?["CGSSessionScreenIsLocked"] as? Bool ?? false
let onConsole = session?[kCGSessionOnConsoleKey as String] as? Bool ?? false
let asleep = targetDisplay.map { CGDisplayIsAsleep($0.id) != 0 } ?? false
let headless = usesHeadlessCheck(targetPresent: target != nil, locked: locked, asleep: asleep, onConsole: onConsole)
if mode == "--assert-healthy" || (mode == "--assert-covers-target" && headless) {
    if headless {
        print("副屏未连接，按无副屏模式检查（目标缺失 / 锁屏 / 显示器睡眠 / 会话不可见）")
    }
    checkService(remoteEnabled: defaults?.bool(forKey: "remoteEnabled") ?? false)
    if headless { exit(0) }
}
let mainBounds = CGDisplayBounds(CGMainDisplayID())
guard let info = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements],
                                          kCGNullWindowID) as? [[String: Any]] else {
    fail("CGWindowListCopyWindowInfo failed; cannot determine window state")
}
struct Window {
    let app: String
    let pid: pid_t
    let bounds: CGRect
    let layer: Int
    let alpha: Double
    let onScreen: Bool
}
let windows: [Window] = info.compactMap { item in
    guard let app = item[kCGWindowOwnerName as String] as? String,
          let pid = (item[kCGWindowOwnerPID as String] as? NSNumber)?.int32Value,
          let raw = item[kCGWindowBounds as String] as? NSDictionary,
          let bounds = CGRect(dictionaryRepresentation: raw),
          let layer = item[kCGWindowLayer as String] as? Int,
          let alpha = item[kCGWindowAlpha as String] as? Double else { return nil }
    return Window(app: app, pid: pid, bounds: bounds, layer: layer, alpha: alpha,
                  onScreen: item[kCGWindowIsOnscreen as String] as? Bool ?? false)
}
let reverie = windows.filter { $0.app == "Reverie" }
// The probe has its own PID; exclude the actual Reverie owners as well as this probe.
let reveriePIDs = Set(reverie.map(\.pid))
let foreign = windows.filter { window in
    guard let target else { return false }
    return window.pid != getpid() && !reveriePIDs.contains(window.pid)
        && !systemOwners.contains(window.app) && (0...24).contains(window.layer)
        && !systemBundleIDs.contains(NSRunningApplication(processIdentifier: window.pid)?.bundleIdentifier ?? "")
        && window.alpha > 0 && overlaps(window.bounds, target)
}
switch mode {
case "--assert-covers-target", "--assert-healthy":
    guard let target else { fail("target display not connected") }
    guard reverie.contains(where: { window in
        zip(array(window.bounds), array(target)).allSatisfy { abs($0 - $1) <= 1 }
    }) else { fail("No on-screen Reverie window covers the target display within 1 point") }
case "--assert-no-reverie-on-main":
    guard !reverie.contains(where: { overlaps($0.bounds, mainBounds, threshold: 0) }) else {
        fail("An on-screen Reverie window intersects the CGMainDisplayID display")
    }
case "--assert-target-clean":
    guard target != nil else { fail("target display not connected; cleanliness cannot be checked") }
    guard foreign.isEmpty else {
        fail("Foreign windows remain on the target display: \(foreign.map(\.app).joined(separator: ", "))")
    }
default:
    let object: [String: Any] = [
        "target": target.map { array($0) as Any } ?? NSNull(),
        "reverie": reverie.map { ["bounds": array($0.bounds), "layer": $0.layer, "onScreen": $0.onScreen] as [String: Any] },
        "foreignOnTarget": foreign.map { ["app": $0.app, "layer": $0.layer, "bounds": array($0.bounds)] as [String: Any] },
        "frontmostApp": NSWorkspace.shared.frontmostApplication?.localizedName ?? ""
    ]
    let data = try JSONSerialization.data(withJSONObject: object, options: [.sortedKeys])
    print(String(decoding: data, as: UTF8.self))
}

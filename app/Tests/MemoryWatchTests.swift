import Foundation

/// 看门狗分档：正常与全量重扫（约 270 MB）都不报，600 起提示，1.5 GB 起重启；当前进程读得到占用。
func runMemoryWatchTests() {
    expectEqual(MemoryWatch.verdict(mb: 90), .ok, "90 MB ok")
    expectEqual(MemoryWatch.verdict(mb: 400), .ok, "full rescan peak ok")
    expectEqual(MemoryWatch.verdict(mb: 599), .ok, "599 ok")
    expectEqual(MemoryWatch.verdict(mb: 600), .high, "600 high")
    expectEqual(MemoryWatch.verdict(mb: 1535), .high, "1535 high")
    expectEqual(MemoryWatch.verdict(mb: 1536), .restart, "1536 restart")
    expectEqual(MemoryWatch.verdict(mb: 12_000), .restart, "12 GB restart")
    let mb = MemoryWatch.footprintMB() ?? 0
    expectTrue(mb > 0, "footprintMB readable")
    print("MemoryWatchTests passed (self \(mb)MB)")
}

/// 日志写不进去只返回 false、不崩；能写时追加。launchd 判断按 XPC_SERVICE_NAME。
func runMemoryWatchLogTests() {
    let dir = NSTemporaryDirectory() + "reverie-memwatch-\(getpid())"
    try? FileManager.default.removeItem(atPath: dir)
    let path = dir + "/memory.log"
    expectTrue(MemoryWatch.log("a", to: path), "first write creates file")
    expectTrue(MemoryWatch.log("b", to: path), "second write appends")
    let text = (try? String(contentsOfFile: path, encoding: .utf8)) ?? ""
    expectEqual(text.split(separator: "\n").count, 2, "two lines")
    try? FileManager.default.setAttributes([.posixPermissions: 0o400], ofItemAtPath: path)
    expectFalse(MemoryWatch.log("c", to: path), "read-only file returns false")
    try? FileManager.default.setAttributes([.posixPermissions: 0o500], ofItemAtPath: dir)
    expectFalse(MemoryWatch.log("d", to: dir + "/new.log"), "unwritable dir returns false")
    try? FileManager.default.setAttributes([.posixPermissions: 0o700], ofItemAtPath: dir)
    try? FileManager.default.removeItem(atPath: dir)
    expectTrue(MemoryWatch.managedByLaunchd(["XPC_SERVICE_NAME": "com.local.reverie"]), "launchd")
    expectFalse(MemoryWatch.managedByLaunchd(["XPC_SERVICE_NAME": "application.com.local.reverie.123"]), "opened by hand")
    expectFalse(MemoryWatch.managedByLaunchd([:]), "no env")
    try! testLogRotation()
    print("MemoryWatchLogTests passed")
}

private func testLogRotation() throws {
    let fm = FileManager.default
    let folder = fm.temporaryDirectory.appendingPathComponent("reverie-rotation-\(UUID())")
    defer { try? fm.removeItem(at: folder) }
    let file = folder.appendingPathComponent("memory.log")
    let archive = file.appendingPathExtension("old")
    let full = Data(repeating: 0x61, count: ReverieLog.maxBytes)
    let line = Data("recent\n".utf8)
    try ReverieLog.append(full, to: file)
    expectFalse(fm.fileExists(atPath: archive.path), "exactly 2 MiB does not rotate yet")
    try ReverieLog.append(line, to: file)
    expectEqual(try Data(contentsOf: file), line, "append after rotation writes only to the new log")
    expectEqual(try Data(contentsOf: archive), full, "rotation keeps the previous log")

    // 额度模块自行写入；App 在刷新完成后检查并轮转。
    let overfull = full + line
    try overfull.write(to: file)
    try ReverieLog.rotateIfNeeded(at: file)
    expectFalse(fm.fileExists(atPath: file.path), "post-write rotation removes the oversize active log")
    expectEqual(try Data(contentsOf: archive), overfull, "next rotation replaces the old archive")
}

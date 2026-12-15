import Foundation
import AppKit
import Darwin

enum AntigravityTierResult: Equatable {
    case tier(String), none, unknown

    func applying(to items: [QuotaItem]) -> QuotaFetchResult {
        switch self {
        case .tier(let raw): return .items(items, plan: QuotaParse.antigravityPlan(raw))
        case .none: return .itemsWithoutPlan(items)
        case .unknown: return .items(items, plan: nil)
        }
    }
}

/// 直接问本机命令行要额度，不经过 CodexBar。Claude 倍数单独读取，只提取档位后缀。
/// - Claude：起一个 `claude -p`，只收发控制消息 initialize / get_usage（和 /usage 同一份数据），不提问、不耗额度。
/// - Codex：起 `codex app-server`，走 JSON-RPC initialize / account/rateLimits/read。
/// 都是同步调用，放在后台队列里跑。
enum UsageProbe {
    private struct TierEntry<Value> {
        let value: Value
        let expires: Date
    }

    private static let tierLock = NSLock()
    nonisolated(unsafe) private static var claudeTierCache: TierEntry<String?>?
    nonisolated(unsafe) private static var agyTier: TierEntry<AntigravityTierResult>?
    nonisolated(unsafe) private static var tierGeneration = 0

    static func invalidateTierCaches() {
        tierLock.withLock {
            claudeTierCache = nil
            agyTier = nil
            tierGeneration &+= 1
        }
    }

    static func claude(timeout: TimeInterval = 20) -> QuotaFetchResult {
        guard let exe = Executables.find("claude") else { return .problem(.cliMissing) }
        var env = Executables.environment(for: exe)
        env["DISABLE_AUTOUPDATER"] = "1"
        let args = ["-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose",
                    "--strict-mcp-config", "--no-session-persistence",
                    "--settings", #"{"remoteControlAtStartup":false}"#]
        guard let s = try? LineJSONSession(executable: exe, arguments: args, environment: env, cwd: Executables.probeDirectory()) else {
            return .problem(.failed(L("claude 启动失败", "Failed to start claude")))
        }
        defer { s.finish() }
        let deadline = Date().addingTimeInterval(timeout)

        func control(_ id: String, _ request: [String: Any]) -> [String: Any]? {
            s.send(["type": "control_request", "request_id": id, "request": request])
            let reply = s.next(until: deadline) {
                $0["type"] as? String == "control_response"
                    && ($0["response"] as? [String: Any])?["request_id"] as? String == id
            }
            return reply?["response"] as? [String: Any]
        }

        guard let ini = control("reverie-init", ["subtype": "initialize"]) else {
            return .problem(.failed(L("claude 没有响应", "claude did not respond")))
        }
        guard ini["subtype"] as? String == "success" else {
            return .problem(.failed("initialize: \(ini["error"] ?? L("失败", "failed"))"))
        }
        guard let r = control("reverie-usage", ["subtype": "get_usage", "skip_behaviors": true]) else {
            return .problem(.failed(L("get_usage 没有响应", "get_usage did not respond")))
        }
        guard r["subtype"] as? String == "success", let body = r["response"] as? [String: Any] else {
            return .problem(.failed("get_usage: \(r["error"] ?? L("失败", "failed"))"))
        }
        return applyingClaudeTier(QuotaParse.claude(body), fetch: claudeTier)
    }

    static func applyingClaudeTier(_ usage: QuotaFetchResult, fetch: () -> String?) -> QuotaFetchResult {
        guard case .items(let items, "Max") = usage, let tier = fetch() else { return usage }
        return .items(items, plan: "Max " + tier)
    }

    static func parseClaudeTier(_ data: Data) -> String? {
        autoreleasepool {
            let obj = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any]
            let oauth = obj?["claudeAiOauth"] as? [String: Any]
            return QuotaParse.tierSuffix(oauth?["rateLimitTier"] as? String)
        }
    }

    static func claudeTier() -> String? {
        let (cached, generation) = tierLock.withLock { (claudeTierCache, tierGeneration) }
        if let cached, Date() < cached.expires { return cached.value }
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/usr/bin/security")
        process.arguments = ["find-generic-password", "-s", "Claude Code-credentials", "-w"]
        process.environment = ["HOME": NSHomeDirectory(), "PATH": "/usr/bin:/bin"]
        process.standardInput = FileHandle.nullDevice
        process.standardError = FileHandle.nullDevice
        // 输出只用于提取倍数，进程输出和其他字段既不缓存也不记日志。
        let tier: String? = autoreleasepool {
            guard let output = try? BoundedProcess.read(process, timeout: 4, maxBytes: 1 << 20),
                  output.status == 0 else { return nil }
            return parseClaudeTier(output.data)
        }
        tierLock.withLock {
            guard generation == tierGeneration else { return }
            claudeTierCache = TierEntry(value: tier, expires: Date().addingTimeInterval(tier == nil ? 120 : 6 * 3600))
        }
        return tier
    }

    static func codex(timeout: TimeInterval = 15) -> QuotaFetchResult {
        guard let exe = Executables.find("codex") else { return .problem(.cliMissing) }
        let args = ["-s", "read-only", "-a", "never", "app-server"]
        guard let s = try? LineJSONSession(executable: exe, arguments: args, environment: Executables.environment(for: exe),
                                           cwd: Executables.probeDirectory()) else {
            return .problem(.failed(L("codex 启动失败", "Failed to start codex")))
        }
        defer { s.finish() }
        let deadline = Date().addingTimeInterval(timeout)

        func rpc(_ id: Int, _ method: String, _ params: [String: Any]? = nil) -> [String: Any]? {
            var msg: [String: Any] = ["id": id, "method": method]
            if let params { msg["params"] = params }
            s.send(msg)
            return s.next(until: deadline) { ($0["id"] as? NSNumber)?.intValue == id }
        }

        guard let ini = rpc(1, "initialize", ["clientInfo": ["name": "reverie", "version": "1.0"]]) else {
            return .problem(.failed(L("codex 没有响应", "codex did not respond")))
        }
        if let e = ini["error"] { return .problem(.failed("initialize: \(e)")) }
        s.send(["method": "initialized"])
        guard let m = rpc(2, "account/rateLimits/read") else {
            return .problem(.failed(L("rateLimits 没有响应", "rateLimits did not respond")))
        }
        if let e = m["error"] as? [String: Any] {
            let text = (e["message"] as? String) ?? "\(e)"
            let lower = text.lowercased()
            if ["login", "log in", "sign in", "auth", "unauthorized"].contains(where: lower.contains) { return .problem(.notLoggedIn) }
            return .problem(.failed(text))
        }
        guard let result = m["result"] as? [String: Any] else {
            return .problem(.failed(L("rateLimits 返回为空", "rateLimits returned empty")))
        }
        return QuotaParse.codex(result)
    }
}

extension UsageProbe {
    /// Antigravity：`agy usage --json` 一次性打印额度后退出，不提问、不耗额度。
    static func antigravity(timeout: TimeInterval = 20) -> QuotaFetchResult {
        guard let exe = Executables.find("agy") else { return .problem(.cliMissing) }
        let p = Process()
        p.executableURL = exe
        p.arguments = ["usage", "--json"]
        p.environment = Executables.environment(for: exe)
        p.currentDirectoryURL = Executables.probeDirectory()
        let out = Pipe()
        p.standardOutput = out
        p.standardError = FileHandle.nullDevice
        p.standardInput = FileHandle.nullDevice
        // 和登录 shell 一样不用 readDataToEndOfFile：agy 可能拉起后台守护进程一直占着管道。
        let got = NSLock()
        var data = Data()
        out.fileHandleForReading.readabilityHandler = { h in let d = h.availableData; got.lock(); data.append(d); got.unlock() }
        let done = DispatchSemaphore(value: 0)
        p.terminationHandler = { _ in done.signal() }
        guard (try? p.run()) != nil else {
            out.fileHandleForReading.readabilityHandler = nil
            return .problem(.failed(L("agy 启动失败", "Failed to start agy")))
        }
        if done.wait(timeout: .now() + timeout) == .timedOut {
            p.terminate()
            out.fileHandleForReading.readabilityHandler = nil
            return .problem(.failed(L("agy usage 超时", "agy usage timed out")))
        }
        Thread.sleep(forTimeInterval: 0.1)
        out.fileHandleForReading.readabilityHandler = nil
        got.lock(); let bytes = data; got.unlock()
        // 输出可能夹着别的行，取最后一个能解析成 JSON 对象的行。
        let lines = String(decoding: bytes, as: UTF8.self).split(separator: "\n").reversed()
        for line in lines {
            if let obj = (try? JSONSerialization.jsonObject(with: Data(line.utf8))) as? [String: Any] {
                let r = QuotaParse.antigravity(obj)
                // 没登录时 agy 也会回一个非 SUCCESS 状态；退出码非零且没有额度项按未登录处理。
                if case .problem = r, p.terminationStatus != 0 { return .problem(.notLoggedIn) }
                return r
            }
        }
        return .problem(p.terminationStatus != 0 ? .notLoggedIn : .failed(L("agy usage 没有输出 JSON", "agy usage returned no JSON")))
    }

    static func antigravityTier(timeout: TimeInterval = 8) -> AntigravityTierResult {
        let (cached, generation) = tierLock.withLock { (agyTier, tierGeneration) }
        if let cached, Date() < cached.expires { return cached.value }
        guard let exe = Executables.find("agy") else { return .unknown }
        let tier = probeAntigravityTier(exe, under: Executables.probeDirectory(), timeout: timeout)
        tierLock.withLock {
            // 手动刷新可能在探测过程中清空缓存；旧探测不能覆盖它。
            guard generation == tierGeneration else { return }
            agyTier = TierEntry(value: tier, expires: Date().addingTimeInterval(tier == .unknown ? 120 : 1800))
        }
        return tier
    }

    private static let statusLineLimit = 256 * 1024

    static func parseAntigravityStatusLine(_ data: Data) -> (planTier: String?, authenticating: Bool, quotaLoadedIdle: Bool) {
        guard data.count <= statusLineLimit,
              let body = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] else {
            return (nil, false, false)
        }
        let raw = (body["plan_tier"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines)
        let state = body["agent_state"] as? String
        let quotaLoaded = body["quota"].map { !($0 is NSNull) } ?? false
        return (raw == "" ? nil : raw, state == "authenticating", state == "idle" && quotaLoaded)
    }

    static func probeAntigravityTier(_ exe: URL, under parent: URL, timeout: TimeInterval) -> AntigravityTierResult {
        let dir = parent.appendingPathComponent("agy-tier-\(UUID().uuidString)", isDirectory: true)
        let fm = FileManager.default
        guard (try? fm.createDirectory(at: dir, withIntermediateDirectories: false, attributes: [.posixPermissions: 0o700])) != nil
        else { return .unknown }
        defer { try? fm.removeItem(at: dir) }
        let output = dir.appendingPathComponent("sl.json")
        var env = Executables.environment(for: exe)
        env["TERM"] = "xterm-256color"
        env["AGY_CLI_OSC94"] = "off"
        env["REVERIE_AGY_SL_TMP"] = dir.appendingPathComponent("sl.tmp").path
        env["REVERIE_AGY_SL_OUT"] = output.path
        let command = #"/bin/cat > "$REVERIE_AGY_SL_TMP" && /bin/mv "$REVERIE_AGY_SL_TMP" "$REVERIE_AGY_SL_OUT""#
        guard let settings = try? JSONSerialization.data(withJSONObject: ["statusLine": ["type": "command", "command": command]])
        else { return .unknown }

        var master: Int32 = -1, slave: Int32 = -1
        var window = winsize(ws_row: 24, ws_col: 100, ws_xpixel: 0, ws_ypixel: 0)
        guard Darwin.openpty(&master, &slave, nil, nil, &window) == 0 else { return .unknown }
        var pid: pid_t?
        defer {
            if slave >= 0 { Darwin.close(slave) }
            if pid != nil { writeTerminal([0x04, 0x04], to: master) }
            Darwin.close(master)
            if let pid { reapAntigravitySession(pid) }
        }
        guard fcntl(master, F_SETFD, FD_CLOEXEC) != -1, fcntl(master, F_SETFL, O_NONBLOCK) != -1,
              fcntl(slave, F_SETFD, FD_CLOEXEC) != -1,
              let child = spawnAntigravity(exe, settings: String(decoding: settings, as: UTF8.self),
                                          cwd: dir, environment: env, tty: slave) else { return .unknown }
        pid = child
        Darwin.close(slave)
        slave = -1

        func status() -> (planTier: String?, authenticating: Bool, quotaLoadedIdle: Bool) {
            autoreleasepool {
                guard let file = try? FileHandle(forReadingFrom: output) else { return (nil, false, false) }
                defer { try? file.close() }
                return parseAntigravityStatusLine(file.readData(ofLength: statusLineLimit + 1))
            }
        }
        let deadline = DispatchTime.now() + timeout
        let cursorQuery = Data([0x1B, 0x5B, 0x36, 0x6E])
        let cursorReply = Array("\u{1B}[1;1R".utf8)
        var tail = Data(), buffer = [UInt8](repeating: 0, count: 4096)
        var idleSince: DispatchTime?
        while DispatchTime.now() < deadline {
            // 每轮有限量地排空输出；只留跨读取边界的光标查询字节，不输出日志。
            for _ in 0..<16 {
                let length = buffer.withUnsafeMutableBytes { Darwin.read(master, $0.baseAddress, $0.count) }
                guard length > 0 else { break }
                tail.append(contentsOf: buffer.prefix(length))
                if tail.range(of: cursorQuery) != nil { writeTerminal(cursorReply, to: master) }
                tail = Data(tail.suffix(cursorQuery.count - 1))
            }
            let state = status()
            if let plan = state.planTier { return .tier(plan) }
            if state.authenticating { return .unknown }
            if state.quotaLoadedIdle {
                idleSince = idleSince ?? DispatchTime.now()
            } else {
                idleSince = nil
            }
            if antigravityExited(child) { break }
            Thread.sleep(forTimeInterval: 0.1)
        }
        let final = status()
        if let plan = final.planTier { return .tier(plan) }
        if timeout >= 3, final.quotaLoadedIdle, let idleSince, DispatchTime.now() >= idleSince + 2.5 { return .none }
        return .unknown
    }

    private static func spawnAntigravity(_ exe: URL, settings: String, cwd: URL,
                                         environment: [String: String], tty: Int32) -> pid_t? {
        var actions: posix_spawn_file_actions_t?
        var attributes: posix_spawnattr_t?
        guard posix_spawn_file_actions_init(&actions) == 0 else { return nil }
        defer { posix_spawn_file_actions_destroy(&actions) }
        guard posix_spawnattr_init(&attributes) == 0 else { return nil }
        defer { posix_spawnattr_destroy(&attributes) }
        let flags = Int16(POSIX_SPAWN_SETSID | POSIX_SPAWN_CLOEXEC_DEFAULT)
        guard posix_spawnattr_setflags(&attributes, flags) == 0 else { return nil }
        for fd in [STDIN_FILENO, STDOUT_FILENO, STDERR_FILENO] {
            guard posix_spawn_file_actions_adddup2(&actions, tty, fd) == 0 else { return nil }
        }
        // 运行期优先解析 macOS 26 的 posix_spawn_file_actions_addchdir，低版本回退 _np，
        // 既避免 macOS 14/15 SDK 编译期缺符号，也消除 macOS 26 SDK 弃用警告。
        typealias AddChdirFn = @convention(c) (UnsafeMutablePointer<posix_spawn_file_actions_t?>?, UnsafePointer<CChar>?) -> Int32
        let rtldDefault = UnsafeMutableRawPointer(bitPattern: -2)
        guard let sym = dlsym(rtldDefault, "posix_spawn_file_actions_addchdir")
                ?? dlsym(rtldDefault, "posix_spawn_file_actions_addchdir_np") else { return nil }
        let addChdir = unsafeBitCast(sym, to: AddChdirFn.self)
        let changeDir = cwd.path.withCString { addChdir(&actions, $0) }
        guard changeDir == 0 else { return nil }
        var args = [exe.path, "--settings", settings].map { strdup($0) }
        var env = environment.map { strdup("\($0.key)=\($0.value)") }
        defer {
            for pointer in args { free(pointer) }
            for pointer in env { free(pointer) }
        }
        guard args.allSatisfy({ $0 != nil }), env.allSatisfy({ $0 != nil }) else { return nil }
        args.append(nil)
        env.append(nil)
        var pid: pid_t = 0
        return posix_spawn(&pid, exe.path, &actions, &attributes, &args, &env) == 0 ? pid : nil
    }

    private static func antigravityExited(_ pid: pid_t) -> Bool {
        // 观察但不回收首进程；直到给整组发完信号，它的编号都不能被其他进程复用。
        var status = siginfo_t()
        return waitid(P_PID, id_t(pid), &status, WEXITED | WNOHANG | WNOWAIT) == 0 && status.si_pid == pid
    }

    private static func reapAntigravitySession(_ pid: pid_t) {
        guard pid > 1, pid != getpgrp() else { return }
        kill(-pid, SIGHUP)
        kill(-pid, SIGTERM)
        let grace = DispatchTime.now() + 0.8
        while !antigravityExited(pid), DispatchTime.now() < grace {
            Thread.sleep(forTimeInterval: 0.02)
        }
        // 首进程可能已退出，但还有没响应信号的后代，仍然清理整组。
        kill(-pid, SIGKILL)
        var status: Int32 = 0
        while waitpid(pid, &status, 0) == -1, errno == EINTR {}
    }

    private static func writeTerminal(_ bytes: [UInt8], to fd: Int32) {
        _ = bytes.withUnsafeBytes { Darwin.write(fd, $0.baseAddress, $0.count) }
    }
}

/// 找命令行：常见安装目录先找，找不到再问一次登录 shell。launchd 起的进程 PATH 只有系统目录。
enum Executables {
    private static let lock = NSLock()
    nonisolated(unsafe) private static var cache: [String: URL] = [:]
    nonisolated(unsafe) private static var shellPATH: String?? = nil

    static func find(_ name: String) -> URL? {
        lock.lock(); defer { lock.unlock() }
        if let hit = cache[name], FileManager.default.isExecutableFile(atPath: hit.path) { return hit }
        let home = NSHomeDirectory()
        let common = [home + "/.local/bin", "/opt/homebrew/bin", "/usr/local/bin", home + "/.npm-global/bin",
                      home + "/.bun/bin", home + "/.volta/bin"]
        for dirs in [common, nil] {
            for dir in dirs ?? (loginShellPATH()?.split(separator: ":").map(String.init) ?? [])
            where FileManager.default.isExecutableFile(atPath: dir + "/" + name) {
                let url = URL(fileURLWithPath: dir + "/" + name)
                cache[name] = url
                return url
            }
        }
        return nil
    }

    /// 仅透传网络代理白名单变量，避免带入密钥或宿主进程其它敏感环境变量。
    static let allowedProxyEnvKeys = [
        "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY", "NO_PROXY",
        "http_proxy", "https_proxy", "all_proxy", "no_proxy",
    ]

    static func proxyEnvironment(from host: [String: String]) -> [String: String] {
        var out: [String: String] = [:]
        for key in allowedProxyEnvKeys {
            if let value = host[key], !value.isEmpty { out[key] = value }
        }
        return out
    }

    /// 子进程的环境：只给必要的几项与网络代理变量，不把 Reverie 自己的敏感环境变量带过去。
    /// PATH 带上命令行所在目录（codex 是 node 脚本，要找得到同目录的 node）。
    static func environment(for exe: URL, hostEnv: [String: String] = ProcessInfo.processInfo.environment) -> [String: String] {
        let home = NSHomeDirectory()
        var path = [exe.deletingLastPathComponent().path, home + "/.local/bin", "/opt/homebrew/bin", "/usr/local/bin",
                    "/usr/bin", "/bin", "/usr/sbin", "/sbin"]
        lock.lock()
        if let extra = shellPATH ?? nil { path += extra.split(separator: ":").map(String.init) }
        lock.unlock()
        var seen = Set<String>()
        path = path.filter { seen.insert($0).inserted }
        var env = ["HOME": home, "USER": NSUserName(), "LOGNAME": NSUserName(), "SHELL": "/bin/zsh",
                   "LANG": "en_US.UTF-8", "TMPDIR": NSTemporaryDirectory(), "PATH": path.joined(separator: ":")]
        for (key, value) in proxyEnvironment(from: hostEnv) { env[key] = value }
        return env
    }

    static func probeDirectory() -> URL {
        let dir = URL(fileURLWithPath: NSHomeDirectory() + "/Library/Application Support/Reverie/probe", isDirectory: true)
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        return dir
    }

    /// 调用方已持锁。只问一次，结果缓存。
    private static func loginShellPATH() -> String? {
        if let cached = shellPATH { return cached }
        let p = Process()
        p.executableURL = URL(fileURLWithPath: "/bin/zsh")
        p.arguments = ["-lic", "print -r -- \"__PATH__$PATH\""]
        let out = Pipe()
        p.standardOutput = out
        p.standardError = FileHandle.nullDevice
        p.standardInput = FileHandle.nullDevice
        // 不用 readDataToEndOfFile：shell 配置里起的后台进程可能一直占着管道。
        let got = NSLock()
        var data = Data()
        out.fileHandleForReading.readabilityHandler = { h in let d = h.availableData; got.lock(); data.append(d); got.unlock() }
        let done = DispatchSemaphore(value: 0)
        p.terminationHandler = { _ in done.signal() }
        var result: String? = nil
        if (try? p.run()) != nil {
            if done.wait(timeout: .now() + 5) == .timedOut { p.terminate() }
            Thread.sleep(forTimeInterval: 0.1)
            out.fileHandleForReading.readabilityHandler = nil
            got.lock()
            let text = String(data: data, encoding: .utf8) ?? ""
            got.unlock()
            result = text.split(separator: "\n").last(where: { $0.hasPrefix("__PATH__") }).map { String($0.dropFirst(8)) }
        }
        shellPATH = .some(result)
        return result
    }
}

/// 一个按行收发 JSON 的子进程。stdout 每行一个 JSON 对象；stderr 丢掉。
final class LineJSONSession {
    private let process = Process()
    private let input = Pipe()
    private let output = Pipe()
    private let cond = NSCondition()
    private var buffer = Data()
    private var inbox: [[String: Any]] = []
    private var closed = false
    private let exited = DispatchSemaphore(value: 0)

    private static let ignoreSigpipe: Void = { signal(SIGPIPE, SIG_IGN) }()   // 子进程先退出时写 stdin 不能把 Reverie 带崩

    init(executable: URL, arguments: [String], environment: [String: String], cwd: URL) throws {
        _ = Self.ignoreSigpipe
        process.executableURL = executable
        process.arguments = arguments
        process.environment = environment
        process.currentDirectoryURL = cwd
        process.standardInput = input
        process.standardOutput = output
        process.standardError = FileHandle.nullDevice
        let exited = self.exited
        process.terminationHandler = { _ in exited.signal() }
        output.fileHandleForReading.readabilityHandler = { [weak self] h in self?.consume(h.availableData) }
        try process.run()
    }

    private func consume(_ data: Data) {
        cond.lock()
        defer { cond.broadcast(); cond.unlock() }
        if data.isEmpty {
            closed = true
            output.fileHandleForReading.readabilityHandler = nil
            return
        }
        buffer.append(data)
        while let nl = buffer.firstIndex(of: 0x0A) {
            let line = buffer[buffer.startIndex..<nl]
            buffer.removeSubrange(buffer.startIndex...nl)
            if let obj = (try? JSONSerialization.jsonObject(with: line)) as? [String: Any] { inbox.append(obj) }
        }
        if buffer.count > 4 << 20 { buffer.removeAll(); closed = true }   // 一行超过 4MB 不正常，放弃
        if inbox.count > 500 { inbox.removeFirst(inbox.count - 500) }
    }

    func send(_ message: [String: Any]) {
        guard var data = try? JSONSerialization.data(withJSONObject: message) else { return }
        data.append(0x0A)
        try? input.fileHandleForWriting.write(contentsOf: data)
    }

    /// 等第一条满足条件的消息，等到截止时间或子进程关掉 stdout 就返回 nil。
    func next(until deadline: Date, where match: ([String: Any]) -> Bool) -> [String: Any]? {
        cond.lock()
        defer { cond.unlock() }
        while true {
            if let i = inbox.firstIndex(where: match) { return inbox.remove(at: i) }
            if closed { return nil }
            if !cond.wait(until: deadline) { return nil }
        }
    }

    /// 关 stdin 让它自己退出；2 秒不退发 SIGTERM，再 1 秒不退 SIGKILL。
    func finish() {
        try? input.fileHandleForWriting.close()
        guard process.isRunning else { return }
        if exited.wait(timeout: .now() + 2) == .success { return }
        process.terminate()
        if exited.wait(timeout: .now() + 1) == .success { return }
        kill(process.processIdentifier, SIGKILL)
    }
}

/// 在「终端」里打开命令行的登录（claude auth login / codex login）。
/// 写一个 .command 文件交给系统打开，不需要「自动化」授权；登录过程和浏览器授权都由命令行自己完成。
enum LoginLauncher {
    @discardableResult
    static func open(_ provider: QuotaProvider) -> Bool {
        let name = provider.cli
        guard let exe = Executables.find(name) else { return false }
        let title = provider.displayName
        let args = provider.loginArgs
        let script = """
        #!/bin/zsh -l
        export PATH="\(exe.deletingLastPathComponent().path):$PATH"
        clear
        echo "\(L("Reverie：登录 \(title) 命令行", "Reverie: sign in to the \(title) command line"))"
        echo
        "\(exe.path)" \(args)
        echo
        echo "\(L("完成后可以关掉这个窗口，Reverie 会在几分钟内自动刷新额度。", "When done you can close this window; Reverie will refresh within a few minutes."))"
        """
        let url = Executables.probeDirectory().appendingPathComponent("login-\(name).command")
        do {
            try script.write(to: url, atomically: true, encoding: .utf8)
            try FileManager.default.setAttributes([.posixPermissions: 0o755], ofItemAtPath: url.path)
        } catch { return false }
        return NSWorkspace.shared.open(url)
    }
}

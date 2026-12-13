import Foundation
import Network
import Combine
import Darwin

/// 所有状态只在主队列读写。没有 start 就没有 socket / Bonjour / 心跳。
final class RemoteServer: ObservableObject {
    @Published private(set) var port: UInt16?
    @Published private(set) var connectionCount = 0
    @Published private(set) var status = "未开启"
    @Published private(set) var addresses: [String] = []

    private final class Client {
        let id = UUID()
        let connection: NWConnection
        let address: String
        var digest: String?
        var lastResponse = ProcessInfo.processInfo.systemUptime
        var pendingBytes = 0
        var timeoutWork: DispatchWorkItem?
        init(_ connection: NWConnection, address: String) { self.connection = connection; self.address = address }
    }
    private let settings: SettingsStore
    private let macName = Host.current().localizedName ?? "Mac"
    private var listener: NWListener?
    private var clients: [UUID: Client] = [:]
    private var timer: DispatchSourceTimer?
    private var limiter = RemotePairingLimiter()
    private var running = false
    private var generation = UUID()
    private var cached: [String: Data] = [:]
    private var pending: [String: Data] = [:]
    private var flushWork: DispatchWorkItem?
    var snapshot: () -> [RemoteMessage] = { [] }
    var onCommand: (RemoteCommand) -> Void = { _ in }

    init(settings: SettingsStore) { self.settings = settings }

    func start() {
        guard !running else { return }
        running = true; generation = UUID()
        addresses = Self.localAddresses()
        cached = [:]
        listen(on: 47800, generation: generation)
        let t = DispatchSource.makeTimerSource(queue: .main)
        t.schedule(deadline: .now() + 15, repeating: 15)
        t.setEventHandler { [weak self] in self?.heartbeat() }
        t.resume(); timer = t
    }
    func stop() {
        running = false; generation = UUID()
        listener?.cancel(); listener = nil
        timer?.cancel(); timer = nil
        flushWork?.cancel(); flushWork = nil
        for c in clients.values { c.timeoutWork?.cancel(); c.connection.cancel() }
        clients = [:]; cached = [:]; pending = [:]
        port = nil; connectionCount = 0; status = "未开启"; addresses = []
    }
    private func listen(on candidate: UInt16, generation g: UUID) {
        guard running, generation == g else { return }
        status = "正在启动…"
        do {
            let ws = NWProtocolWebSocket.Options()
            ws.autoReplyPing = true
            ws.maximumMessageSize = 16 * 1024
            let params = NWParameters.tcp
            params.includePeerToPeer = false
            params.defaultProtocolStack.applicationProtocols.insert(ws, at: 0)
            let l = try NWListener(using: params, on: NWEndpoint.Port(rawValue: candidate)!)
            listener = l
            l.service = NWListener.Service(name: macName, type: "_reverie._tcp", txtRecord: NWTXTRecord(["port": String(candidate)]))
            l.newConnectionHandler = { [weak self] c in
                guard let self, self.running, self.generation == g else { c.cancel(); return }
                self.accept(c)
            }
            l.stateUpdateHandler = { [weak self, weak l] state in
                guard let self, let l, self.listener === l, self.generation == g else { return }
                switch state {
                case .ready:
                    self.port = candidate; self.status = "局域网服务已开启"
                    NSLog("Remote listening port=%d", candidate)
                case .failed(let e):
                    l.cancel(); self.listener = nil
                    if case .posix(.EADDRINUSE) = e, candidate < 47809 { self.listen(on: candidate + 1, generation: g) }
                    else { self.port = nil; self.status = "启动失败：\(e)"; NSLog("Remote listen failed: %@", String(describing: e)) }
                default: break
                }
            }
            l.start(queue: .main)
        } catch {
            if let e = error as? NWError, case .posix(.EADDRINUSE) = e, candidate < 47809 {
                listen(on: candidate + 1, generation: g)
            } else { status = "启动失败：\(error)" }
        }
    }
    private func accept(_ connection: NWConnection) {
        guard case .hostPort(let host, _) = connection.endpoint else { connection.cancel(); return }
        let address: String
        switch host {
        case .ipv4(let a): address = a.debugDescription
        case .ipv6(let a): address = a.debugDescription
        default: connection.cancel(); return
        }
        guard RemoteAuth.isPrivateAddress(address), clients.count < 32 else { connection.cancel(); return }
        let c = Client(connection, address: address)
        clients[c.id] = c
        scheduleTimeout(c)
        connection.stateUpdateHandler = { [weak self, weak c] state in
            guard let self, let c, self.clients[c.id] != nil else { return }
            switch state {
            case .ready:
                if self.limiter.blocked(address, now: Date().timeIntervalSince1970) { self.reject(c, "rateLimited") }
                else { self.receive(c) }
            case .failed, .cancelled: self.remove(c)
            default: break
            }
        }
        connection.start(queue: .main)
    }
    private func receive(_ c: Client) {
        c.connection.receiveMessage { [weak self, weak c] data, context, _, error in
            guard let self, let c, self.clients[c.id] != nil else { return }
            guard error == nil else { self.remove(c); return }
            let ws = context?.protocolMetadata(definition: NWProtocolWebSocket.definition) as? NWProtocolWebSocket.Metadata
            switch ws?.opcode {
            case .close: self.remove(c); return
            case .pong: self.responded(c)
            case .ping: break // autoReplyPing
            case .text:
                guard let data, data.count <= 16 * 1024, let msg = try? RemoteMessage.decode(data) else { self.reject(c, "invalidMessage"); return }
                self.handle(msg, client: c)
            default: self.reject(c, "invalidMessage"); return
            }
            if self.clients[c.id] != nil { self.receive(c) }
        }
    }
    private func handle(_ message: RemoteMessage, client c: Client) {
        if c.digest == nil {
            let now = Date().timeIntervalSince1970
            guard !limiter.blocked(c.address, now: now) else { reject(c, "rateLimited"); return }
            guard case .hello(let h) = message, RemoteAuth.validHello(h) else {
                if case .hello(let h) = message, h.code != nil { limiter.failed(c.address, now: now) }
                reject(c, "invalidHello"); return
            }
            var newToken: String?
            let digest: String
            if let code = h.code {
                guard RemoteAuth.equal(code, settings.remotePairingCode) else {
                    limiter.failed(c.address, now: now); reject(c, "invalidCode"); return
                }
                let token = RemoteAuth.token(); newToken = token
                digest = RemoteAuth.tokenSHA256(token)
                settings.remoteDevices.append(RemoteDevice(name: h.device, tokenSHA256: digest, pairedAt: now, lastSeen: now))
            } else if let token = h.token, let device = RemoteAuth.device(for: token, devices: settings.remoteDevices) {
                digest = device.tokenSHA256
            } else { reject(c, "invalidToken"); return }
            limiter.succeeded(c.address)
            c.digest = digest; responded(c)
            touch(c, now: now, force: true)
            updateCount()
            send(.welcome(RemoteWelcome(token: newToken, macName: macName)), to: c)
            // 每次成功连接重新取全量；新客户端不受全局去重影响。
            for msg in snapshot() { send(msg, to: c) }
            NSLog("Remote paired device=%@ clients=%d", h.device, connectionCount)
        } else {
            guard settings.remoteDevices.contains(where: { $0.tokenSHA256 == c.digest }) else { remove(c); return }
            guard case .cmd(let command) = message else { reject(c, "invalidMessage"); return }
            responded(c)
            onCommand(command)
        }
    }
    /// 同类消息在固定 100ms 窗口内只保留最后一份，未变内容不发。
    func publish(_ messages: [RemoteMessage]) {
        guard running else { return }
        for message in messages {
            guard let data = try? message.encoded() else { continue }
            pending[message.type] = data
        }
        guard flushWork == nil else { return }
        let w = DispatchWorkItem { [weak self] in
            guard let self, self.running else { return }
            self.flushWork = nil
            for type in ["appearance", "music", "lyrics", "artwork", "quota", "cost"] {
                guard let data = self.pending[type], self.cached[type] != data else { continue }
                self.cached[type] = data
                for c in self.clients.values where c.digest != nil { self.sendData(data, to: c) }
            }
            self.pending = [:]
        }
        flushWork = w; DispatchQueue.main.asyncAfter(deadline: .now() + 0.1, execute: w)
    }
    /// 撤销 token 同时断开现有会话。
    func devicesChanged() {
        let valid = Set(settings.remoteDevices.map(\.tokenSHA256))
        for c in Array(clients.values) {
            if let digest = c.digest, !valid.contains(digest) { remove(c) }
        }
    }
    private func send(_ message: RemoteMessage, to c: Client) {
        if let data = try? message.encoded() { sendData(data, to: c) }
    }
    private func sendData(_ data: Data, to c: Client, completion: (() -> Void)? = nil) {
        // 慢客户端不能无限积压封面；只断开该客户端。
        guard c.pendingBytes + data.count <= 8 * 1024 * 1024 else { remove(c); return }
        c.pendingBytes += data.count
        let context = NWConnection.ContentContext(identifier: "json", metadata: [NWProtocolWebSocket.Metadata(opcode: .text)])
        c.connection.send(content: data, contentContext: context, isComplete: true, completion: .contentProcessed { [weak self, weak c] error in
            guard let self, let c else { return }
            c.pendingBytes -= data.count
            if error != nil { self.remove(c) }
            completion?()
        })
    }
    private func reject(_ c: Client, _ reason: String) {
        guard let data = try? RemoteMessage.reject(RemoteReject(reason: reason)).encoded() else { remove(c); return }
        // 从活跃表移除，防止拒绝后再收业务消息，等拒绝帧写完再断。
        clients[c.id] = nil; c.timeoutWork?.cancel(); updateCount()
        sendData(data, to: c) { c.connection.cancel() }
        DispatchQueue.main.asyncAfter(deadline: .now() + 1) { c.connection.cancel() }
    }
    private func remove(_ c: Client) {
        clients[c.id] = nil; c.timeoutWork?.cancel(); c.connection.cancel(); updateCount()
    }
    private func responded(_ c: Client) {
        c.lastResponse = ProcessInfo.processInfo.systemUptime
        scheduleTimeout(c)
    }
    private func scheduleTimeout(_ c: Client) {
        c.timeoutWork?.cancel()
        let remaining = max(0, 60 - (ProcessInfo.processInfo.systemUptime - c.lastResponse))
        let work = DispatchWorkItem { [weak self, weak c] in
            guard let self, let c, self.clients[c.id] != nil else { return }
            if ProcessInfo.processInfo.systemUptime - c.lastResponse >= 60 { self.remove(c) }
            else { self.scheduleTimeout(c) }
        }
        c.timeoutWork = work
        DispatchQueue.main.asyncAfter(deadline: .now() + remaining, execute: work)
    }
    private func updateCount() { connectionCount = clients.values.filter { $0.digest != nil }.count }
    private func heartbeat() {
        addresses = Self.localAddresses()
        let uptime = ProcessInfo.processInfo.systemUptime
        for c in Array(clients.values) {
            guard uptime - c.lastResponse < 60 else { remove(c); continue }
            guard c.digest != nil else { continue }
            let ping = NWProtocolWebSocket.Metadata(opcode: .ping)
            ping.setPongHandler(.main) { [weak self, weak c] error in
                guard let self, let c, self.clients[c.id] != nil else { return }
                if error != nil { self.remove(c); return }
                self.responded(c)
                self.touch(c, now: Date().timeIntervalSince1970)
            }
            c.connection.send(content: Data(), contentContext: NWConnection.ContentContext(identifier: "heartbeat", metadata: [ping]),
                              isComplete: true, completion: .contentProcessed { [weak self, weak c] error in
                if error != nil, let c { self?.remove(c) }
            })
        }
    }
    private func touch(_ c: Client, now: Double, force: Bool = false) {
        guard let i = settings.remoteDevices.firstIndex(where: { $0.tokenSHA256 == c.digest }),
              force || now - settings.remoteDevices[i].lastSeen >= 60 else { return }
        settings.remoteDevices[i].lastSeen = now
    }
    private static func localAddresses() -> [String] {
        var head: UnsafeMutablePointer<ifaddrs>?
        guard getifaddrs(&head) == 0 else { return [] }
        defer { freeifaddrs(head) }
        var result = Set<String>()
        var cursor = head
        while let node = cursor {
            defer { cursor = node.pointee.ifa_next }
            guard let addr = node.pointee.ifa_addr, (Int32(node.pointee.ifa_flags) & IFF_UP) != 0,
                  addr.pointee.sa_family == UInt8(AF_INET) || addr.pointee.sa_family == UInt8(AF_INET6) else { continue }
            var buffer = [CChar](repeating: 0, count: Int(NI_MAXHOST))
            if getnameinfo(addr, socklen_t(addr.pointee.sa_len), &buffer, socklen_t(buffer.count), nil, 0, NI_NUMERICHOST) == 0 {
                let ip = String(cString: buffer)
                if RemoteAuth.isPrivateAddress(ip) { result.insert(ip) }
            }
        }
        return result.sorted()
    }
}

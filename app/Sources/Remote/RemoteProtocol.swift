// reverie:logic
import Foundation

// v1 的线格式独立于 UI；可选字段允许省略或 null，时间均为 Unix 秒。
struct RemoteDevice: Codable, Equatable {
    var name: String
    var tokenSHA256: String
    var pairedAt: Double
    var lastSeen: Double
}
struct RemoteHello: Codable, Equatable {
    var code: String? = nil
    var token: String? = nil
    var device: String
}
struct RemoteCommand: Codable, Equatable {
    enum Action: String, Codable, CaseIterable { case playPause, next, prev, like, setCostPeriod }
    enum Period: String, Codable, CaseIterable { case week, month }
    var action: Action
    var trackKey: String? = nil
    var period: Period? = nil

    private enum CodingKeys: String, CodingKey { case action, trackKey, period }
    init(action: Action, trackKey: String? = nil, period: Period? = nil) {
        self.action = action; self.trackKey = trackKey; self.period = period
    }
    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        action = try c.decode(Action.self, forKey: .action)
        trackKey = try c.decodeIfPresent(String.self, forKey: .trackKey)
        period = try c.decodeIfPresent(Period.self, forKey: .period)
        if action == .setCostPeriod {
            guard period != nil, trackKey == nil else { throw RemoteProtocolError.type }
        } else {
            guard let trackKey, !trackKey.isEmpty, period == nil else { throw RemoteProtocolError.type }
        }
    }
}
struct RemoteWelcome: Codable, Equatable { var token: String?; var macName: String }
struct RemoteReject: Codable, Equatable { var reason: String }
struct RemotePalette: Codable, Equatable {
    var name: String
    var isLight: Bool
    var colors: [String: String]
    var inkScale: Double
    var glowWarm: Double
    var glowCool: Double
    var albumGlow: Double
    var shadow: Double
    var panelShadow: Double
}
struct RemoteAppearance: Codable, Equatable {
    var palette: RemotePalette
    var coverTint: String
    var musicMiddle: String
    var lyricsTranslation: Bool
    var lyricsMode: Bool
    var idleShowsQuota: Bool
    var fontScheme: String
    var fontWeightAdjust: Double
    var fontBevel: Double
    var japaneseFont: String
}
struct RemoteMusic: Codable, Equatable {
    var phase: String
    var otherAppName: String?
    var title: String
    var artist: String
    var album: String
    var albumYear: Int?
    var trackNo: Int?
    var sourceName: String
    var sourceDot: String
    var elapsed: Double
    var elapsedAt: Double
    var playing: Bool
    var playbackRate: Double
    var duration: Double
    var liked: Bool?
    var trackKey: String?
    var palette: [String: String]
}
struct RemoteLyrics: Codable, Equatable {
    struct Line: Codable, Equatable { var t: Double; var text: String; var tr: String? }
    var trackKey: String?
    var lines: [Line]
}
struct RemoteArtwork: Codable, Equatable {
    var trackKey: String?
    var coverJPEG: String?
    var backdropPNG: String?
    var backdropLuminance: Double?
}
struct RemoteQuota: Codable, Equatable {
    struct Card: Codable, Equatable {
        var id: String
        var provider: String
        var title: String
        var kind: String
        var used: Double?
        var windowMinutes: Double?
        var resetsAt: Double?
        var amount: Double?
        var unit: String?
        var colors: [String]
    }
    var status: String
    var reason: String?
    var cards: [Card]
    var updatedMinutes: Int?
    var updatedAt: Double?
    var providerUpdatedAt: [String: Double]
    var staleAfter: Double
    var stale: [String: Int]
    var problems: [String: String]
    var plans: [String: String]
    var showUsed: Bool
    var now: Double
}
struct RemoteCost: Codable, Equatable {
    struct Model: Codable, Equatable {
        var id: String; var name: String; var usd: Double; var tokens: Int; var colors: [String]
    }
    struct Provider: Codable, Equatable {
        var name: String; var models: [Model]; var daily: [Double]; var total: Double
    }
    var providers: [Provider]
    var period: String
    var days: [Int]
    var dayLabels: [String]
    var updatedMinutes: Int?
    var updatedAt: Double?
    var scanning: Bool
    var now: Double
}

enum RemoteMessage: Codable, Equatable {
    case hello(RemoteHello), cmd(RemoteCommand), welcome(RemoteWelcome), reject(RemoteReject)
    case appearance(RemoteAppearance), music(RemoteMusic), lyrics(RemoteLyrics), artwork(RemoteArtwork)
    case quota(RemoteQuota), cost(RemoteCost)

    var type: String {
        switch self {
        case .hello: return "hello"
        case .cmd: return "cmd"
        case .welcome: return "welcome"
        case .reject: return "reject"
        case .appearance: return "appearance"
        case .music: return "music"
        case .lyrics: return "lyrics"
        case .artwork: return "artwork"
        case .quota: return "quota"
        case .cost: return "cost"
        }
    }
    private enum Header: String, CodingKey { case type, v }
    init(from decoder: Decoder) throws {
        let h = try decoder.container(keyedBy: Header.self)
        guard try h.decode(Int.self, forKey: .v) == 1 else { throw RemoteProtocolError.version }
        switch try h.decode(String.self, forKey: .type) {
        case "hello": self = .hello(try RemoteHello(from: decoder))
        case "cmd": self = .cmd(try RemoteCommand(from: decoder))
        case "welcome": self = .welcome(try RemoteWelcome(from: decoder))
        case "reject": self = .reject(try RemoteReject(from: decoder))
        case "appearance": self = .appearance(try RemoteAppearance(from: decoder))
        case "music": self = .music(try RemoteMusic(from: decoder))
        case "lyrics": self = .lyrics(try RemoteLyrics(from: decoder))
        case "artwork": self = .artwork(try RemoteArtwork(from: decoder))
        case "quota": self = .quota(try RemoteQuota(from: decoder))
        case "cost": self = .cost(try RemoteCost(from: decoder))
        default: throw RemoteProtocolError.type
        }
    }
    func encode(to encoder: Encoder) throws {
        var h = encoder.container(keyedBy: Header.self)
        try h.encode(type, forKey: .type); try h.encode(1, forKey: .v)
        switch self {
        case .hello(let x): try x.encode(to: encoder)
        case .cmd(let x): try x.encode(to: encoder)
        case .welcome(let x): try x.encode(to: encoder)
        case .reject(let x): try x.encode(to: encoder)
        case .appearance(let x): try x.encode(to: encoder)
        case .music(let x): try x.encode(to: encoder)
        case .lyrics(let x): try x.encode(to: encoder)
        case .artwork(let x): try x.encode(to: encoder)
        case .quota(let x): try x.encode(to: encoder)
        case .cost(let x): try x.encode(to: encoder)
        }
    }
    func encoded() throws -> Data {
        let e = JSONEncoder(); e.outputFormatting = [.sortedKeys, .withoutEscapingSlashes]
        return try e.encode(self)
    }
    static func decode(_ data: Data) throws -> RemoteMessage { try JSONDecoder().decode(Self.self, from: data) }
}
enum RemoteProtocolError: Error { case version, type }

enum RemoteAuth {
    static func pairingCode() -> String { String(format: "%06d", Int.random(in: 0...999999)) }
    static func token() -> String { (0..<32).map { _ in String(format: "%02x", UInt8.random(in: 0...255)) }.joined() }
    static func validCode(_ s: String) -> Bool { s.utf8.count == 6 && s.utf8.allSatisfy { (48...57).contains($0) } }
    static func validToken(_ s: String) -> Bool {
        s.utf8.count == 64 && s.utf8.allSatisfy { (48...57).contains($0) || (97...102).contains($0) }
    }
    static func validHello(_ h: RemoteHello) -> Bool {
        let name = h.device.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !name.isEmpty, name.count <= 100, !name.unicodeScalars.contains(where: CharacterSet.controlCharacters.contains) else { return false }
        if let c = h.code, h.token == nil { return validCode(c) }
        if let t = h.token, h.code == nil { return validToken(t) }
        return false
    }
    static func equal(_ a: String, _ b: String) -> Bool {
        let x = Array(a.utf8), y = Array(b.utf8)
        guard x.count == y.count else { return false }
        return zip(x, y).reduce(UInt8(0)) { $0 | ($1.0 ^ $1.1) } == 0
    }
    static func device(for token: String, devices: [RemoteDevice]) -> RemoteDevice? {
        guard validToken(token) else { return nil }
        let digest = tokenSHA256(token)
        return devices.first { equal($0.tokenSHA256, digest) }
    }
    /// SHA-256（FIPS 180-4）；纯 Foundation，协议测试不需链接 CryptoKit / AppKit。
    static func tokenSHA256(_ token: String) -> String {
        let k: [UInt32] = [
            0x428a2f98,0x71374491,0xb5c0fbcf,0xe9b5dba5,0x3956c25b,0x59f111f1,0x923f82a4,0xab1c5ed5,
            0xd807aa98,0x12835b01,0x243185be,0x550c7dc3,0x72be5d74,0x80deb1fe,0x9bdc06a7,0xc19bf174,
            0xe49b69c1,0xefbe4786,0x0fc19dc6,0x240ca1cc,0x2de92c6f,0x4a7484aa,0x5cb0a9dc,0x76f988da,
            0x983e5152,0xa831c66d,0xb00327c8,0xbf597fc7,0xc6e00bf3,0xd5a79147,0x06ca6351,0x14292967,
            0x27b70a85,0x2e1b2138,0x4d2c6dfc,0x53380d13,0x650a7354,0x766a0abb,0x81c2c92e,0x92722c85,
            0xa2bfe8a1,0xa81a664b,0xc24b8b70,0xc76c51a3,0xd192e819,0xd6990624,0xf40e3585,0x106aa070,
            0x19a4c116,0x1e376c08,0x2748774c,0x34b0bcb5,0x391c0cb3,0x4ed8aa4a,0x5b9cca4f,0x682e6ff3,
            0x748f82ee,0x78a5636f,0x84c87814,0x8cc70208,0x90befffa,0xa4506ceb,0xbef9a3f7,0xc67178f2]
        func r(_ x: UInt32, _ n: UInt32) -> UInt32 { (x >> n) | (x << (32 - n)) }
        var bytes = Array(token.utf8)
        let bits = UInt64(bytes.count) * 8
        bytes.append(0x80)
        while bytes.count % 64 != 56 { bytes.append(0) }
        bytes += (0..<8).reversed().map { UInt8(truncatingIfNeeded: bits >> ($0 * 8)) }
        var h: [UInt32] = [0x6a09e667,0xbb67ae85,0x3c6ef372,0xa54ff53a,0x510e527f,0x9b05688c,0x1f83d9ab,0x5be0cd19]
        for offset in stride(from: 0, to: bytes.count, by: 64) {
            var w = [UInt32](repeating: 0, count: 64)
            for i in 0..<16 { for j in 0..<4 { w[i] = (w[i] << 8) | UInt32(bytes[offset + i * 4 + j]) } }
            for i in 16..<64 {
                let x = w[i-15], y = w[i-2]
                w[i] = w[i-16] &+ (r(x,7) ^ r(x,18) ^ (x >> 3)) &+ w[i-7] &+ (r(y,17) ^ r(y,19) ^ (y >> 10))
            }
            var a=h[0], b=h[1], c=h[2], d=h[3], e=h[4], f=h[5], g=h[6], z=h[7]
            for i in 0..<64 {
                let t1 = z &+ (r(e,6) ^ r(e,11) ^ r(e,25)) &+ ((e & f) ^ (~e & g)) &+ k[i] &+ w[i]
                let t2 = (r(a,2) ^ r(a,13) ^ r(a,22)) &+ ((a & b) ^ (a & c) ^ (b & c))
                z=g; g=f; f=e; e=d &+ t1; d=c; c=b; b=a; a=t1 &+ t2
            }
            let values=[a,b,c,d,e,f,g,z]
            for i in 0..<8 { h[i] = h[i] &+ values[i] }
        }
        return h.map { String(format: "%08x", $0) }.joined()
    }

    /// 数字地址，不接受主机名；IPv4-mapped IPv6 按 IPv4 规则判断。
    static func isPrivateAddress(_ address: String) -> Bool {
        let s = address.lowercased().split(separator: "%", omittingEmptySubsequences: false).first.map(String.init) ?? ""
        if s.contains(":") {
            guard let b = ipv6(s) else { return false }
            if b.prefix(15).allSatisfy({ $0 == 0 }), b[15] == 1 { return true }
            if b.prefix(10).allSatisfy({ $0 == 0 }), b[10] == 255, b[11] == 255 {
                return privateV4(Array(b.suffix(4)))
            }
            return b[0] == 0xfd || (b[0] == 0xfe && b[1] & 0xc0 == 0x80)
        }
        guard !address.contains("%") else { return false }
        return v4(s).map(privateV4) ?? false
    }
    private static func privateV4(_ b: [UInt8]) -> Bool {
        b[0] == 10 || b[0] == 127 || (b[0] == 172 && (16...31).contains(b[1])) ||
        (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254)
    }
    private static func v4(_ s: String) -> [UInt8]? {
        let p = s.split(separator: ".", omittingEmptySubsequences: false)
        guard p.count == 4 else { return nil }
        var b: [UInt8] = []
        for v in p {
            guard !v.isEmpty, v.utf8.allSatisfy({ (48...57).contains($0) }), let n = UInt8(v) else { return nil }
            b.append(n)
        }
        return b
    }
    private static func ipv6(_ s: String) -> [UInt8]? {
        var s = s
        if s.contains(".") {
            guard let colon = s.lastIndex(of: ":"), let b = v4(String(s[s.index(after: colon)...])) else { return nil }
            s = String(s[...colon]) + String(format: "%x:%x", Int(b[0])*256+Int(b[1]), Int(b[2])*256+Int(b[3]))
        }
        let halves = s.components(separatedBy: "::")
        guard halves.count <= 2 else { return nil }
        func words(_ half: String) -> [UInt16]? {
            if half.isEmpty { return [] }
            let p = half.split(separator: ":", omittingEmptySubsequences: false)
            var result: [UInt16] = []
            for word in p {
                guard (1...4).contains(word.count), word.utf8.allSatisfy({ (48...57).contains($0) || (97...102).contains($0) }), let n = UInt16(word, radix: 16) else { return nil }
                result.append(n)
            }
            return result
        }
        guard let a = words(halves[0]), let b = words(halves.count == 2 ? halves[1] : "") else { return nil }
        let n = a.count + b.count
        guard halves.count == 2 ? n < 8 : n == 8 else { return nil }
        let w = a + [UInt16](repeating: 0, count: 8 - n) + b
        return w.flatMap { [UInt8($0 >> 8), UInt8($0 & 255)] }
    }
}

struct RemotePairingLimiter {
    private struct Attempt { var failures = 0; var blockedUntil: Double = 0; var touched: Double = 0 }
    private var addresses: [String: Attempt] = [:]
    mutating func blocked(_ address: String, now: Double) -> Bool {
        addresses = addresses.filter { now - $0.value.touched < 300 }
        return (addresses[address]?.blockedUntil ?? 0) > now
    }
    mutating func failed(_ address: String, now: Double) {
        var a = addresses[address] ?? Attempt()
        if a.blockedUntil > 0 && now >= a.blockedUntil { a = Attempt() }
        a.failures += 1; a.touched = now
        if a.failures >= 5 { a.blockedUntil = now + 300 }
        addresses[address] = a
    }
    mutating func succeeded(_ address: String) { addresses[address] = nil }
}

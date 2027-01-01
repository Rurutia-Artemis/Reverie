// reverie:logic 纯逻辑，单元测试会编进来，不许依赖 SwiftUI / AppKit。
import Foundation
import CoreFoundation

/// 消费统计的数据模型：把本机 Claude Code / Codex 记录里的 token 按 API 价格折成美元。
/// 这是「按 API 价格要花多少」，订阅用户实际付的是月费，不是这个数。

enum CostProvider: String, Codable, CaseIterable {
    case claude, codex, antigravity

    var displayName: String {
        switch self { case .claude: return "Claude"; case .codex: return "Codex"; case .antigravity: return "Antigravity" }
    }
}

enum CostPeriod: String, Codable, CaseIterable, Identifiable {
    case week, month
    var id: String { rawValue }
    var title: String { self == .week ? L("7 天", "7 days") : L("本月", "Month") }
    var longTitle: String { self == .week ? L("近 7 天", "Last 7 days") : L("本月", "This month") }
}

struct TokenUsage: Equatable {
    var input = 0          // 未命中缓存的输入
    var cacheWrite = 0     // 写入缓存的输入
    var cacheRead = 0      // 命中缓存的输入
    var output = 0
    var total: Int { input + cacheWrite + cacheRead + output }
}

/// 一次模型调用。
struct CostEvent: Equatable {
    let date: Date
    let provider: CostProvider
    let model: String        // 规范化后的模型名，例如 claude-opus-5-5 / gpt-6-astra
    let usage: TokenUsage
    var requestID: String? = nil
    var hasStepTime = true
}

// MARK: - 价格

/// 美元 / 百万 token。内置价格来自 models.dev，正式运行可补充目录中的其他模型。
struct Price: Codable, Equatable {
    struct ContextTier: Codable, Equatable {
        let threshold: Int
        let input: Double?
        let output: Double?
        let cacheRead: Double?
        let cacheWrite: Double?
    }

    var input: Double
    var output: Double
    var cacheRead: Double
    var cacheWrite: Double
    var longThreshold: Int? = nil      // 单次输入超过这个数，整次按下面的价
    var longInput: Double? = nil
    var longOutput: Double? = nil
    var longCacheRead: Double? = nil
    var longCacheWrite: Double? = nil
    var contextTiers: [ContextTier]? = nil   // 多档目录价；旧版和内置单档仍可只存 long* 字段
}

enum Pricing {
    static let version = "models.dev-2026-12-12"

    static let builtInTable: [String: Price] = {
        var table: [String: Price] = [
            "claude-opus-5-5": Price(input: 4, output: 20, cacheRead: 0.2, cacheWrite: 5),
            "claude-sonnet-5-5": Price(input: 2, output: 10, cacheRead: 0.1, cacheWrite: 2.5),
            "claude-fable-5-2": Price(input: 8, output: 40, cacheRead: 0.2, cacheWrite: 10),
            "claude-haiku-5-5": Price(input: 0.1, output: 0.5, cacheRead: 0.01, cacheWrite: 0.125,
                                      longThreshold: 100_000, longInput: 0.5, longOutput: 2.5, longCacheRead: 0.05, longCacheWrite: 0.625),
            "gpt-6.2-astra": Price(input: 8, output: 40, cacheRead: 0.4, cacheWrite: 10,
                                   longThreshold: 272_000, longInput: 16, longOutput: 60, longCacheRead: 0.8, longCacheWrite: 20),
            "gpt-6.2-sol": Price(input: 2, output: 10, cacheRead: 0.1, cacheWrite: 2.5,
                                 longThreshold: 272_000, longInput: 4, longOutput: 15, longCacheRead: 0.2, longCacheWrite: 5),
            "gpt-6.1-terra": Price(input: 1, output: 5, cacheRead: 0.05, cacheWrite: 1.25,
                                   longThreshold: 272_000, longInput: 2, longOutput: 7.5, longCacheRead: 0.1, longCacheWrite: 2.5),
            "claude-opus-5": Price(input: 5, output: 25, cacheRead: 0.5, cacheWrite: 6.25),
            "claude-opus-4-8": Price(input: 5, output: 25, cacheRead: 0.5, cacheWrite: 6.25),
            "claude-sonnet-5": Price(input: 2, output: 10, cacheRead: 0.2, cacheWrite: 2.5),
            "claude-fable-5-1": Price(input: 10, output: 50, cacheRead: 0.25, cacheWrite: 12.5),
            "claude-fable-5": Price(input: 10, output: 50, cacheRead: 1, cacheWrite: 12.5),
            "claude-haiku-4-5": Price(input: 1, output: 5, cacheRead: 0.1, cacheWrite: 1.25),
            "gpt-6-astra": Price(input: 10, output: 50, cacheRead: 1, cacheWrite: 12.5,
                                 longThreshold: 272_000, longInput: 20, longOutput: 75, longCacheRead: 2, longCacheWrite: 25),
            "gpt-6-sol": Price(input: 2, output: 10, cacheRead: 0.2, cacheWrite: 2.5,
                               longThreshold: 272_000, longInput: 4, longOutput: 15, longCacheRead: 0.4, longCacheWrite: 5),
            "gpt-6-luna": Price(input: 0.1, output: 0.5, cacheRead: 0.01, cacheWrite: 0.125,
                                longThreshold: 272_000, longInput: 0.2, longOutput: 0.75, longCacheRead: 0.02, longCacheWrite: 0.25),
            "gpt-5.6-sol": Price(input: 4, output: 20, cacheRead: 0.4, cacheWrite: 5,
                                 longThreshold: 272_000, longInput: 8, longOutput: 30, longCacheRead: 0.8, longCacheWrite: 10),
            "gpt-5.6-terra": Price(input: 2, output: 12, cacheRead: 0.2, cacheWrite: 2.5,
                                   longThreshold: 272_000, longInput: 4, longOutput: 18, longCacheRead: 0.4, longCacheWrite: 5),
            "gpt-5.6-luna": Price(input: 0.2, output: 1.2, cacheRead: 0.02, cacheWrite: 0.25,
                                  longThreshold: 272_000, longInput: 0.4, longOutput: 1.8, longCacheRead: 0.04, longCacheWrite: 0.5),
            "gpt-5.5": Price(input: 5, output: 30, cacheRead: 0.5, cacheWrite: 6.25,
                             longThreshold: 272_000, longInput: 10, longOutput: 45, longCacheRead: 1, longCacheWrite: 12.5),
            // Gemini（Antigravity）：models.dev google 条目，2026-12-07；没有缓存写入价，按 0。
            "gemini-4-neon": Price(input: 3, output: 15, cacheRead: 0.15, cacheWrite: 0),
            "gemini-4-argon": Price(input: 4, output: 20, cacheRead: 0.2, cacheWrite: 0),
            "gemini-4-carbon": Price(input: 4, output: 20, cacheRead: 0.2, cacheWrite: 0),
            "gemini-4-hydrogen": Price(input: 1.5, output: 7.5, cacheRead: 0.075, cacheWrite: 0),
            "gemini-3.5-flash-lite": Price(input: 0.3, output: 2.5, cacheRead: 0.03, cacheWrite: 0),
            "gpt-6.3-astra": Price(input: 8, output: 40, cacheRead: 0.4, cacheWrite: 10,
                                   longThreshold: 272_000, longInput: 16, longOutput: 60, longCacheRead: 0.8, longCacheWrite: 20),
            "gpt-6.1-sol": Price(input: 2, output: 10, cacheRead: 0.1, cacheWrite: 2.5,
                                 longThreshold: 272_000, longInput: 4, longOutput: 15, longCacheRead: 0.2, longCacheWrite: 5),
            "gpt-5.5-pro": Price(input: 30, output: 180, cacheRead: 0, cacheWrite: 0,
                                 longThreshold: 272_000, longInput: 60, longOutput: 270),
            "gpt-5.4": Price(input: 2.5, output: 15, cacheRead: 0.25, cacheWrite: 0,
                             longThreshold: 272_000, longInput: 5, longOutput: 22.5, longCacheRead: 0.5),
            "gpt-5.4-pro": Price(input: 30, output: 180, cacheRead: 0, cacheWrite: 0,
                                 longThreshold: 272_000, longInput: 60, longOutput: 270),
            "gpt-5.4-mini": Price(input: 0.75, output: 4.5, cacheRead: 0.075, cacheWrite: 0),
            "gpt-5.4-nano": Price(input: 0.2, output: 1.25, cacheRead: 0.02, cacheWrite: 0),
            "gpt-5.3-codex": Price(input: 1.75, output: 14, cacheRead: 0.175, cacheWrite: 0),
            "gpt-5.2": Price(input: 1.75, output: 14, cacheRead: 0.175, cacheWrite: 0),
            "gpt-5.2-pro": Price(input: 21, output: 168, cacheRead: 0, cacheWrite: 0),
            "gpt-5.1": Price(input: 1.25, output: 10, cacheRead: 0.125, cacheWrite: 0),
            "gpt-5": Price(input: 1.25, output: 10, cacheRead: 0.125, cacheWrite: 0),
            "gpt-5-pro": Price(input: 15, output: 120, cacheRead: 0, cacheWrite: 0),
            "gpt-5-mini": Price(input: 0.25, output: 2, cacheRead: 0.025, cacheWrite: 0),
            "gpt-5-nano": Price(input: 0.05, output: 0.4, cacheRead: 0.005, cacheWrite: 0),
            "claude-opus-4-7": Price(input: 5, output: 25, cacheRead: 0.5, cacheWrite: 6.25),
            "claude-opus-4-6": Price(input: 5, output: 25, cacheRead: 0.5, cacheWrite: 6.25),
            "claude-opus-4-5": Price(input: 5, output: 25, cacheRead: 0.5, cacheWrite: 6.25),
            "claude-sonnet-4-6": Price(input: 3, output: 15, cacheRead: 0.3, cacheWrite: 3.75),
            "gemini-3.8-flash": Price(input: 0.75, output: 3.75, cacheRead: 0.075, cacheWrite: 0),
            "gemini-3.7-flash": Price(input: 0.75, output: 3.75, cacheRead: 0.075, cacheWrite: 0),
            "gemini-3.6-flash": Price(input: 0.75, output: 3.75, cacheRead: 0.075, cacheWrite: 0),
            "gemini-3.5-flash": Price(input: 1.5, output: 9, cacheRead: 0.15, cacheWrite: 0),
            "gemini-3.1-pro-preview": Price(input: 2, output: 12, cacheRead: 0.2, cacheWrite: 0,
                                           longThreshold: 200_000, longInput: 4, longOutput: 18, longCacheRead: 0.4, longCacheWrite: 0),
            "gemini-3.1-pro-preview-customtools": Price(input: 2, output: 12, cacheRead: 0.2, cacheWrite: 0,
                                                       longThreshold: 200_000, longInput: 4, longOutput: 18, longCacheRead: 0.4, longCacheWrite: 0),
            "gemini-3.1-flash-lite": Price(input: 0.25, output: 1.5, cacheRead: 0.025, cacheWrite: 0),
            "gemini-3-flash-preview": Price(input: 0.5, output: 3, cacheRead: 0.05, cacheWrite: 0),
        ]
        for model in ["gpt-6.2-astra", "gpt-6.2-sol", "gpt-6.1-sol", "gpt-6-astra"] {
            table[model + "-healthcare"] = table[model]
        }
        return table
    }()

    private static let lock = NSLock()
    nonisolated(unsafe) private static var dynamicTable: [String: Price] = [:]

    static func setDynamicTable(_ table: [String: Price]) {
        lock.withLock { dynamicTable = table }
    }

    static func dynamicPrice(for model: String) -> Price? {
        lock.withLock { dynamicTable[model] }
    }

    static func dynamicSnapshot() -> [String: Price] {
        lock.withLock { dynamicTable }
    }

    static func parseModelsDevCatalog(_ data: Data) -> [String: Price]? {
        autoreleasepool {
            guard let root = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] else { return nil }
            var prices: [String: Price] = [:]
            let providers: [(String, CostProvider)] = [("openai", .codex), ("anthropic", .claude), ("google", .antigravity)]
            for (id, provider) in providers {
                let vendor = root[id] as? [String: Any]
                guard let models = vendor?["models"] as? [String: Any] else { continue }
                for raw in models.keys.sorted() {
                    let model = normalize(raw, provider: provider)
                    guard !model.isEmpty, prices[model] == nil || model == raw,
                          let cost = (models[raw] as? [String: Any])?["cost"] as? [String: Any],
                          let price = catalogPrice(cost) else { continue }
                    prices[model] = price
                }
            }
            return prices.count >= 10 ? prices : nil
        }
    }

    private static func catalogPrice(_ cost: [String: Any]) -> Price? {
        func number(_ value: Any?, in range: ClosedRange<Double> = 0...10_000) -> Double? {
            guard let n = value as? NSNumber, CFGetTypeID(n) != CFBooleanGetTypeID(),
                  range.contains(n.doubleValue) else { return nil }
            return n.doubleValue
        }
        guard let input = number(cost["input"]), let output = number(cost["output"]),
              let read = number(cost["cache_read"] ?? 0), let write = number(cost["cache_write"] ?? 0)
        else { return nil }
        func validRates(_ context: [String: Any]) -> Bool {
            let keys = ["input", "output", "cache_read", "cache_write"]
            return keys.allSatisfy { context[$0] == nil || number(context[$0]) != nil }
        }
        func contextTier(_ context: [String: Any], threshold: Int) -> Price.ContextTier {
            .init(threshold: threshold, input: number(context["input"]), output: number(context["output"]),
                  cacheRead: number(context["cache_read"]), cacheWrite: number(context["cache_write"]))
        }
        var legacy: Price.ContextTier?
        if let value = cost["context_over_200k"], !(value is NSNull) {
            guard let context = value as? [String: Any], validRates(context) else { return nil }
            legacy = contextTier(context, threshold: 200_000)
        }
        var tiers: [Price.ContextTier] = []
        if let value = cost["tiers"], !(value is NSNull) {
            guard let entries = value as? [[String: Any]] else { return nil }
            var thresholds: Set<Int> = []
            for entry in entries {
                guard let tier = entry["tier"] as? [String: Any], let type = tier["type"] as? String,
                      !type.isEmpty, validRates(entry) else { return nil }
                guard type == "context" else { continue }
                guard let size = number(tier["size"], in: 1_000...10_000_000), size.rounded() == size,
                      thresholds.insert(Int(size)).inserted else { return nil }
                tiers.append(contextTier(entry, threshold: Int(size)))
            }
            tiers.sort { $0.threshold < $1.threshold }
        } else if let legacy {
            tiers.append(legacy)
        }
        let first = tiers.first
        let price = Price(input: input, output: output, cacheRead: read, cacheWrite: write,
                          longThreshold: first?.threshold, longInput: first?.input, longOutput: first?.output,
                          longCacheRead: first?.cacheRead, longCacheWrite: first?.cacheWrite,
                          contextTiers: tiers.count > 1 ? tiers : nil)
        return price
    }

    /// 去掉厂商前缀和日期后缀，别名归到正式名。认不出的原样返回。
    static func normalize(_ raw: String, provider: CostProvider) -> String {
        var m = raw.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        switch provider {
        case .claude:
            if m.hasPrefix("anthropic.") { m = String(m.dropFirst("anthropic.".count)) }
            if let r = m.range(of: #"-v\d+:\d+$"#, options: .regularExpression) { m.removeSubrange(r) }
            if let r = m.range(of: #"-\d{8}$"#, options: .regularExpression) { m.removeSubrange(r) }
        case .codex:
            if m.hasPrefix("openai/") { m = String(m.dropFirst("openai/".count)) }
            if m == "gpt-5.6" { m = "gpt-5.6-sol" }
            if m == "gpt-reserve" { m = "gpt-5.6-luna" }
        case .antigravity:
            if m.hasPrefix("google/") { m = String(m.dropFirst("google/".count)) }
            if let r = m.range(of: #"-((tiered-(xhigh|high|medium|low))|tiered|xhigh|high|medium|low|trial)$"#,
                               options: .regularExpression) { m.removeSubrange(r) }
            switch m {
            case "gemini-pro-orchestrator-neon": return "gemini-4-neon"
            case "gemini-pro-orchestrator": return "gemini-4-carbon"
            case "gemini-pro-orchestrator-argon": return "gemini-4-argon"
            default: break
            }
        }
        return m
    }

    static func price(for model: String) -> Price? { builtInTable[model] ?? dynamicPrice(for: model) }

    /// 一次调用的美元数；没有价格的模型返回 nil。
    static func usd(_ usage: TokenUsage, model: String) -> Double? {
        guard let price = price(for: model) else { return nil }
        return usd(usage, price: price)
    }

    static func usd(_ usage: TokenUsage, price p: Price) -> Double {
        let inputTokens = usage.input + usage.cacheWrite + usage.cacheRead
        var tier: Price.ContextTier?
        if let tiers = p.contextTiers {
            tier = tiers.last { inputTokens > $0.threshold }
        } else if let threshold = p.longThreshold, inputTokens > threshold {
            tier = .init(threshold: threshold, input: p.longInput, output: p.longOutput,
                         cacheRead: p.longCacheRead, cacheWrite: p.longCacheWrite)
        }
        let i = tier?.input ?? p.input
        let o = tier?.output ?? p.output
        let cr = tier?.cacheRead ?? p.cacheRead
        let cw = tier?.cacheWrite ?? p.cacheWrite
        return (Double(usage.input) * i + Double(usage.output) * o + Double(usage.cacheRead) * cr + Double(usage.cacheWrite) * cw) / 1_000_000
    }

    /// 界面上的名字：claude-opus-5-5 → Opus 5.5，gpt-6-astra → GPT-6 Astra。
    static func displayName(_ model: String) -> String {
        var parts = model.split(separator: "-").map(String.init)
        guard !parts.isEmpty else { return model }
        if parts[0] == "claude" {
            parts.removeFirst()
            guard let family = parts.first else { return model }
            let version = parts.dropFirst().filter { Int($0) != nil }.joined(separator: ".")
            return family.prefix(1).uppercased() + family.dropFirst() + (version.isEmpty ? "" : " " + version)
        }
        if parts[0] == "gemini", parts.count >= 2 {
            return "Gemini " + parts.dropFirst().map { $0.prefix(1).uppercased() + $0.dropFirst() }.joined(separator: " ")
        }
        if parts[0] == "gpt", parts.count >= 2 {
            let rest = parts.dropFirst(2).map { $0.prefix(1).uppercased() + $0.dropFirst() }.joined(separator: " ")
            return "GPT-" + parts[1] + (rest.isEmpty ? "" : " " + rest)
        }
        return model
    }
}

// MARK: - 解析本机记录

/// 一个文件里解析出来的按天、按模型的汇总行。
struct CostRow: Codable, Equatable {
    var day: Int               // 东京时区的 yyyymmdd
    var provider: CostProvider
    var model: String
    var input = 0
    var cacheWrite = 0
    var cacheRead = 0
    var output = 0
    var usd = 0.0
    var requests = 0
    var accountID: String? = nil

    mutating func add(_ e: CostEvent, usd value: Double) {
        add(e.usage, usd: value)
    }

    mutating func add(_ usage: TokenUsage, usd value: Double) {
        input += usage.input; cacheWrite += usage.cacheWrite; cacheRead += usage.cacheRead; output += usage.output
        usd += value; requests += 1
    }
    var tokens: Int { input + cacheWrite + cacheRead + output }
}

enum CostParse {
    static let tokyo = TimeZone(identifier: "Asia/Tokyo") ?? .current
    /// 默认跟随系统当前时区；单元测试与离屏固定数据出图可临时覆盖。
    nonisolated(unsafe) static var timeZone: TimeZone = .autoupdatingCurrent
    /// 一轮统计从头到尾只用开始时的时区：扫到一半系统换了时区，也不会把两种日期混在一份结果里。
    @TaskLocal static var fixedZone: TimeZone?
    static var zone: TimeZone { fixedZone ?? timeZone }

    static func dayKey(_ d: Date) -> Int {
        var c = Calendar(identifier: .gregorian); c.timeZone = zone
        let p = c.dateComponents([.year, .month, .day], from: d)
        return (p.year ?? 0) * 10000 + (p.month ?? 0) * 100 + (p.day ?? 0)
    }

    static func date(_ s: String?) -> Date? {
        guard let s else { return nil }
        if let d = fastUTC(s) { return d }
        // 别的写法很少见（全量扫描里几乎都走上面的快速路径），每次现建格式化器，不跨线程共享。
        let f = ISO8601DateFormatter()
        f.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        if let d = f.date(from: s) { return d }
        f.formatOptions = [.withInternetDateTime]
        return f.date(from: s)
    }
    /// 记录里几乎都是「2026-12-07T10:55:19.123Z」或「…:19Z」这种 UTC 写法，直接按位算，不走格式化器。
    /// 只认整秒或正好三位小数、秒数 0–59；别的写法（多位小数、闰秒 60、时区偏移）返回 nil 交给格式化器，结果与格式化器逐一相同。
    static func fastUTC(_ s: String) -> Date? {
        let u = Array(s.utf8)
        guard u.count >= 20, u.last == UInt8(ascii: "Z"), u[4] == 0x2D, u[7] == 0x2D, u[10] == 0x54, u[13] == 0x3A, u[16] == 0x3A else { return nil }
        func n(_ a: Int, _ b: Int) -> Int? {
            var v = 0
            for i in a..<b { let c = Int(u[i]) - 48; guard c >= 0 && c <= 9 else { return nil }; v = v * 10 + c }
            return v
        }
        guard let y = n(0, 4), let mo = n(5, 7), let d = n(8, 10), let h = n(11, 13), let mi = n(14, 16), let se = n(17, 19),
              (1...12).contains(mo), h < 24, mi < 60, se < 60 else { return nil }
        let leap = y % 4 == 0 && (y % 100 != 0 || y % 400 == 0)
        guard d >= 1, d <= [31, leap ? 29 : 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31][mo - 1] else { return nil }
        var frac = 0.0
        if u.count == 24 {
            guard u[19] == 0x2E else { return nil }
            var ms = 0
            for i in 20..<23 { let c = Int(u[i]) - 48; guard c >= 0 && c <= 9 else { return nil }; ms = ms * 10 + c }
            frac = Double(ms) / 1000
        } else if u.count != 20 { return nil }
        // 公历日期换成 1970 年以来的天数（Howard Hinnant 的 days_from_civil）。
        let yy = mo <= 2 ? y - 1 : y
        let era = (yy >= 0 ? yy : yy - 399) / 400
        let yoe = yy - era * 400
        let doy = (153 * (mo + (mo > 2 ? -3 : 9)) + 2) / 5 + d - 1
        let doe = yoe * 365 + yoe / 4 - yoe / 100 + doy
        let days = era * 146097 + doe - 719468
        return Date(timeIntervalSince1970: Double(days * 86400 + h * 3600 + mi * 60 + se) + frac)
    }

    /// Claude Code 的会话记录：每条 assistant 消息带 message.usage 与 message.model。
    /// 同一条消息（message.id + requestId）会重复写好几行，只算一次；`<synthetic>` 不是模型调用。
    /// `seen` 传进来、带出去，增量解析时跨块去重。
    static func claude(lines: [Data], seen: inout [String], maxSeen: Int = 400) -> [CostEvent] {
        var out: [CostEvent] = []
        var seenSet = Set(seen)
        for line in lines {
            guard line.contains(ascii: "\"usage\""),
                  let obj = (try? JSONSerialization.jsonObject(with: line)) as? [String: Any],
                  let msg = obj["message"] as? [String: Any],
                  let usage = msg["usage"] as? [String: Any],
                  let rawModel = msg["model"] as? String, !rawModel.hasPrefix("<"),
                  let ts = date(obj["timestamp"] as? String) else { continue }
            let key = ((msg["id"] as? String) ?? "") + ":" + ((obj["requestId"] as? String) ?? "")
            if key != ":" {
                if seenSet.contains(key) { continue }
                seenSet.insert(key); seen.append(key)
                if seen.count > maxSeen { seenSet.remove(seen.removeFirst()) }
            }
            let u = TokenUsage(input: int(usage["input_tokens"]), cacheWrite: int(usage["cache_creation_input_tokens"]),
                               cacheRead: int(usage["cache_read_input_tokens"]), output: int(usage["output_tokens"]))
            guard u.total > 0 else { continue }
            out.append(CostEvent(date: ts, provider: .claude, model: Pricing.normalize(rawModel, provider: .claude), usage: u))
        }
        return out
    }

    /// Codex 的会话记录：turn_context 给出当前模型，之后每个 token_count 事件的 last_token_usage 是一次请求的用量
    /// （实测各事件的 last_token_usage 加起来等于最终的 total_token_usage）。input_tokens 包含缓存部分。
    static func codex(lines: [Data], model: inout String?) -> [CostEvent] {
        var out: [CostEvent] = []
        for line in lines {
            if line.contains(ascii: "\"turn_context\"") {
                if let obj = (try? JSONSerialization.jsonObject(with: line)) as? [String: Any], obj["type"] as? String == "turn_context",
                   let m = (obj["payload"] as? [String: Any])?["model"] as? String {
                    model = Pricing.normalize(m, provider: .codex)
                }
                continue
            }
            guard line.contains(ascii: "\"token_count\""), let model,
                  let obj = (try? JSONSerialization.jsonObject(with: line)) as? [String: Any],
                  let payload = obj["payload"] as? [String: Any], payload["type"] as? String == "token_count",
                  let info = payload["info"] as? [String: Any],
                  let last = info["last_token_usage"] as? [String: Any],
                  let ts = date(obj["timestamp"] as? String) else { continue }
            let input = int(last["input_tokens"]), cached = int(last["cached_input_tokens"]), cw = int(last["cache_write_input_tokens"])
            let u = TokenUsage(input: max(0, input - cached - cw), cacheWrite: cw, cacheRead: cached, output: int(last["output_tokens"]))
            guard u.total > 0 else { continue }
            out.append(CostEvent(date: ts, provider: .codex, model: model, usage: u))
        }
        return out
    }

    /// Antigravity 会话库里的一行模型请求（gen_metadata）加上用来定时间的那一步（steps.metadata）。
    struct AgyRecord {
        let idx: Int
        let data: Data           // gen_metadata.data
        let stepMeta: Data?      // 未由读取器预先解码的步骤时间
        let fallback: Date       // 读取器已解析的日期，或最后可用的文件时间
        var usesModifiedDate = false
        var stepTime: Date? = nil
    }

    static func agyTimestamp(_ data: Data, field: Int, after minimum: Int = 0) -> Date? {
        guard let timestamp = ProtoMessage(data).message(field), let seconds = timestamp.int(1), seconds > minimum,
              seconds <= 253_402_300_799 else { return nil }
        let nanos = timestamp.int(2) ?? 0
        guard (0..<1_000_000_000).contains(nanos) else { return nil }
        return Date(timeIntervalSince1970: Double(seconds) + Double(nanos) / 1e9)
    }

    /// 从 gen_metadata 的 blob 里取 last_step_index，读取器据此去 steps 表查时间。
    static func agyLastStepIndex(_ data: Data) -> Int? {
        guard let body = ProtoMessage(data).message(1) else { return nil }
        for kv in body.messages(20) where kv.string(1) == "last_step_index" {
            if let s = kv.string(2), let n = Int(s) { return n }
            if let n = kv.int(2) { return n }
        }
        return nil
    }

    /// Antigravity：每行 gen_metadata 是一次模型请求。主体字段 19 模型、20 键值对（request_id）、
    /// 4 用量（2 新输入、5 缓存命中、3 输出总数，其中已含 thinking）。同一个 request_id 只算一次。
    /// `seen` 传进来、带出去，增量解析时跨批去重。
    static func antigravity(records: [AgyRecord], seen: inout [String], maxSeen: Int = 2000,
                            onModifiedDate: () -> Void = {}) -> [CostEvent] {
        var out: [CostEvent] = []
        var seenSet = Set(seen)
        for r in records {
            guard let body = ProtoMessage(r.data).message(1),
                  let rawModel = body.string(19), !rawModel.isEmpty,
                  let usage = body.message(4) else { continue }
            let requestID = body.messages(20).first(where: { $0.string(1) == "request_id" })?.string(2)
            if let id = requestID, !id.isEmpty {
                if seenSet.contains(id) { continue }
                seenSet.insert(id); seen.append(id)
                if seen.count > maxSeen { seenSet.remove(seen.removeFirst()) }
            }
            let u = TokenUsage(input: usage.int(2) ?? 0, cacheWrite: 0, cacheRead: usage.int(5) ?? 0, output: usage.int(3) ?? 0)
            guard u.total > 0 else { continue }
            let stepDate = r.stepTime ?? r.stepMeta.flatMap { agyTimestamp($0, field: 1) }
            if stepDate == nil, r.usesModifiedDate { onModifiedDate() }
            out.append(CostEvent(date: stepDate ?? r.fallback, provider: .antigravity,
                                 model: Pricing.normalize(rawModel, provider: .antigravity), usage: u,
                                 requestID: requestID, hasStepTime: stepDate != nil))
        }
        return out
    }

    /// 事件并成按天、按模型的行；没有价格的模型记进 unpriced，不进结果。
    static func rows(_ events: [CostEvent], unpriced: inout Set<String>,
                     price: (String) -> Price? = Pricing.price(for:)) -> [CostRow] {
        var map: [String: CostRow] = [:]
        var order: [String] = []
        for e in events {
            guard let modelPrice = price(e.model) else { unpriced.insert(e.model); continue }
            let usd = Pricing.usd(e.usage, price: modelPrice)
            let day = dayKey(e.date)
            let key = "\(day)|\(e.provider.rawValue)|\(e.model)"
            if map[key] == nil { map[key] = CostRow(day: day, provider: e.provider, model: e.model); order.append(key) }
            map[key]!.add(e, usd: usd)
        }
        return order.compactMap { map[$0] }
    }

    private static func int(_ v: Any?) -> Int {
        if let n = v as? NSNumber { return n.intValue }
        return 0
    }
}

extension Data {
    /// 只查 ASCII 子串，用来在 JSON 解析前快速筛行。
    func contains(ascii pattern: String) -> Bool {
        let p = Array(pattern.utf8)
        guard !p.isEmpty, p.count <= count else { return false }
        return withUnsafeBytes { buf in
            p.withUnsafeBytes { pb in memmem(buf.baseAddress, buf.count, pb.baseAddress, pb.count) != nil }
        }
    }

    /// 按换行切开；最后没有换行的半行不算，返回它的起点，下次从那里接着读。用 memchr 找换行（逐字节的泛型查找很慢）。
    func splitLines() -> (lines: [Data], consumed: Int) {
        var lines: [Data] = []
        let consumed: Int = withUnsafeBytes { buf in
            guard let base = buf.baseAddress else { return 0 }
            var start = 0
            while start < buf.count, let hit = memchr(base + start, 0x0A, buf.count - start) {
                let nl = base.distance(to: UnsafeRawPointer(hit))
                if nl > start { lines.append(self[(startIndex + start)..<(startIndex + nl)]) }
                start = nl + 1
            }
            return start
        }
        return (lines, consumed)
    }
}

// MARK: - 汇总

/// 一笔金额，连同没算进去的东西。「知道 / 不知道 / 0」和「能不能比」只在这里判断，界面、设置和手机都用它：
/// 有算出来的钱就写算出来的那部分；一分也没算出来、又有漏算的，就是不知道；什么都没漏的 0 才是真的 0。
struct Spend: Equatable {
    var usd = 0.0
    /// 查不到价格、没算进 `usd` 的请求数。
    var unpriced = 0
    /// 有记录没读到，`usd` 偏低。
    var unread = false

    var complete: Bool { unpriced == 0 && !unread }
    /// 能写出来的数；nil 写「—」，不写 0。
    var known: Double? { usd > 0 || complete ? usd : nil }

    static func + (a: Spend, b: Spend) -> Spend {
        Spend(usd: a.usd + b.usd, unpriced: a.unpriced + b.unpriced, unread: a.unread || b.unread)
    }
    /// 比 `before` 多（正）或少（负）的比例。两边都没漏算才能比；之前没花钱时也没有。
    func change(from before: Spend) -> Double? {
        complete && before.complete && before.usd > 0 ? usd / before.usd - 1 : nil
    }
}

struct CostSummary: Equatable {
    struct Model: Equatable {
        let model: String
        let usd: Double
        let tokens: Int
        let requests: Int
    }
    struct Provider: Equatable {
        let provider: CostProvider
        let models: [Model]        // 按金额降序
        let daily: [Double]        // 与 days 一一对应
        var total: Double { models.reduce(0) { $0 + $1.usd } }
    }
    var period: CostPeriod
    var days: [Int]                // 当前时区 yyyymmdd，从早到今天
    var providers: [Provider]      // claude, codex, antigravity 顺序

    /// 从所有文件的行里算出一个周期的汇总。
    static func build(rows: [CostRow], period: CostPeriod, now: Date) -> CostSummary {
        var c = Calendar(identifier: .gregorian); c.timeZone = CostParse.zone
        let today = c.startOfDay(for: now)
        let first: Date
        switch period {
        case .week: first = c.date(byAdding: .day, value: -6, to: today) ?? today
        case .month: first = c.date(from: c.dateComponents([.year, .month], from: today)) ?? today
        }
        var days: [Int] = []
        var d = first
        while d <= today {
            days.append(CostParse.dayKey(d))
            guard let next = c.date(byAdding: .day, value: 1, to: d) else { break }
            d = next
        }
        let dayIndex = Dictionary(uniqueKeysWithValues: days.enumerated().map { ($1, $0) })

        var providers: [Provider] = []
        for p in CostProvider.allCases {
            var byModel: [String: (usd: Double, tokens: Int, requests: Int)] = [:]
            var daily = [Double](repeating: 0, count: days.count)
            for r in rows where r.provider == p {
                guard let i = dayIndex[r.day] else { continue }
                daily[i] += r.usd
                var m = byModel[r.model] ?? (0, 0, 0)
                m.usd += r.usd; m.tokens += r.tokens; m.requests += r.requests
                byModel[r.model] = m
            }
            var models: [Model] = []
            for (name, v) in byModel { models.append(Model(model: name, usd: v.usd, tokens: v.tokens, requests: v.requests)) }
            models.sort { a, b in
                if a.usd != b.usd { return a.usd > b.usd }
                return a.model < b.model
            }
            providers.append(Provider(provider: p, models: models, daily: daily))
        }
        return CostSummary(period: period, days: days, providers: providers)
    }
}

/// 今天、最近 7 天和再往前 7 天，三家加在一起。只用来拼 `SpendResult`，界面不直接读。
struct CostTotals: Equatable {
    var today = Spend()
    var last7 = Spend()       // 含今天的最近 7 天
    var prev7 = Spend()       // 再往前 7 天
    var day = 0           // 按哪一天（当前时区 yyyymmdd）算的
    /// 只在还是算它的那一天时才拿来显示；跨零点后、重算前返回 nil，不把昨天的数标成今天。
    func current(at now: Date) -> CostTotals? { day == CostParse.dayKey(now) ? self : nil }
    var weekChange: Double? { last7.change(from: prev7) }

    /// `unpriced` 是每天（yyyymmdd）缺价没算进去的请求数。
    static func build(rows: [CostRow], unpriced: [Int: Int], unread: Bool, now: Date) -> CostTotals {
        var c = Calendar(identifier: .gregorian); c.timeZone = CostParse.zone
        let today = c.startOfDay(for: now)
        func key(_ offset: Int) -> Int { CostParse.dayKey(c.date(byAdding: .day, value: offset, to: today) ?? today) }
        let todayKey = key(0), last7From = key(-6), prev7From = key(-13)
        var t = CostTotals()
        t.day = todayKey
        func add(_ s: Spend, on day: Int) {
            guard day <= todayKey else { return }
            if day == todayKey { t.today = t.today + s }
            if day >= last7From { t.last7 = t.last7 + s } else if day >= prev7From { t.prev7 = t.prev7 + s }
        }
        for r in rows { add(Spend(usd: r.usd), on: r.day) }
        for (day, count) in unpriced { add(Spend(unpriced: count), on: day) }
        t.today.unread = unread; t.last7.unread = unread; t.prev7.unread = unread
        return t
    }
}

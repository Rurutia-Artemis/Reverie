// reverie:logic 纯逻辑，单元测试会编进来，不许依赖 SwiftUI / AppKit。
import Foundation

enum QuotaProvider: String, Codable, CaseIterable {
    case claude
    case codex
    case antigravity
    case deepseek, zai, moonshot, kimi, minimax, alibaba, doubao, mimo, sub2api
    case siliconflow, openrouter, chatbox, tripo, zenmux
    case stepfun, longcat, qwencloud, traecn, qoder, workbuddy, manus
}

extension QuotaProvider {
    static let cliProviders: [Self] = [.claude, .codex, .antigravity]

    /// 本机命令行的名字。
    var cli: String {
        switch self { case .claude: return "claude"; case .codex: return "codex"; case .antigravity: return "agy"; default: return "" }
    }
    /// 登录用的参数（agy 没有单独的 login 子命令，直接打开它就会走登录）。
    var loginArgs: String {
        switch self { case .claude: return "auth login"; case .codex: return "login"; default: return "" }
    }
    var displayName: String {
        switch self {
        case .claude: return "Claude Code"
        case .codex: return "Codex"
        case .antigravity: return "Antigravity"
        default: return ExtraProviderCatalog.entries[self]?.name ?? rawValue
        }
    }
}

enum QuotaNumbers {
    static let firstReset = Date(timeIntervalSince1970: 946684800)
    static let lastReset = Date(timeIntervalSince1970: 4102444800)
    static let maxWindow: Double = 525_600

    static func reset(_ date: Date?) -> Date? {
        guard let date, date >= firstReset, date <= lastReset else { return nil }
        return date
    }

    static func window(_ minutes: Double?) -> Double? {
        guard let minutes, (1...maxWindow).contains(minutes) else { return nil }
        return minutes
    }

    static func minutes(_ seconds: TimeInterval) -> Int? {
        guard seconds.isFinite else { return nil }
        return Int(min(max(0, seconds / 60), lastReset.timeIntervalSince(firstReset) / 60))
    }

    static func percent(_ value: Double) -> Int {
        value.isFinite ? Int(min(100, max(0, value.rounded()))) : 0
    }

    static func labeledBalance(_ amount: Double, unit: String, locale: Locale = .current) -> String {
        let currency = ["CNY": "¥", "JPY": "¥", "USD": "$", "EUR": "€"][unit]
        let digits: ClosedRange<Int> = currency == nil ? 0...2 : 2...2
        let value = amount.formatted(.number.locale(locale).precision(.fractionLength(digits)))
        let text = (currency ?? "") + value
        return unit.isEmpty ? text : text + " " + unit
    }
}

enum QuotaValue: Equatable {
    case percent(usedPercent: Double, windowMinutes: Double?, resetsAt: Date?)
    case balance(amount: Double, unit: String)
}

struct QuotaItem: Equatable, Identifiable {
    let id: String
    let provider: QuotaProvider
    let title: String
    let value: QuotaValue
}

/// 某个来源这次没取到额度的原因。
enum QuotaProblem: Equatable {
    case cliMissing          // 本机没找到命令行
    case notLoggedIn         // 命令行没登录
    case extraCredential(ExtraCredentialProblem)
    case failed(String)      // 其它失败（超时、返回格式不对），原文写日志

    /// 登录、安装这类问题要用户动手，不会自己好。
    var needsUser: Bool {
        if case .extraCredential = self { return true }
        return self == .cliMissing || self == .notLoggedIn
    }
}

enum QuotaFetchResult: Equatable {
    case items([QuotaItem], plan: String?)     // plan：订阅档位，例如 Max / Pro / Plus
    case itemsWithoutPlan([QuotaItem])        // 已确认没有档位，不是本次取不到档位
    case problem(QuotaProblem)
}

struct QuotaSnapshot: Equatable {
    var items: [QuotaItem]
    var generatedAt: Date?
    var updatedAt: [QuotaProvider: Date]
    var problems: [QuotaProvider: QuotaProblem] = [:]
    var plans: [QuotaProvider: String] = [:]

    func excluding(_ providers: Set<QuotaProvider>) -> QuotaSnapshot {
        var next = self
        next.items.removeAll { providers.contains($0.provider) }
        for provider in providers {
            next.updatedAt[provider] = nil
            next.problems[provider] = nil
            next.plans[provider] = nil
        }
        next.generatedAt = next.updatedAt.values.max()
        return next
    }

    /// 并入一个来源这次的结果：取到了就整块换新；没取到就保留上一次的数据，只记下原因。
    func merging(_ provider: QuotaProvider, _ result: QuotaFetchResult, at now: Date) -> QuotaSnapshot {
        var next = self
        switch result {
        case .items(let fresh, _), .itemsWithoutPlan(let fresh):
            next.items = items.filter { $0.provider != provider } + fresh
            next.updatedAt[provider] = now
            next.generatedAt = max(generatedAt ?? now, now)
            next.problems[provider] = nil
            switch result {
            case .items(_, let plan?): next.plans[provider] = plan
            case .itemsWithoutPlan: next.plans[provider] = nil
            default: break
            }
        case .problem(let p):
            next.problems[provider] = p
        }
        return next
    }

    func isStale(_ provider: QuotaProvider, now: Date, after: TimeInterval = 600) -> Bool {
        guard let providerDate = updatedAt[provider],
              Self.isUsableTimestamp(providerDate, now: now, after: after),
              let generatedAt,
              Self.isUsableTimestamp(generatedAt, now: now, after: after) else {
            return true
        }
        return false
    }

    func minutesSinceUpdate(_ provider: QuotaProvider, now: Date) -> Int? {
        guard let date = updatedAt[provider] else { return nil }
        let elapsed = now.timeIntervalSince(date)
        guard elapsed.isFinite else { return nil }
        return QuotaNumbers.minutes(elapsed)
    }

    private static func isUsableTimestamp(_ timestamp: Date, now: Date, after: TimeInterval) -> Bool {
        let age = now.timeIntervalSince(timestamp)
        guard age.isFinite else { return false }
        return age >= -60 && age <= after
    }
}

/// 把命令行返回的 JSON 变成额度项。
/// - Claude：Claude Code 控制请求 `get_usage` 的回复（和 /usage 同一份数据）。
/// - Codex：`codex app-server` 的 `account/rateLimits/read` 结果。
/// - Antigravity：`agy usage --json` 的输出（只取 Gemini 模型组的 5 小时与每周）。
enum QuotaParse {
    static func claude(_ response: [String: Any]) -> QuotaFetchResult {
        guard response["rate_limits_available"] as? Bool == true,
              let limits = response["rate_limits"] as? [String: Any] else {
            return .problem(.notLoggedIn)
        }
        var out: [QuotaItem] = []
        func add(_ id: String, _ title: String, minutes: Double, _ window: Any?) {
            guard let w = window as? [String: Any],
                  let used = percentage(w["utilization"]),
                  !out.contains(where: { $0.id == id }) else { return }
            out.append(QuotaItem(id: id, provider: .claude, title: title,
                                 value: .percent(usedPercent: used, windowMinutes: minutes, resetsAt: date(w["resets_at"]))))
        }
        add("claude.fiveHour", L("5 小时", "5 hours"), minutes: 300, limits["five_hour"])
        add("claude.weekly", L("每周", "Weekly"), minutes: 10080, limits["seven_day"])
        // 按模型的每周额度（例如 Fable）；id 沿用 CodexBar 的写法，已选的显示项不用重选。
        for case let m as [String: Any] in (limits["model_scoped"] as? [Any] ?? []) {
            guard let name = (m["display_name"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines),
                  !name.isEmpty else { continue }
            add("claude.row.claude-weekly-scoped-" + slug(name), name + L(" 每周", " weekly"), minutes: 10080, m)
        }
        add("claude.row.claude-weekly-scoped-opus", L("Opus 每周", "Opus weekly"), minutes: 10080, limits["seven_day_opus"])
        add("claude.row.claude-weekly-scoped-sonnet", L("Sonnet 每周", "Sonnet weekly"), minutes: 10080, limits["seven_day_sonnet"])
        return .items(out, plan: planName(response["subscription_type"] as? String, tier: response["rate_limit_tier"] as? String))
    }

    static func codex(_ result: [String: Any]) -> QuotaFetchResult {
        var buckets: [(id: String, body: [String: Any])] = []
        if let main = result["rateLimits"] as? [String: Any] {
            buckets.append(((main["limitId"] as? String) ?? "codex", main))
        }
        if let byID = result["rateLimitsByLimitId"] as? [String: Any] {
            for (key, value) in byID.sorted(by: { $0.key < $1.key }) {
                guard let body = value as? [String: Any], !buckets.contains(where: { $0.id == key }) else { continue }
                buckets.append((key, body))
            }
        }
        guard !buckets.isEmpty else { return .problem(.failed("rateLimits 缺失")) }

        var out: [QuotaItem] = []
        for bucket in buckets {
            let isMain = bucket.id == "codex"
            for key in ["primary", "secondary"] {
                guard let w = bucket.body[key] as? [String: Any],
                      let minutes = QuotaNumbers.window(finite(w["windowDurationMins"])),
                      let used = percentage(w["usedPercent"]),
                      let kind = windowKind(provider: .codex, minutes: minutes) else { continue }
                let value = QuotaValue.percent(usedPercent: used, windowMinutes: minutes, resetsAt: date(w["resetsAt"]))
                let id: String, title: String
                if isMain {
                    (id, title) = kind
                } else {
                    let name = (bucket.body["limitName"] as? String).flatMap { $0.isEmpty ? nil : $0 } ?? bucket.id
                    id = "codex.row.\(slug(bucket.id))-\(Int(minutes.rounded()))"
                    title = "\(name) \(kind.title)"
                }
                guard !out.contains(where: { $0.id == id }) else { continue }
                out.append(QuotaItem(id: id, provider: .codex, title: title, value: value))
            }
        }
        if let credits = (result["rateLimits"] as? [String: Any])?["credits"] as? [String: Any],
           credits["hasCredits"] as? Bool == true,
           let balance = finite(credits["balance"]) ?? (credits["balance"] as? String).flatMap(Double.init) {
            out.append(QuotaItem(id: "codex.credits", provider: .codex, title: "Credits", value: .balance(amount: balance, unit: L("余额", "Balance"))))
        }
        // 额度重置券（rateLimitResetCredits.availableCount）：有才显示，0 张就不出这一项。
        if let resets = result["rateLimitResetCredits"] as? [String: Any],
           let count = finite(resets["availableCount"]), count > 0 {
            out.append(QuotaItem(id: "codex.resets", provider: .codex, title: L("重置", "Resets"), value: .balance(amount: count, unit: L("可用次数", "Available"))))
        }
        return .items(out, plan: planName((result["rateLimits"] as? [String: Any])?["planType"] as? String))
    }

    /// `agy usage --json`：`command.data.groups[]`，每组 `buckets[]` 带 `window`（5h / weekly）、`remaining_fraction`、`reset_time`。
    /// 只取 Gemini 模型组；「Claude and GPT models」组主人不看。重置时间是 1970 年的当作没有。
    static func antigravity(_ response: [String: Any]) -> QuotaFetchResult {
        guard (response["status"] as? String)?.uppercased() == "SUCCESS" else {
            return .problem(.failed("agy usage 返回 \(response["status"] as? String ?? "空")"))
        }
        let data = (response["command"] as? [String: Any])?["data"] as? [String: Any] ?? [:]
        let groups = data["groups"] as? [Any] ?? []
        guard let gemini = groups.compactMap({ $0 as? [String: Any] }).first(where: { g in
            ((g["name"] as? String) ?? "").lowercased().contains("gemini")
                || ((g["buckets"] as? [Any]) ?? []).contains { (($0 as? [String: Any])?["id"] as? String)?.hasPrefix("gemini") == true }
        }) else { return .problem(.failed("agy usage 没有 Gemini 组")) }
        var out: [QuotaItem] = []
        for case let b as [String: Any] in (gemini["buckets"] as? [Any] ?? []) {
            guard let fraction = finite(b["remaining_fraction"]) else { continue }
            let minutes: Double
            switch (b["window"] as? String ?? "").lowercased() {
            case "5h": minutes = 300
            case "weekly": minutes = 10080
            default: continue
            }
            guard let kind = windowKind(provider: .antigravity, minutes: minutes), !out.contains(where: { $0.id == kind.id }) else { continue }
            let used = min(100, max(0, (1 - fraction) * 100))
            let reset = date(b["reset_time"]).flatMap { $0.timeIntervalSince1970 > 86_400 ? $0 : nil }
            out.append(QuotaItem(id: kind.id, provider: .antigravity, title: kind.title,
                                 value: .percent(usedPercent: used, windowMinutes: minutes, resetsAt: reset)))
        }
        guard !out.isEmpty else { return .problem(.failed("agy usage 没有额度项")) }
        // 5 小时排在每周前面，和另外两个来源一致。
        out.sort { a, _ in a.id.hasSuffix(".fiveHour") }
        let candidates = [response["plan_tier"]] + ["plan_tier", "plan", "tier", "user_tier"].map { data[$0] }
        for candidate in candidates {
            if let plan = antigravityPlan(candidate as? String) { return .items(out, plan: plan) }
            guard let fields = candidate as? [String: Any] else { continue }
            for key in ["name", "tier_display_name", "id"] {
                if let plan = antigravityPlan(fields[key] as? String) { return .items(out, plan: plan) }
            }
        }
        return .items(out, plan: nil)
    }

    static func antigravityPlan(_ raw: String?) -> String? {
        guard let raw = raw?.trimmingCharacters(in: .whitespacesAndNewlines), !raw.isEmpty else { return nil }
        let words = raw.lowercased().split { !$0.isLetter && !$0.isNumber }
        let known = ["ultra", "enterprise", "business", "team", "max", "pro", "plus", "edu", "free"]
        if let match = known.first(where: { words.contains(Substring($0)) }) { return planName(match) }
        return raw.count <= 24 ? planName(raw) : nil
    }

    /// 订阅档位显示名：max → Max，plus → Plus；命令行报告倍数时一并显示。
    static func planName(_ raw: String?, tier: String? = nil) -> String? {
        guard let raw = raw?.trimmingCharacters(in: .whitespacesAndNewlines).lowercased(), !raw.isEmpty else { return nil }
        let known = ["max": "Max", "pro": "Pro", "plus": "Plus", "team": "Team", "enterprise": "Enterprise", "business": "Business", "free": "Free", "edu": "Edu", "ultra": "Ultra"]
        let name = known[raw] ?? (raw.prefix(1).uppercased() + raw.dropFirst())
        if let x = tierSuffix(tier) {
            // Claude 的 Max 20x 已改名 Ultra（主人 2026-12-13 确认）。
            return name == "Max" && x == "20x" ? "Ultra" : name + " " + x
        }
        return name
    }

    /// default_claude_max_20x → 20x；没有倍数的档位返回 nil。
    static func tierSuffix(_ tier: String?) -> String? {
        guard let tier = tier?.lowercased(), let r = tier.range(of: #"(\d+)x$"#, options: .regularExpression) else { return nil }
        return String(tier[r])
    }

    static func windowKind(provider: QuotaProvider, minutes: Double) -> (id: String, title: String)? {
        guard QuotaNumbers.window(minutes) != nil else { return nil }
        if (240...360).contains(minutes) {
            return ("\(provider.rawValue).fiveHour", L("5 小时", "5 hours"))
        }
        if (9000...12000).contains(minutes) {
            return ("\(provider.rawValue).weekly", L("每周", "Weekly"))
        }

        let rounded = Int(minutes.rounded())
        guard rounded > 0 else { return nil }
        let title: String
        if rounded % 1440 == 0 {
            title = L("\(rounded / 1440) 天", "\(rounded / 1440) days")
        } else if rounded % 60 == 0 {
            title = L("\(rounded / 60) 小时", "\(rounded / 60) hours")
        } else {
            title = L("\(rounded) 分钟", "\(rounded) min")
        }
        return ("\(provider.rawValue).window.\(rounded)", title)
    }

    /// 小写，字母数字以外的连续字符合成一个「-」。
    static func slug(_ value: String) -> String {
        var result = ""
        var lastWasDash = false
        for scalar in value.lowercased().unicodeScalars {
            if CharacterSet.alphanumerics.contains(scalar) {
                result.unicodeScalars.append(scalar)
                lastWasDash = false
            } else if !lastWasDash {
                result.append("-")
                lastWasDash = true
            }
        }
        return result.trimmingCharacters(in: CharacterSet(charactersIn: "-"))
    }

    static func finite(_ value: Any?) -> Double? {
        guard let number = value as? NSNumber,
              String(cString: number.objCType) != "c" else { return nil }
        let parsed = number.doubleValue
        return parsed.isFinite ? parsed : nil
    }

    static func percentage(_ value: Any?) -> Double? {
        guard let parsed = finite(value) else { return nil }
        return min(100, max(0, parsed))
    }

    static func date(_ value: Any?) -> Date? {
        if let numeric = finite(value) {
            let seconds = numeric < 1_000_000_000_000 ? numeric : numeric / 1000
            guard seconds.isFinite else { return nil }
            return QuotaNumbers.reset(Date(timeIntervalSince1970: seconds))
        }
        guard let string = value as? String else { return nil }

        let fractional = ISO8601DateFormatter()
        fractional.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        if let parsed = fractional.date(from: string) { return QuotaNumbers.reset(parsed) }

        let standard = ISO8601DateFormatter()
        standard.formatOptions = [.withInternetDateTime]
        return QuotaNumbers.reset(standard.date(from: string))
    }
}

struct QuotaPace: Equatable {
    let expectedRemainingPercent: Double
    let isFast: Bool
}

extension QuotaItem {
    func pace(now: Date) -> QuotaPace? {
        guard case let .percent(usedPercent, windowMinutes, resetsAt) = value,
              let windowMinutes = QuotaNumbers.window(windowMinutes),
              let resetsAt = QuotaNumbers.reset(resetsAt) else {
            return nil
        }
        let remainingMinutes = resetsAt.timeIntervalSince(now) / 60
        guard remainingMinutes.isFinite else { return nil }
        let expectedRemaining = min(100, max(0, remainingMinutes / windowMinutes * 100))
        let actualRemaining = 100 - usedPercent
        return QuotaPace(
            expectedRemainingPercent: expectedRemaining,
            isFast: expectedRemaining - actualRemaining > 5
        )
    }

    var remainingPercent: Double? {
        guard case let .percent(usedPercent, _, _) = value else { return nil }
        return 100 - usedPercent
    }
}

enum QuotaSelection {
    /// 每个来源最多显示 4 项；总数不设上限。
    static let perProvider = 4
    static func provider(_ id: String) -> String { id.split(separator: ".").first.map(String.init) ?? "" }
    static func count(of provider: String, in selected: [String]) -> Int { selected.filter { Self.provider($0) == provider }.count }
    static let defaultIDs = ["claude.fiveHour", "claude.weekly", "codex.fiveHour", "codex.weekly", "antigravity.fiveHour", "antigravity.weekly"]

    static func mergeSeen(_ seen: [String], with items: [QuotaItem]) -> [String] {
        var merged = seen
        var known = Set(seen)
        for item in items where known.insert(item.id).inserted {
            merged.append(item.id)
        }
        return merged
    }

    /// 第一次见到某个来源的项（例如新接入的 Antigravity）：这个来源原来一项都没选，就把它的新项自动加进显示项（每个来源不超过 4 项）。
    static func autoSelectingNewProviders(_ selected: [String], seen: [String], items: [QuotaItem]) -> [String] {
        let seenSet = Set(seen)
        let selectedProviders = Set(selected.map(provider))
        var out = selected
        for item in items where !seenSet.contains(item.id) && !selectedProviders.contains(item.provider.rawValue) && !out.contains(item.id) {
            guard count(of: item.provider.rawValue, in: out) < perProvider else { continue }
            if QuotaProvider.cliProviders.contains(item.provider), case .balance = item.value { continue }
            out.append(item.id)
        }
        return out
    }

    static func toggling(_ id: String, in selected: [String]) -> [String]? {
        if selected.contains(id) {
            return selected.filter { $0 != id }
        }
        guard count(of: provider(id), in: selected) < perProvider else { return nil }
        return selected + [id]
    }

    static func slots(selected: [String], items: [QuotaItem]) -> [(id: String, item: QuotaItem?)] {
        selected.map { id in
            (id: id, item: items.first(where: { $0.id == id }))
        }
    }
}

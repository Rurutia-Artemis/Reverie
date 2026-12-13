// reverie:logic
import CoreFoundation
import Foundation

// 协议参考 steipete/CodexBar v0.86.0（MIT），版权归 Peter Steinberger。
/*
MIT License

Copyright (c) 2026 Peter Steinberger

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
*/
struct ExtraProvider: Identifiable {
    enum Input: Equatable { case key, regionalKey, urlAndKey, web, regionalWeb, accessKeyPair }

    let id: QuotaProvider
    let name: String
    let input: Input
    var acceptsWeb = false

    var hasRegion: Bool { input == .regionalKey || input == .regionalWeb }
}

enum ExtraProviderCatalog {
    static let all: [ExtraProvider] = [
        .init(id: .deepseek, name: "DeepSeek", input: .key),
        .init(id: .zai, name: "智谱 GLM", input: .regionalKey),
        .init(id: .moonshot, name: "Moonshot", input: .regionalKey),
        .init(id: .kimi, name: "Kimi Code", input: .regionalKey, acceptsWeb: true),
        .init(id: .minimax, name: "MiniMax", input: .regionalKey, acceptsWeb: true),
        .init(id: .alibaba, name: "阿里云百炼", input: .regionalKey, acceptsWeb: true),
        .init(id: .doubao, name: "火山方舟", input: .accessKeyPair),
        .init(id: .mimo, name: "小米 MiMo", input: .regionalKey),
        .init(id: .sub2api, name: "Sub2API", input: .urlAndKey),
        .init(id: .siliconflow, name: "硅基流动", input: .regionalKey, acceptsWeb: true),
        .init(id: .openrouter, name: "OpenRouter", input: .key),
        .init(id: .chatbox, name: "Chatbox AI", input: .key),
        .init(id: .tripo, name: "Tripo 3D", input: .key),
        .init(id: .zenmux, name: "ZenMux", input: .key),
        .init(id: .stepfun, name: "阶跃星辰", input: .web),
        .init(id: .longcat, name: "美团 LongCat", input: .web),
        .init(id: .qwencloud, name: "Qwen Cloud", input: .web),
        .init(id: .traecn, name: "Trae 中国版", input: .web),
        .init(id: .qoder, name: "Qoder", input: .regionalWeb),
        .init(id: .workbuddy, name: "腾讯 WorkBuddy", input: .web),
        .init(id: .manus, name: "Manus", input: .web),
    ]
    static let entries = Dictionary(uniqueKeysWithValues: all.map { ($0.id, $0) })
}

enum ExtraCredentialProblem: String, Error, Equatable {
    case missing, rejected, keychain, invalidURL, siliconFlowRetired, doubaoAccessKeys

    var message: String {
        switch self {
        case .missing: return L("请在设置的账号页填写凭证", "Enter credentials in Accounts settings")
        case .rejected: return L("凭证已失效或无权查账，请在设置中检查", "Credentials expired or lack billing access; check Settings")
        case .keychain: return L("读不到 Reverie 钥匙串凭证", "Could not read Reverie’s Keychain credentials")
        case .invalidURL: return L("请填 HTTPS 网址，或本机回环 HTTP 网址", "Enter an HTTPS URL or a local loopback HTTP URL")
        case .siliconFlowRetired: return L("硅基流动国内站已停用密钥查账，请改填网页 Cookie", "SiliconFlow China no longer supports API-key balance queries. Enter a web Cookie instead.")
        case .doubaoAccessKeys: return L("方舟推理密钥不能查套餐，请填火山引擎 AccessKey ID 和 Secret Access Key", "Ark inference keys cannot read plan limits. Enter a Volcengine AccessKey ID and Secret Access Key.")
        }
    }
}

enum ExtraAPIError: Error, Equatable {
    case credential(ExtraCredentialProblem)
    case http(Int)
    case malformed, timedOut, network, noPlan

    var problem: QuotaProblem {
        switch self {
        case .credential(let reason): return .extraCredential(reason)
        case .http(let status): return .failed("HTTP \(status)")
        case .malformed: return .failed(L("服务返回的额度格式无法识别", "Unrecognized usage response"))
        case .timedOut: return .failed(L("读取超时", "Request timed out"))
        case .network: return .failed(L("无法连接服务", "Could not connect to provider"))
        case .noPlan: return .failed(L("没有可读取的套餐额度", "No readable plan quota"))
        }
    }
}

enum ExtraProviderParse {
    typealias JSON = [String: Any]

    static func check(_ status: Int) throws {
        if status == 401 || status == 403 { throw ExtraAPIError.credential(.rejected) }
        guard (200..<300).contains(status) else { throw ExtraAPIError.http(status) }
    }

    static func object(_ data: Data) throws -> JSON {
        guard let root = (try? JSONSerialization.jsonObject(with: data)) as? JSON else { throw ExtraAPIError.malformed }
        return root
    }

    static func number(_ value: Any?) -> Double? {
        if let number = value as? NSNumber, CFGetTypeID(number) != CFBooleanGetTypeID(), number.doubleValue.isFinite {
            return number.doubleValue
        }
        if let string = value as? String, let number = Double(string), number.isFinite { return number }
        return nil
    }

    private static func date(_ value: Any?) -> Date? {
        if let seconds = number(value), seconds > 0, seconds < 10_000_000_000_000 {
            return QuotaNumbers.reset(Date(timeIntervalSince1970: seconds >= 10_000_000_000 ? seconds / 1000 : seconds))
        }
        guard let value = value as? String else { return nil }
        let formatter = ISO8601DateFormatter()
        if let parsed = formatter.date(from: value) { return QuotaNumbers.reset(parsed) }
        formatter.formatOptions.insert(.withFractionalSeconds)
        if let parsed = formatter.date(from: value) { return QuotaNumbers.reset(parsed) }
        guard value.count == 19, value[value.index(value.startIndex, offsetBy: 10)] == " " else { return nil }
        formatter.formatOptions = [.withInternetDateTime]
        return QuotaNumbers.reset(formatter.date(from: value.replacingOccurrences(of: " ", with: "T") + "Z"))
    }

    static func nested(_ keys: [String], in value: Any?) -> Any? {
        if let object = value as? JSON {
            for key in keys where object[key] != nil { return object[key] }
            for child in object.values {
                if let found = nested(keys, in: child) { return found }
            }
        } else if let values = value as? [Any] {
            for child in values {
                if let found = nested(keys, in: child) { return found }
            }
        } else if let string = value as? String, let start = string.first, start == "{" || start == "[",
                  let json = try? JSONSerialization.jsonObject(with: Data(string.utf8)) {
            return nested(keys, in: json)
        }
        return nil
    }

    static func token(_ value: Any?) throws -> String {
        guard let token = ProviderCredential.headerValue(value as? String) else { throw ExtraAPIError.credential(.rejected) }
        return token
    }

    static func claims(_ token: String) -> JSON {
        let segments = token.split(separator: ".")
        guard segments.count >= 3 else { return [:] }
        var payload = segments[1].replacingOccurrences(of: "-", with: "+").replacingOccurrences(of: "_", with: "/")
        payload += String(repeating: "=", count: (4 - payload.count % 4) % 4)
        return Data(base64Encoded: payload).flatMap { try? object($0) } ?? [:]
    }

    private static let credits = "Credits"

    private static func balance(_ provider: QuotaProvider, _ amount: Double, _ unit: String, id: String = "balance") -> QuotaItem {
        QuotaItem(id: "\(provider.rawValue).\(id)", provider: provider, title: L("余额", "Balance"),
                  value: .balance(amount: amount, unit: unit))
    }

    private static func window(_ provider: QuotaProvider, _ id: String, _ used: Double, _ minutes: Double? = nil,
                               reset: Date? = nil, title: String? = nil) -> QuotaItem {
        let minutes = QuotaNumbers.window(minutes)
        let kind = minutes.flatMap { QuotaParse.windowKind(provider: provider, minutes: $0) }
        return QuotaItem(id: kind?.id ?? "\(provider.rawValue).\(id)", provider: provider,
                         title: title ?? kind?.title ?? L("额度", "Quota"),
                         value: .percent(usedPercent: min(100, max(0, used)), windowMinutes: minutes, resetsAt: QuotaNumbers.reset(reset)))
    }

    private static func ratio(_ used: Double, _ total: Double) -> Double {
        total > 0 ? min(total, max(0, used)) / total * 100 : 0
    }

    static func result(_ items: [QuotaItem]) throws -> QuotaFetchResult {
        guard !items.isEmpty else { throw ExtraAPIError.noPlan }
        // 现有额度卡会把整数金额转换成 Int。坏响应不能让额度页崩溃。
        let valid = items.allSatisfy { item in
            switch item.value {
            case .balance(let amount, _): return amount.isFinite && Int(exactly: amount.rounded()) != nil
            case .percent(let used, let minutes, _): return used.isFinite && (minutes?.isFinite ?? true)
            }
        }
        guard valid else { throw ExtraAPIError.malformed }
        var seen = Set<String>()
        return .items(items.filter { seen.insert($0.id).inserted }, plan: nil)
    }

    static func deepseek(_ root: JSON) throws -> [QuotaItem] {
        guard let entries = root["balance_infos"] as? [JSON] else { throw ExtraAPIError.malformed }
        let balances = entries.compactMap { entry -> QuotaItem? in
            guard let amount = number(entry["total_balance"]), let unit = entry["currency"] as? String,
                  ["CNY", "USD"].contains(unit) else { return nil }
            return balance(.deepseek, amount, unit, id: unit == "CNY" ? "balance" : "balanceUSD")
        }
        return balances.sorted { $0.id < $1.id }
    }

    static func zai(_ root: JSON, domestic: Bool) throws -> [QuotaItem] {
        if domestic, root["success"] as? Bool == false, number(root["code"]) == 500,
           root["msg"] as? String == "当前用户不存在coding plan" { return [] }
        guard root["success"] as? Bool == true, number(root["code"]) == 200,
              let data = root["data"] as? JSON, let limits = data["limits"] as? [JSON] else { throw ExtraAPIError.malformed }
        let multipliers: [Double: Double] = [1: 1440, 3: 60, 5: 1, 6: 10080]
        return limits.enumerated().compactMap { index, limit in
            guard let type = limit["type"] as? String, ["CREDIT_LIMIT", "TOKENS_LIMIT", "TIME_LIMIT"].contains(type),
                  let percent = number(limit["percentage"]) else { return nil }
            let used: Double
            if let total = number(limit["usage"]), total > 0 {
                let current = number(limit["currentValue"])
                let byRemaining = number(limit["remaining"]).map { total - $0 }
                used = (current ?? byRemaining).map { ratio(max($0, byRemaining ?? $0), total) } ?? percent
            } else { used = percent }
            let minutes = number(limit["unit"]).flatMap { multipliers[$0] }.flatMap { multiplier in
                number(limit["number"]).map { $0 * multiplier }
            }
            if type == "TIME_LIMIT" {
                return window(.zai, "timeLimit", used, reset: date(limit["nextResetTime"]), title: L("额外额度", "Additional quota"))
            }
            return window(.zai, "quota\(index)", used, minutes, reset: date(limit["nextResetTime"]))
        }
    }

    static func zaiBalance(_ root: JSON) throws -> QuotaItem {
        guard root["success"] as? Bool == true, let data = root["data"] as? JSON,
              let amount = number(data["availableBalance"]) ?? number(data["balance"]) else { throw ExtraAPIError.malformed }
        return balance(.zai, amount, "CNY")
    }

    static func moonshot(_ root: JSON, domestic: Bool) throws -> [QuotaItem] {
        guard let data = root["data"] as? JSON, let amount = number(data["available_balance"]),
              number(root["code"]) == 0, root["status"] as? Bool == true else { throw ExtraAPIError.malformed }
        return [balance(.moonshot, amount, domestic ? "CNY" : "USD")]
    }

    static func kimi(_ root: JSON) throws -> [QuotaItem] {
        if let pools = root["usages"] as? JSON {
            return [("limit_5h", 300.0), ("limit_7d", 10080.0), ("limit_month_total", 43200.0)].compactMap { key, minutes in
                guard let pool = pools[key] as? JSON, let used = number(pool["used_ratio"]), used >= 0 else { return nil }
                return window(.kimi, key, used * 100, minutes, reset: date(pool["reset_time"]))
            }
        }
        let scope = (root["usages"] as? [JSON])?.first { $0["scope"] as? String == "FEATURE_CODING" } ?? root
        let windows = (scope["limits"] as? [JSON] ?? []).compactMap { limit -> QuotaItem? in
            guard let period = limit["window"] as? JSON, let detail = limit["detail"] as? JSON,
                  let duration = number(period["duration"]), let unit = period["timeUnit"] as? String,
                  let multiplier = ["TIME_UNIT_MINUTE": 1.0, "TIME_UNIT_HOUR": 60, "TIME_UNIT_DAY": 1440][unit] else { return nil }
            return kimiCounter(detail, minutes: duration * multiplier)
        }
        let weekly = (scope["detail"] ?? scope["usage"]) as? JSON
        return windows + (weekly.flatMap { kimiCounter($0, minutes: 10080) }.map { [$0] } ?? [])
    }

    private static func kimiCounter(_ detail: JSON, minutes: Double) -> QuotaItem? {
        guard let total = number(detail["limit"]), total > 0,
              let used = number(detail["used"]) ?? number(detail["remaining"]).map({ total - $0 }) else { return nil }
        let reset = detail["resetTime"] ?? detail["resetAt"] ?? detail["reset_time"] ?? detail["reset_at"]
        return window(.kimi, "quota", ratio(used, total), minutes, reset: date(reset))
    }

    static func minimax(_ root: JSON, now: Date) throws -> [QuotaItem] {
        try checkMiniMax(root)
        let payload = root["data"] as? JSON ?? root
        let models = (payload["model_remains"] ?? payload["modelRemains"]) as? [JSON] ?? []
        let textModels = models.filter { model in
            let name = (model["model_name"] as? String ?? "").lowercased()
            return name.hasPrefix("minimax-m") || name.contains("text") || name.contains("abab")
        }
        var items: [QuotaItem] = []
        for model in textModels.isEmpty ? Array(models.prefix(1)) : textModels {
            for (prefix, minutes, end, remains) in [
                ("current_interval_", 300.0, "end_time", "remains_time"),
                ("current_weekly_", 10080.0, "weekly_end_time", "weekly_remains_time"),
            ] {
                let total = number(model[prefix + "total_count"])
                func percentField(_ field: String) -> Double? {
                    let value = model[prefix + field]
                    if let text = value as? String, text.hasSuffix("%") { return number(String(text.dropLast())) }
                    return number(value)
                }
                let reported = percentField("remaining_percent").map { 100 - $0 }
                let percent: Double?
                if let reported { percent = reported }
                else if let used = percentField("used_percent") {
                    let scale = percentField("total_percent") ?? 100
                    percent = scale >= 0 ? ratio(used, scale == 0 ? 100 : scale) : nil
                } else if let total, total > 0, let remaining = number(model[prefix + "usage_count"]) {
                    percent = ratio(total - remaining, total)
                } else { percent = nil }
                guard let percent else { continue }
                let reset = date(model[end]) ?? number(model[remains]).flatMap { value in
                    value > 0 ? now.addingTimeInterval(value > 1_000_000 ? value / 1000 : value) : nil
                }
                items.append(window(.minimax, "prompts", percent, minutes, reset: reset))
            }
        }
        for key in ["points_balance", "pointsBalance", "point_balance", "credits_balance", "creditsBalance", "credit_balance", "balance"] {
            if let amount = number(payload[key]) {
                items.append(balance(.minimax, amount, credits))
                break
            }
        }
        return items
    }

    static func miniMaxWallet(_ root: JSON, domestic: Bool) throws -> [QuotaItem] {
        try checkMiniMax(root)
        guard let amount = number(root["available_amount"]) else { throw ExtraAPIError.malformed }
        return [balance(.minimax, amount, domestic ? "CNY" : "USD")]
    }

    private static func checkMiniMax(_ root: JSON) throws {
        let envelope = (root["base_resp"] ?? root["baseResp"]) as? JSON
        guard let status = number(envelope?["status_code"]), status != 0 else { return }
        if [1004, 2049, 401, 403].contains(status) { throw ExtraAPIError.credential(.rejected) }
        if [1002, 1013].contains(status) { throw ExtraAPIError.http(429) }
        throw ExtraAPIError.malformed
    }

    static func alibaba(_ root: JSON) throws -> [QuotaItem] {
        if let code = nested(["code", "Code"], in: root) as? String,
           ["InvalidLogin", "NotLogin", "InvalidApiKey", "InvalidAccessKeyId", "Unauthorized"].contains(code) {
            throw ExtraAPIError.credential(.rejected)
        }
        let quota = nested(["codingPlanQuotaInfo", "coding_plan_quota_info"], in: root) as? JSON ?? root
        return [
            (["per5Hour", "perFiveHour"], 300.0),
            (["perWeek"], 10080.0),
            (["perBillMonth", "perMonth"], 43200.0),
        ].compactMap { prefixes, minutes in
            let search: (String) -> Any? = { suffix in nested(prefixes.map { $0 + suffix }, in: quota) }
            guard let used = number(search("UsedQuota")), let total = number(search("TotalQuota")), total > 0 else { return nil }
            return window(.alibaba, "quota", ratio(used, total), minutes, reset: date(search("QuotaNextRefreshTime")))
        }
    }

    static func doubao(_ root: JSON) throws -> [QuotaItem] {
        let response = root["ResponseMetadata"] as? JSON
        if let error = response?["Error"] as? JSON, let code = (error["Code"] as? String)?.lowercased() {
            if ["accessdenied", "invalidaccesskey", "signaturedoesnotmatch", "unauthorized"].contains(where: code.hasPrefix) {
                throw ExtraAPIError.credential(.rejected)
            }
            throw ExtraAPIError.malformed
        }
        guard let result = root["Result"] as? JSON, let windows = result["QuotaUsage"] as? [JSON] else { throw ExtraAPIError.malformed }
        return windows.compactMap { quota in
            guard let level = (quota["Level"] as? String)?.lowercased(), let used = number(quota["Percent"]),
                  let minutes = ["session": 300.0, "5-hour": 300, "five_hour": 300, "5h": 300, "week": 10080,
                                 "weekly": 10080, "monthly": 43200, "month": 43200][level] else { return nil }
            return window(.doubao, "quota", used, minutes, reset: date(quota["ResetTimestamp"]))
        }
    }

    static func mimo(_ root: JSON) throws -> [QuotaItem] {
        guard root["object"] as? String == "token_plan", let quota = root["quota"] as? JSON,
              let total = number(quota["total_credits"]), total >= 0, let used = number(quota["used_credits"]), used >= 0 else {
            throw ExtraAPIError.malformed
        }
        let remaining = max(0, total - used)
        if let reported = number(quota["remaining_credits"]), reported != remaining { throw ExtraAPIError.malformed }
        var items = [balance(.mimo, remaining, credits)]
        if total > 0 {
            let period = root["period"] as? JSON
            let end = date(period?["end_at"])
            let minutes = date(period?["start_at"]).flatMap { start in end.map { $0.timeIntervalSince(start) / 60 } }
            items.insert(window(.mimo, "quota", ratio(used, total), minutes, reset: end), at: 0)
        }
        return items
    }

    static func sub2api(_ root: JSON) throws -> [QuotaItem] {
        if root["isValid"] as? Bool == false { throw ExtraAPIError.credential(.rejected) }
        let quota = root["quota"] as? JSON
        let unit = ((root["unit"] ?? quota?["unit"]) as? String)?.uppercased() ?? "USD"
        let currency = ["USD", "CNY", "EUR", "JPY"].contains(unit) ? unit : L("额度", "Quota")
        var items: [QuotaItem] = []
        if let amount = number(root["balance"] ?? root["remaining"] ?? quota?["remaining"]) {
            items.append(balance(.sub2api, amount, currency))
        }
        if let subscription = root["subscription"] as? JSON {
            for (key, minutes) in [("daily", 1440.0), ("weekly", 10080.0), ("monthly", 43200.0)] {
                guard let total = number(subscription[key + "_limit_usd"]), total > 0 else { continue }
                let used = number(subscription[key + "_usage_usd"]) ?? 0
                items.append(window(.sub2api, key, ratio(used, total), minutes))
            }
        } else if let used = number(quota?["used"]), let total = number(quota?["limit"]), total > 0 {
            items.append(window(.sub2api, "quota", ratio(used, total)))
        }
        for limit in root["rate_limits"] as? [JSON] ?? [] {
            guard let period = limit["window"] as? String, let minutes = ["5h": 300.0, "1d": 1440, "7d": 10080][period],
                  let used = number(limit["used"]), let total = number(limit["limit"]), total > 0 else { continue }
            items.append(window(.sub2api, "rateLimit", ratio(used, total), minutes, reset: date(limit["reset_at"])))
        }
        return items
    }

    static func oneAPI(_ subscription: JSON, _ usage: JSON) throws -> [QuotaItem] {
        guard let limit = number(subscription["hard_limit_usd"]), let cents = number(usage["total_usage"]),
              limit >= 0, cents >= 0 else { throw ExtraAPIError.malformed }
        // OneAPI/NewAPI keeps the OpenAI field names even when a site displays CNY or token counts.
        // Both responses still use the same unit; total_usage is scaled by 100.
        guard limit < 100_000_000 else { throw ExtraAPIError.noPlan } // 标准无上限标记，不显示为一笔巨额余额。
        return [balance(.sub2api, max(0, limit - cents / 100), L("额度", "Quota"))]
    }

    static func siliconFlow(_ root: JSON, status: Int, domestic: Bool, web: Bool = false) throws -> [QuotaItem] {
        let code = number(root["code"])
        if domestic && !web && (status == 410 || code == 20092) { throw ExtraAPIError.credential(.siliconFlowRetired) }
        try check(status)
        if code == 30014 { throw ExtraAPIError.credential(.rejected) }
        guard code == 20000, let data = root["data"] as? JSON else { throw ExtraAPIError.malformed }
        if web {
            let financial = data["financialInfo"] as? JSON
            guard let digits = financial?["balance"] as? String,
                  digits.range(of: #"^-?\d{1,30}$"#, options: .regularExpression) != nil,
                  let amount = number(digits) else { throw ExtraAPIError.malformed }
            return [balance(.siliconflow, amount / 1e12, "CNY")]
        }
        guard root["status"] as? Bool == true, let amount = number(data["totalBalance"]) else { throw ExtraAPIError.malformed }
        return [balance(.siliconflow, amount, domestic ? "CNY" : "USD")]
    }

    static func openRouter(_ root: JSON) throws -> [QuotaItem] {
        guard let data = root["data"] as? JSON, let total = number(data["total_credits"]),
              let used = number(data["total_usage"]) else { throw ExtraAPIError.malformed }
        return [balance(.openrouter, max(0, total - used), "USD")]
    }

    static func chatbox(_ root: JSON, now: Date) throws -> [QuotaItem] {
        guard let data = root["data"] as? JSON else { throw ExtraAPIError.malformed }
        let plan = (data["unified_token_usage_details"] as? [JSON])?.first { $0["type"] as? String == "plan" }
        let expiry = date(data["token_expire_time"] ?? data["expires_at"])
        let active = (data["status"] as? String ?? "active") == "active" && (expiry.map { $0 > now } ?? true)
        let used = number(plan?["token_usage"] ?? data["unified_token_usage"])
        let total = number(plan?["token_limit"] ?? data["unified_token_limit"])
        var items: [QuotaItem] = []
        if active, let total, let used, total > 0 {
            items.append(window(.chatbox, "quota", ratio(used, total), reset: date(data["token_next_refresh_time"])))
        }
        let rewards = data["aggregated_reward_details"] as? JSON
        if let total = number(rewards?["token_limit"]), let used = number(rewards?["token_usage"]) {
            items.append(balance(.chatbox, max(0, total - used), credits, id: "rewards"))
        }
        if let total = number(data["expansion_pack_limit"]), let used = number(data["expansion_pack_usage"]), total > 0 {
            items.append(window(.chatbox, "topUp", ratio(used, total), title: L("加购额度", "Top-up credits")))
        }
        return items
    }

    static func tripo(_ root: JSON) throws -> [QuotaItem] {
        guard number(root["code"]) == 0, let data = root["data"] as? JSON,
              let amount = number(data["balance"]), amount >= 0 else { throw ExtraAPIError.malformed }
        return [balance(.tripo, amount, credits)]
    }

    static func zenmux(_ root: JSON) throws -> [QuotaItem] {
        let data = try zenmuxPayload(root)
        return [("quota_5_hour", 300.0), ("quota_7_day", 10080.0)].compactMap { key, minutes in
            guard let quota = data[key] as? JSON, let used = number(quota["usage_percentage"]) else { return nil }
            return window(.zenmux, key, used * 100, minutes, reset: date(quota["resets_at"]))
        }
    }

    static func zenmuxBalance(_ root: JSON) throws -> [QuotaItem] {
        let data = try zenmuxPayload(root)
        guard let amount = number(data["total_credits"]) else { throw ExtraAPIError.malformed }
        return [balance(.zenmux, amount, "USD")]
    }

    private static func zenmuxPayload(_ root: JSON) throws -> JSON {
        guard root["success"] as? Bool == true, let data = root["data"] as? JSON else { throw ExtraAPIError.malformed }
        return data
    }

    static func stepfun(_ root: JSON) throws -> [QuotaItem] {
        guard number(root["status"]) == 1 else {
            if number(root["code"]) == 401 || number(root["code"]) == 403 ||
                ["message", "desc"].contains(where: { (root[$0] as? String)?.lowercased().contains("auth failed") == true }) {
                throw ExtraAPIError.credential(.rejected)
            }
            throw ExtraAPIError.malformed
        }
        let rows = [("five_hour", 300.0), ("weekly", 10080.0)].compactMap { key, minutes -> QuotaItem? in
            guard let left = number(root[key + "_usage_left_rate"]) else { return nil }
            return window(.stepfun, key, (1 - left) * 100, minutes, reset: date(root[key + "_usage_reset_time"]))
        }
        let hasLiveWindow = ["five_hour", "weekly"].contains { date(root[$0 + "_usage_reset_time"]) != nil }
        if !hasLiveWindow, let credit = root["plan_credit_rate_limit"] as? JSON {
            let buckets = credit["credit_buckets"] as? [JSON] ?? []
            let totals = buckets.compactMap { row -> (Double, Double)? in
                guard let total = number(row["credit_total"]), total > 0, let remain = number(row["credit_residual"]) else { return nil }
                return (total, remain)
            }
            let total = totals.reduce(0) { $0 + $1.0 }
            let remaining = totals.reduce(0) { $0 + $1.1 }
            guard let used = total > 0 ? ratio(total - remaining, total) :
                    number(credit["subscription_credit_left_rate"] ?? credit["topup_credit_left_rate"]).map({ (1 - $0) * 100 })
            else { return [] }
            return [window(.stepfun, "credits", used,
                           reset: date(credit["subscription_credit_reset_time"]))]
        }
        return rows
    }

    static func longcat(_ root: JSON) throws -> [QuotaItem] {
        if let code = number(root["code"]) {
            if [401, 403].contains(code) { throw ExtraAPIError.credential(.rejected) }
            guard code == 0 || code == 200 else { throw ExtraAPIError.malformed }
        }
        let data = root["data"] as? JSON ?? root
        let usage = data["usage"] as? JSON ?? data
        if let lot = data["currentLot"] as? JSON, (lot["status"] as? String)?.uppercased() == "ACTIVE",
           let total = number(lot["totalToken"]), total > 0 {
            return [window(.longcat, "quota", ratio(number(lot["consumedToken"]) ?? 0, total))]
        }
        guard let total = number(usage["totalToken"]), total >= 0,
              let used = number(usage["usedToken"]) ?? number(usage["availableToken"]).map({ total - $0 }) else {
            throw ExtraAPIError.malformed
        }
        return [window(.longcat, "quota", ratio(used, total))]
    }

    static func qwenSession(_ root: JSON) throws -> String {
        try token((root["data"] as? JSON)?["secToken"])
    }

    static func qwenRPC(_ root: JSON) throws -> JSON {
        if (root["isLogin"] as? Bool) == false { throw ExtraAPIError.credential(.rejected) }
        guard root["successResponse"] as? Bool == true || number(root["code"]) == 200,
              let result = root["data"] as? JSON, result["Success"] as? Bool != false else { throw ExtraAPIError.malformed }
        return result
    }

    static func qwenBillingSelector(_ response: JSON) -> String? {
        let data = response["Data"] as? JSON
        let seller = data?["SellerInfoDto"] as? JSON
        return ProviderCredential.headerValue(seller?["Nbid"] as? String)
    }

    static func qwencloud(_ envelope: JSON, now: Date) throws -> [QuotaItem] {
        guard let response = envelope["Data"] as? JSON, response["ProductCode"] as? String == "sfm_tokenplanteams_dp_intl",
              let start = date(response["StartTime"]), let end = date(response["EndTime"]),
              now >= start, now < end, let groups = response["SubscriptionGroupList"] as? [JSON], groups.count == 1,
              let equities = groups[0]["EquityList"] as? [JSON] else { throw ExtraAPIError.noPlan }
        let credits = equities.filter { $0["EquityCode"] as? String == "credit_value" }
        guard credits.count == 1, let total = number(credits[0]["TotalValue"]), let remaining = number(credits[0]["SurplusValue"]),
              total > 0, (0...total).contains(remaining) else { throw ExtraAPIError.malformed }
        return [window(.qwencloud, "quota", ratio(total - remaining, total), reset: end),
                balance(.qwencloud, remaining, Self.credits)]
    }

    static func traeToken(_ root: JSON) throws -> String {
        try token((root["Result"] as? JSON)?["Token"])
    }

    static func trae(_ root: JSON) throws -> [QuotaItem] {
        if number(root["code"]) == 1001 { throw ExtraAPIError.credential(.rejected) }
        guard root["is_credits_billing"] as? Bool == true, let usage = root["usage_summary"] as? JSON,
              let total = number(usage["total_amount"]), let used = number(usage["consumed_amount"]),
              total >= 0, used >= 0 else { throw ExtraAPIError.malformed }
        return [window(.traecn, "quota", ratio(used, total)), balance(.traecn, max(0, total - used), credits)]
    }

    static func qoder(_ root: JSON) throws -> [QuotaItem] {
        guard let total = (root["totalQuota"] ?? root["total_quota"]) as? JSON,
              let base = (total["quotaSummary"] ?? total["quota_summary"]) as? JSON else { throw ExtraAPIError.malformed }
        let shared = (root["sharedQuota"] ?? root["shared_quota"]) as? JSON
        let pools = [base] + ([shared?["quotaSummary"] ?? shared?["quota_summary"]].compactMap { $0 as? JSON })
        var used = 0.0
        var limit = 0.0
        var remaining = 0.0
        for pool in pools {
            guard let u = number(pool["usedValue"] ?? pool["used_value"]),
                  let l = number(pool["limitValue"] ?? pool["limit_value"]) else { throw ExtraAPIError.malformed }
            used += u
            limit += l
            remaining += number(pool["remainingValue"] ?? pool["remaining_value"]) ?? max(0, l - u)
        }
        let provided = number(base["usagePercentage"] ?? base["usage_percentage"])
        let percent = pools.count == 1 ? (provided ?? ratio(used, limit)) : ratio(used, limit)
        return [window(.qoder, "quota", percent, reset: date(root["nextResetAt"] ?? root["next_reset_at"])),
                balance(.qoder, remaining, credits)]
    }

    static func workbuddy(_ root: JSON) throws -> [QuotaItem] {
        guard number(root["code"]) == 0, let data = root["data"] as? JSON,
              let packages = data["Packages"] as? [JSON] else { throw ExtraAPIError.malformed }
        let creditPackages = packages.filter { $0["CapacityUnit"] as? String == "credits" }
        let totals = creditPackages.compactMap { row -> (Double, Double)? in
            guard let total = number(row["CycleTotalCapacity"]), total >= 0,
                  let remaining = number(row["CycleRemainCapacity"]), remaining >= 0 else { return nil }
            return (total, remaining)
        }
        guard totals.count == creditPackages.count, !totals.isEmpty else { throw ExtraAPIError.noPlan }
        let total = totals.reduce(0) { $0 + $1.0 }
        let remaining = totals.reduce(0) { $0 + $1.1 }
        return [window(.workbuddy, "quota", ratio(total - remaining, total)), balance(.workbuddy, remaining, credits)]
    }

    static func manus(_ root: JSON) throws -> [QuotaItem] {
        let data = (root["data"] ?? root["result"] ?? root["response"] ?? root["availableCredits"]) as? JSON ?? root
        let fields = ["totalCredits", "freeCredits", "periodicCredits", "addonCredits", "refreshCredits",
                      "maxRefreshCredits", "proMonthlyCredits", "eventCredits"]
        guard fields.contains(where: { number(data[$0]) != nil }) else { throw ExtraAPIError.malformed }
        var items: [QuotaItem] = []
        if let total = number(data["totalCredits"]) { items.append(balance(.manus, total, credits)) }
        if let monthly = number(data["proMonthlyCredits"]), monthly > 0, let remaining = number(data["periodicCredits"]) {
            items.append(window(.manus, "monthly", ratio(monthly - remaining, monthly), 43200))
        }
        if let max = number(data["maxRefreshCredits"]), max > 0, let remaining = number(data["refreshCredits"]) {
            let reset = (data["nextRefreshTime"] as? NSNumber).flatMap { number($0).map { Date(timeIntervalSinceReferenceDate: $0) } }
                ?? date(data["nextRefreshTime"])
            items.append(window(.manus, "daily", ratio(max - remaining, max), 1440, reset: reset))
        }
        return items
    }
}

// reverie:logic
import CryptoKit
import Foundation

/// 每库保留未跨库去重的候选请求。副本离线或重新出现时，另一库可独立恢复金额。
/// 缓存不存请求原文、原始 ID 或单价；每次按单次请求用量选上下文价格档。
struct AgyLedger: Codable, Equatable {
    private struct Request: Codable, Equatable {
        let hash: Data?
        let day: Int
        let model: String
        let usage: TokenUsage
        let stepTime: Date?
        var accountID: String? = nil

        init(_ event: CostEvent) {
            if let id = event.requestID, !id.isEmpty {
                hash = Data(SHA256.hash(data: Data(id.utf8)))
            } else {
                hash = nil
            }
            day = CostParse.dayKey(event.date)
            model = event.model
            usage = event.usage
            stepTime = event.hasStepTime ? event.date : nil
        }

        // 固定列序，避免在数万条记录中反复写键名。
        func encode(to encoder: Encoder) throws {
            var c = encoder.unkeyedContainer()
            try c.encode(hash)
            try c.encode(day)
            try c.encode(model)
            try c.encode(usage.input)
            try c.encode(usage.cacheWrite)
            try c.encode(usage.cacheRead)
            try c.encode(usage.output)
            try c.encode(stepTime)
            try c.encode(accountID)
        }

        init(from decoder: Decoder) throws {
            var c = try decoder.unkeyedContainer()
            hash = try c.decodeIfPresent(Data.self)
            day = try c.decode(Int.self)
            model = try c.decode(String.self)
            usage = try TokenUsage(input: c.decode(Int.self), cacheWrite: c.decode(Int.self),
                                   cacheRead: c.decode(Int.self), output: c.decode(Int.self))
            stepTime = c.isAtEnd ? nil : try c.decodeIfPresent(Date.self)
            accountID = c.isAtEnd ? nil : try c.decodeIfPresent(String.self)
            guard c.isAtEnd, hash == nil || hash?.count == 32 else {
                throw DecodingError.dataCorruptedError(in: c, debugDescription: "Invalid Antigravity request record")
            }
        }
    }

    private var requests: [Request] = []
    var requestHashes: [Data] { requests.compactMap(\.hash) }

    mutating func append(_ events: [CostEvent]) {
        for event in events where event.provider == .antigravity { requests.append(Request(event)) }
    }

    /// 仅在归属索引可用时刷新。缺失步骤时间时传 nil，绝不用归日的兜底时间推断账号。
    mutating func assign(_ resolve: (Date?) -> String?) {
        for i in requests.indices {
            let id = resolve(requests[i].stepTime)
            if requests[i].accountID != id { requests[i].accountID = id }
        }
    }

    /// 索引离线时同库重建，只沿用能核对到原请求的归属，不拿文件日期推断新归属。
    mutating func restoreAssignments(from previous: AgyLedger) {
        var byID = [Data: [Int]]()
        for (i, old) in previous.requests.enumerated() where old.accountID != nil {
            if let hash = old.hash { byID[hash, default: []].append(i) }
        }
        for i in requests.indices {
            let current = requests[i]
            guard current.accountID == nil else { continue }
            if let hash = current.hash {
                guard let indices = byID[hash] else { continue }
                var match: String?
                for j in indices {
                    let old = previous.requests[j]
                    guard old.stepTime == current.stepTime, old.stepTime != nil || old.day == current.day,
                          old.model == current.model, old.usage == current.usage else { continue }
                    if match != nil, match != old.accountID { match = nil; break }
                    match = old.accountID
                }
                if let match { requests[i].accountID = match }
            } else if previous.requests.indices.contains(i) {
                // 无 ID 时不跨位置匹配，连归日也须一致。
                var old = previous.requests[i]
                guard let account = old.accountID else { continue }
                old.accountID = nil
                if old == current { requests[i].accountID = account }
            }
        }
    }

    private struct Group: Hashable {
        let day: Int
        let model: String
        let accountID: String?
    }

    /// 调用方按稳定顺序传递已认领的 ID；无 ID 不按用量猜重。即便请求超出解析器
    /// 最近 2000 条的滑窗，仍在本轮汇总中去重。未知价请求也只统计一次。
    func rows(claimed: inout Set<Data>, unpriced: inout Set<String>, unpricedByDay: inout [Int: Int],
              price: (String) -> Price?) -> [CostRow] {
        var missing = ["unknown": unpricedByDay]
        let rows = aggregate(claimed: &claimed, unpriced: &unpriced, missing: &missing,
                             byAccount: false, price: price)
        unpricedByDay = missing["unknown"] ?? [:]
        return rows
    }

    func breakdown(claimed: inout Set<Data>, unpriced: inout Set<String>, missing: inout [String: [Int: Int]],
                   price: (String) -> Price?) -> [CostRow] {
        aggregate(claimed: &claimed, unpriced: &unpriced, missing: &missing, byAccount: true, price: price)
    }

    private func aggregate(claimed: inout Set<Data>, unpriced: inout Set<String>, missing: inout [String: [Int: Int]],
                           byAccount: Bool, price: (String) -> Price?) -> [CostRow] {
        var rows: [CostRow] = []
        var index: [Group: Int] = [:]
        for r in requests {
            if let hash = r.hash, !claimed.insert(hash).inserted { continue }
            let accountID = byAccount ? r.accountID : nil
            guard let rate = price(r.model) else {
                unpriced.insert(r.model)
                missing[accountID ?? "unknown", default: [:]][r.day, default: 0] += 1
                continue
            }
            let group = Group(day: r.day, model: r.model, accountID: accountID)
            let i = index[group] ?? rows.count
            if i == rows.count {
                index[group] = i
                var row = CostRow(day: r.day, provider: .antigravity, model: r.model)
                row.accountID = accountID
                rows.append(row)
            }
            rows[i].add(r.usage, usd: Pricing.usd(r.usage, price: rate))
        }
        return rows
    }
}

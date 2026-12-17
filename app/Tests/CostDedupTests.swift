import Foundation

func runCostDedupTests() {
    let date = Date(timeIntervalSince1970: 1_790_000_000)
    let day = CostParse.dayKey(date)
    // 一条最小 gen_metadata：主体字段 4 输入 1、19 模型 m、20 请求 ID a。
    let blob = Data([0x0a, 26, 0x22, 2, 0x10, 1, 0x9a, 1, 1, 0x6d, 0xa2, 1, 15, 0x0a, 10]
                    + Array("request_id".utf8) + [0x12, 1, 0x61])
    var seen: [String] = []
    let parsed = CostParse.antigravity(records: [.init(idx: 0, data: blob, stepMeta: nil, fallback: date)], seen: &seen)
    expectEqual(parsed.first?.requestID, "a", "Antigravity forwards the request ID to the ledger")
    expectEqual(parsed.first?.hasStepTime, false, "fallback time cannot identify the account")
    seen.removeAll()
    let later = date.addingTimeInterval(0.5)
    let timed = CostParse.antigravity(records: [.init(idx: 0, data: blob, stepMeta: nil, fallback: date,
                                                     stepTime: later)], seen: &seen)
    expectEqual(timed.first?.hasStepTime, true, "predecoded step timestamps are reliable")
    expectEqual(timed.first?.date, later, "step timestamp takes priority over fallback")

    let price = Price(input: 1, output: 1, cacheRead: 0.5, cacheWrite: 0, longThreshold: 1_000_000, longInput: 2)
    func event(_ id: String?, _ model: String = "m", input: Int = 1_000_000, at time: Date? = nil) -> CostEvent {
        CostEvent(date: time ?? date, provider: .antigravity, model: model, usage: TokenUsage(input: input), requestID: id)
    }
    var a = AgyLedger()
    a.append([event("private-request"), event("unknown-request", "no-price")])
    a.append((0..<2001).map { event("r-\($0)") })
    a.append([event("private-request"), event("unknown-request", "no-price")])
    let encoded = try! JSONEncoder().encode(a)
    expectFalse(String(decoding: encoded, as: UTF8.self).contains("private-request"), "ledger does not store raw request IDs")
    let stored = try! JSONDecoder().decode(AgyLedger.self, from: encoded)
    expectEqual(stored, a, "ledger survives cache round trip")
    var b = AgyLedger()
    b.append([event("private-request"), event("unknown-request", "no-price"), event("fresh", input: 2_000_000),
              event(nil), event(nil), event("")])
    expectEqual(Set(b.requestHashes).count, 3, "missing or empty IDs never form a shared key")

    var claimed = Set<Data>(), unpriced = Set<String>(), missing = [Int: Int]()
    func priced(_ ledger: AgyLedger) -> [CostRow] {
        ledger.rows(claimed: &claimed, unpriced: &unpriced, unpricedByDay: &missing, price: { $0 == "m" ? price : nil })
    }
    let first = priced(stored)
    let next = priced(b)
    expectEqual(first.first?.requests, 2002, "duplicate beyond the parser window is not charged twice")
    expectEqual(first.first?.usd, 2002, "tier threshold is evaluated per request, not per day")
    expectEqual(next.first?.requests, 4, "ignore cross-file duplicate but keep all anonymous calls")
    expectEqual(next.first?.usd, 7, "one long-context call plus three regular calls")
    expectEqual(unpriced, ["no-price"], "unknown models remain available for repricing")
    expectEqual(missing, [day: 1], "unknown duplicates are also counted just once")
    claimed.removeAll(); missing.removeAll(); unpriced.removeAll()
    let backfilled = b.rows(claimed: &claimed, unpriced: &unpriced, unpricedByDay: &missing, price: { _ in price })
    expectEqual(backfilled.map(\.requests), [5, 1], "remaining copy takes over and unknown model can be repriced")
    expectTrue(missing.isEmpty && unpriced.isEmpty, "no unpriced requests after backfill")

    var mixed = AgyLedger()
    let second = event("second", at: later)
    var untimed = event("untimed"), unknown = event("unknown", "no-price")
    untimed.hasStepTime = false
    unknown.hasStepTime = false
    mixed.append([event("first"), second, untimed, unknown, event("not-priced", "no-price"), second])
    mixed.assign { time in time.map { $0 < later ? "A" : "B" } }
    let saved = try! JSONDecoder().decode(AgyLedger.self, from: JSONEncoder().encode(mixed))
    var perAccount = [String: [Int: Int]]()
    claimed.removeAll()
    let split = saved.breakdown(claimed: &claimed, unpriced: &unpriced, missing: &perAccount,
                                price: { $0 == "m" ? price : nil })
    expectEqual(split.map(\.accountID), ["A", "B", nil], "cached accounts work without a live index")
    expectEqual(split.map(\.requests), [1, 1, 1], "same-day accounts do not merge or double count")
    expectEqual(perAccount, ["A": [day: 1], "unknown": [day: 1]], "unpriced calls are split by account")
    claimed.removeAll()
    let combined = priced(saved)
    expectEqual(combined.map(\.requests), [3], "combined view remains independent of assignments")
    expectEqual(missing, [day: 2], "combined view counts all unpriced calls")
    print("CostDedupTests passed")
}

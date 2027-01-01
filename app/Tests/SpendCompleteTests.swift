import Combine
import Foundation

/// 算完才显示金额。全是内存里的状态核对：不写文件，也不按名字查时区（审查沙箱两样都拦）。
func runSpendCompleteTests() {
    let zone = CostParse.timeZone
    CostParse.timeZone = plus9
    defer { CostParse.timeZone = zone }
    testOldCacheAtLaunch()
    testPartialScan()
    testRoutineRescan()
    testFolderChange()
    testAccountChange()
    testTimeZoneChange()
    testDayChange()
    testUnread()
    testUnpriced()
    testNoRecords()
    print("SpendCompleteTests passed")
}

// MARK: 材料

private let plus9 = TimeZone(secondsFromGMT: 9 * 3600)!
private let now = Date(timeIntervalSince1970: 1_798_599_600)     // 2026-12-30 12:00（+9）
private let a = String(repeating: "a", count: 64), b = String(repeating: "b", count: 64)

private func row(_ day: Int, _ usd: Double, _ provider: CostProvider = .claude, account: String? = nil) -> CostRow {
    var r = CostRow(day: day, provider: provider, model: provider == .claude ? "claude-opus-5-5" : "gpt-6-sol")
    r.usd = usd; r.input = 1000; r.requests = 1; r.accountID = account
    return r
}

/// 一共 $100：近 7 天 $60（今天 $25），本月再早些 $40。
private let full = [row(20261230, 25, account: a), row(20261228, 35, .codex, account: b), row(20261205, 40, account: b)]

private func cache(_ rows: [CostRow]) -> CostStore.Cache {
    var c = CostStore.Cache()
    c.timeZone = CostParse.timeZone.identifier
    for provider in CostProvider.allCases {
        let own = rows.filter { $0.provider == provider }
        guard !own.isEmpty else { continue }
        c.files["/fixture/\(provider.rawValue).jsonl"] = .init(size: 1, mtime: 1, parsed: 1, rows: own,
                                                              sourceRoot: provider == .claude ? "/fixture/projects" : "/fixture/sessions")
    }
    return c
}

private func scanned(_ cache: CostStore.Cache, at date: Date = now, unread: Set<CostProvider> = [], finished: Bool = true) -> CostStore.ScanResult {
    .init(cache: cache, dirty: true, incompleteRoots: Set(unread.map { "/fixture/" + $0.rawValue }), unread: unread,
          day: CostParse.dayKey(date), finished: finished)
}

@discardableResult
private func apply(_ store: CostStore, _ scan: CostStore.ScanResult, _ generation: Int = 0, at date: Date = now) -> Bool {
    store.applyScanResult(scan, generation: generation, expectedTimeZone: CostParse.timeZone.identifier, now: date)
}

private func finishedStore() -> CostStore {
    let store = CostStore()
    expectTrue(apply(store, scanned(cache(full))), "a finished scan is accepted")
    return store
}

// MARK: 三个出口：界面、设置、手机

private func vm(_ store: CostStore, _ period: CostPeriod, at date: Date = now) -> CostVM {
    CostVM.make(store.result(at: date), period: period, now: date)
}
private func phone(_ store: CostStore, _ period: CostPeriod, at date: Date = now) -> RemoteCost {
    let m = RemoteStateBridge.costMessage(store.result(at: date), period: period, now: date)
    // 手机端对不齐就断开（UsageModels.kt 的 validate）。
    expectTrue(m.days.count == m.dayLabels.count && m.providers.allSatisfy { $0.daily.count == m.days.count }, "the phone's days, labels and daily values line up")
    return m
}
private func settings(_ store: CostStore, _ period: CostPeriod, _ provider: CostProvider, at date: Date = now) -> SpendAccountOptions {
    let result = store.result(at: date)
    return SpendAccountOptions(accounts: result.map { $0.period(period).accounts[provider] ?? [] }, selected: a, aliases: [:],
                               unread: result?.unread.contains(provider) == true)
}

/// 三个出口都只说「正在统计」，一个金额也没有。
private func expectCounting(_ store: CostStore, at date: Date = now, _ why: String) {
    for period in CostPeriod.allCases {
        let v = vm(store, period, at: date)
        expectTrue(v.scanning && v.providers.isEmpty && v.dayTotals.isEmpty, "\(why): no amount in the page data (\(period))")
        expectTrue(v.today == nil && v.weekChange == nil && v.updatedMinutes == nil, "\(why): no today or weekly change (\(period))")
        Lang.$parsing.withValue(.zh) { expectEqual(v.emptyNote, "正在统计", "\(why): blocks say counting") }
        let message = phone(store, period, at: date)
        expectTrue(message.scanning && message.providers.isEmpty && message.days.isEmpty && message.updatedAt == nil,
                   "\(why): the phone gets the counting state (\(period))")
        for provider in CostProvider.allCases {
            Lang.$parsing.withValue(.zh) {
                let options = settings(store, period, provider, at: date)
                for text in options.labels.values + [options.detail] {
                    expectTrue(text.contains("正在统计") && !text.contains("$"), "\(why): settings say counting, got \(text)")
                }
            }
        }
    }
}

private func expectTotals(_ store: CostStore, week: Double, month: Double, today: Double?, at date: Date = now, _ why: String) {
    for (period, total) in [(CostPeriod.week, week), (.month, month)] {
        let v = vm(store, period, at: date)
        expectFalse(v.scanning, "\(why): not counting (\(period))")
        expectEqual(v.knownTotal, total, "\(why): page total (\(period))")
        expectEqual(v.dayTotals.reduce(0, +), total, "\(why): daily values add up (\(period))")
        expectEqual(v.today, today, "\(why): today (\(period))")
        let message = phone(store, period, at: date)
        expectFalse(message.scanning, "\(why): phone is not counting (\(period))")
        expectEqual(message.providers.reduce(0) { $0 + $1.total }, total, "\(why): phone total (\(period))")
        expectEqual(message.providers.first?.daily.count, message.days.count, "\(why): phone days line up (\(period))")
    }
}

// MARK: 用例

private func testOldCacheAtLaunch() {
    let store = CostStore()
    expectCounting(store, "nothing read yet")
    store.restoreCache(cache(full))
    expectCounting(store, "a compatible cache from an earlier run")
    store.setSpendAccounts(["claude": a])
    expectCounting(store, "choosing an account before the first count")
    store.setSpendAccounts([:])
    apply(store, scanned(cache(full)))
    expectTotals(store, week: 60, month: 100, today: 25, "the first finished scan")
}

private func testPartialScan() {
    // 真实合计 $100，读到一半只有今天的 $10。
    let partial = scanned(cache([row(20261230, 10, account: a)]), finished: false)
    let store = CostStore()
    expectFalse(apply(store, partial), "a stopped scan is not accepted")
    expectCounting(store, "only $10 of $100 read")
    store.setSpendAccounts(["claude": a])
    expectCounting(store, "choosing an account half way")
    store.setSpendAccounts([:])
    apply(store, scanned(cache(full)))
    expectTotals(store, week: 60, month: 100, today: 25, "after the scan finishes")
}

private func testRoutineRescan() {
    let store = finishedStore(), old = store.result(at: now)
    expectFalse(apply(store, scanned(cache([row(20261230, 10)]), finished: false)), "a stopped routine rescan is not accepted")
    expectEqual(store.result(at: now), old, "a routine rescan leaves the finished result alone")
    expectTotals(store, week: 60, month: 100, today: 25, "while rescanning")
    Lang.$parsing.withValue(.zh) { expectEqual(vm(store, .week).periodName, "近 7 天", "rescanning adds no mark") }

    // 换上新结果的全过程里，只见得到旧的一整份或新的一整份。
    var seen: [SpendResult?] = []
    let watch = store.objectWillChange.sink { seen.append(store.result(at: now)) }
    let later = now.addingTimeInterval(600)
    apply(store, scanned(cache(full + [row(20261230, 20, account: a)]), at: later), at: later)
    watch.cancel()
    expectTrue(!seen.isEmpty && seen.allSatisfy { $0 == old }, "nothing but the old result is visible until the swap")
    expectTotals(store, week: 80, month: 120, today: 45, at: later, "both periods swap together")
}

private func testFolderChange() {
    let store = finishedStore()
    store.setSpendFolders([SpendFolder(provider: .codex, path: "/fixture/extra")])
    expectCounting(store, "folders changed")
    expectFalse(apply(store, scanned(cache(full)), 0), "a scan of the old folders is rejected")
    expectCounting(store, "after a scan of the old folders returns")
    store.setSpendAccounts(["claude": a])
    expectCounting(store, "choosing an account cannot bring back the old folders")
    store.setSpendAccounts([:])
    apply(store, scanned(cache([row(20261230, 7)])), 1)
    expectTotals(store, week: 7, month: 7, today: 7, "the new folders are counted")
}

private func testAccountChange() {
    let store = finishedStore()
    store.setSpendAccounts(["claude": b])
    expectTotals(store, week: 35, month: 75, today: 0, "another account is recomputed from the finished scan")
    store.setSpendAccounts(["claude": a, "codex": a])
    expectTotals(store, week: 25, month: 25, today: 25, "account filters apply to both periods")
    Lang.$parsing.withValue(.zh) {
        expectTrue(settings(store, .month, .claude).labels[""]?.contains("$65.00") == true, "settings keep listing every account")
        expectTrue(settings(store, .week, .claude).labels[""]?.contains("$25.00") == true, "settings follow the chosen period")
    }
    // 读到一半时换账号，仍按上一份数完的重算，不掺进新读到的。
    apply(store, scanned(cache([row(20261230, 10, account: a)]), finished: false))
    store.setSpendAccounts([:])
    expectTotals(store, week: 60, month: 100, today: 25, "changing accounts during a rescan uses the finished scan only")
}

private func testTimeZoneChange() {
    let store = finishedStore(), old = scanned(cache(full))
    defer { CostParse.timeZone = plus9 }
    CostParse.timeZone = TimeZone(secondsFromGMT: 8 * 3600)!        // 同一天，只有时区不同
    expectCounting(store, "the time zone changed but the timer has not fired")
    store.refreshForClockTick(now: now)
    expectCounting(store, "the time zone changed")
    expectFalse(store.applyScanResult(old, generation: 0, expectedTimeZone: plus9.identifier, now: now), "a scan in the old time zone is rejected")
    expectFalse(store.applyScanResult(old, generation: 1, expectedTimeZone: CostParse.timeZone.identifier, now: now),
                "day keys of the old time zone are rejected")
    expectCounting(store, "after the old scan returns")
    apply(store, scanned(cache(full)), 1)
    expectTotals(store, week: 60, month: 100, today: 25, "recounted in the new time zone")

    // 扫到一半换了时区：回来的那轮作废。
    CostParse.timeZone = plus9
    expectFalse(store.applyScanResult(scanned(cache(full)), generation: 1, expectedTimeZone: plus9.identifier, now: now),
                "a scan that saw the change is rejected even before the timer fires")
    expectCounting(store, "a time zone change noticed by a returning scan")
}

private func testDayChange() {
    let store = finishedStore(), tomorrow = now.addingTimeInterval(86_400)
    expectCounting(store, at: tomorrow, "past midnight before the timer fires")
    store.refreshForClockTick(now: now.addingTimeInterval(60))
    expectTotals(store, week: 60, month: 100, today: 25, "the timer does nothing within the same day")
    store.refreshForClockTick(now: tomorrow)
    expectCounting(store, at: tomorrow, "a new day")
    expectCounting(store, "yesterday's result is gone")
    store.setSpendAccounts(["claude": a])
    expectCounting(store, at: tomorrow, "choosing an account on a new day")
    store.setSpendAccounts([:])
    // 零点前开始、零点后才数完：缓存收下，金额不显示。
    expectTrue(apply(store, scanned(cache(full), at: now), 1, at: tomorrow), "the work is kept")
    expectCounting(store, at: tomorrow, "a scan that began yesterday")
    store.setSpendAccounts(["claude": a])
    expectCounting(store, at: tomorrow, "choosing an account after a scan that began yesterday")
    store.setSpendAccounts([:])
    apply(store, scanned(cache(full), at: tomorrow), 1, at: tomorrow)
    expectTotals(store, week: 60, month: 100, today: 0, at: tomorrow, "recounted for the new day")
}

private func testUnread() {
    // 什么都没读到：不是 0，也不是没有记录。
    let store = CostStore()
    apply(store, scanned(cache([]), unread: [.claude]))
    for period in CostPeriod.allCases {
        let v = vm(store, period), message = phone(store, period)
        expectTrue(!v.scanning && v.providers.isEmpty && v.today == nil, "nothing could be read: no amount")
        expectTrue(message.scanning && message.providers.isEmpty, "the phone never gets a zero for unread records")
        Lang.$parsing.withValue(.zh) {
            expectEqual(v.emptyNote, "部分记录未读取", "nothing could be read: says so")
            expectEqual(settings(store, period, .claude).detail, "部分记录未读取", "settings say so instead of no records")
            expectEqual(settings(store, period, .codex).detail, "本期无记录", "other providers are unaffected")
        }
    }
    // Claude 读到了，Codex 没读到。
    apply(store, scanned(cache([row(20261230, 25, account: a)]), unread: [.codex]))
    Lang.$parsing.withValue(.zh) {
        for period in CostPeriod.allCases {
            let v = vm(store, period), codex = v.providers[1]
            expectEqual(v.knownTotal, 25, "the readable part is shown")
            expectTrue(v.periodName.contains("部分未读取"), "the total is marked as missing records")
            expectTrue(codex.known == nil && codex.zeroNote == "部分记录未读取", "an unread provider is not a zero")
            expectEqual(v.knownDay(0), nil, "a day without readable records is not a zero")
            expectTrue(v.today == nil && v.weekChange == nil, "today and the weekly change are withheld")
            expectTrue(v.only([.claude]).unread == false && v.only([.codex]).unread, "a filtered block carries its own mark")
            expectTrue(phone(store, period).scanning && phone(store, period).providers.isEmpty, "the phone never gets a low total")
        }
    }
    // 读全了就换掉；同一天里再遇到读不到的，留着读全的那份。
    apply(store, scanned(cache(full)))
    expectTotals(store, week: 60, month: 100, today: 25, "a complete scan replaces an unread one")
    let complete = store.result(at: now)
    expectTrue(apply(store, scanned(cache([row(20261230, 10)]), unread: [.codex])), "the scan itself is kept")
    expectEqual(store.result(at: now), complete, "a scan with unread records never replaces a complete result")
    expectFalse(store.incompleteRoots.isEmpty, "settings still report the unread records")
    store.setSpendAccounts(["claude": a])
    expectTotals(store, week: 25 + 35, month: 25 + 35, today: 25, "accounts are recomputed from the complete scan")
}

private func testUnpriced() {
    var c = cache([row(20261230, 25, account: a)])
    var state = CostStore.FileState(size: 1, mtime: 1, parsed: 1, rows: [], sourceRoot: "/fixture/sessions")
    state.spend.missing = [b: [20261230: 3]]
    c.files["/fixture/codex.jsonl"] = state
    let store = CostStore()
    apply(store, scanned(c))
    Lang.$parsing.withValue(.zh) {
        let codex = vm(store, .week).providers[1]
        expectTrue(codex.known == nil && codex.zeroNote == "3 条缺价未计", "requests without a price are not a zero")
        expectEqual(vm(store, .week).knownTotal, 25, "priced spend is unaffected")
        expectEqual(phone(store, .week).providers.map(\.name), ["Claude"], "the phone leaves out an unknown provider")
        store.setSpendAccounts(["claude": b])
        expectTrue(vm(store, .week).knownTotal == nil && vm(store, .week).today == nil, "only unpriced usage left: unknown, not zero")
        expectTrue(vm(store, .week).knownDay(0) == 0, "days without any usage are a real zero")
        store.setSpendAccounts(["claude": b, "codex": a])
        expectEqual(vm(store, .week).knownTotal, 0, "an account without unpriced requests is a real zero")
    }
}

private func testNoRecords() {
    let store = CostStore()
    apply(store, scanned(cache([])))
    for period in CostPeriod.allCases {
        let v = vm(store, period), message = phone(store, period)
        expectTrue(!v.scanning && !v.unread && v.providers.isEmpty && v.today == nil, "no records is a finished result without amounts")
        expectTrue(!message.scanning && message.providers.isEmpty && message.updatedAt != nil, "the phone is told counting is done")
        Lang.$parsing.withValue(.zh) {
            expectEqual(v.emptyNote, "暂无消费明细", "no records says so")
            expectEqual(settings(store, period, .claude).detail, "本期无记录", "settings say so")
        }
    }
    // 只有 Antigravity（不发给手机）：手机照样收到数完的消息。
    apply(store, scanned(cache([row(20261230, 5, .antigravity)])))
    expectEqual(vm(store, .week).knownTotal, 5, "Antigravity alone is shown on the Mac")
    expectTrue(!phone(store, .week).scanning && phone(store, .week).providers.allSatisfy { $0.total == 0 }, "the phone gets a finished message")
    // 有记录、这段时间没花，是真的 0。
    apply(store, scanned(cache([row(20261120, 5)])))
    expectTotals(store, week: 0, month: 0, today: 0, "records outside the period are a real zero")
}

// MARK: 旧测试的写法

/// 单算一份缓存的合计，给扫描测试核对金额用。App 里没有这条路，金额只能走 `result(at:)`。
extension CostStore {
    static func publication(_ cache: Cache, period: CostPeriod, now: Date, selection: [String: String] = [:]) -> (summary: CostSummary, totals: CostTotals) {
        let rows = accountRows(cache, selection: selection)
        return (CostSummary.build(rows: rows, period: period, now: now), CostTotals.build(rows: rows, now: now))
    }
}

/// `CostDateTests` 和 `OrcaAccountIndexTests` 用的旧写法，都转到 `result(at:)`；两组各有一个固定时刻。
/// 结果现在两种周期一起给，统计模块不再分周期，`setPeriod` 没有事可做。
extension CostStore {
    private var fixedDayResult: SpendResult? {
        [1_796_659_200, 10].lazy.compactMap { self.result(at: Date(timeIntervalSince1970: $0)) }.first
    }
    var summary: CostSummary? { fixedDayResult?.period(.week).summary }
    var accounts: [CostProvider: [SpendAccount]] { fixedDayResult?.period(.week).accounts ?? [:] }
    var totals: CostTotals? { fixedDayResult?.totals }
    var scanning: Bool { fixedDayResult == nil }
    func setPeriod(_: CostPeriod) {}
    func setSpendAccounts(_ value: [String: String], now: Date) { setSpendAccounts(value) }
    func handleTimeZoneChange(to tz: String, now: Date) { handleTimeZoneChange(to: tz) }
}

import Combine
import Foundation
import SwiftUI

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
    testUnreadFilter()
    testUnpriced()
    testWeekChange()
    testUnknownDay()
    testNoRecords()
    testTimeZoneFlip()
    testOldScanReturns()
    MainActor.assumeIsolated { testTodayRow() }
    testLogOutlet()
    testNoBareStore()
    print("SpendCompleteTests passed")
}

// MARK: 材料

private let plus9 = TimeZone(secondsFromGMT: 9 * 3600)!
private let now = Date(timeIntervalSince1970: 1_798_599_600)     // 2026-12-30 12:00（+9）
private let a = String(repeating: "a", count: 64), b = String(repeating: "b", count: 64)

/// 几天前的日期键；每次现算，跟着测试当下的时区走。
private func day(_ back: Int, from date: Date = now) -> Int { CostParse.dayKey(date.addingTimeInterval(-86_400 * Double(back))) }

private func row(_ back: Int, _ usd: Double, _ provider: CostProvider = .claude, account: String? = nil) -> CostRow {
    var r = CostRow(day: day(back), provider: provider, model: provider == .claude ? "claude-opus-5-5" : "gpt-6-sol")
    r.usd = usd; r.input = 1000; r.requests = 1; r.accountID = account
    return r
}

/// 一共 $100：近 7 天 $60（今天 $25），本月再早些 $40。
private var full: [CostRow] { [row(0, 25, account: a), row(2, 35, .codex, account: b), row(25, 40, account: b)] }

/// `missing`：缺价的请求，来源 → 账号 → 几天前 → 几条。
private func cache(_ rows: [CostRow], missing: [CostProvider: [String: [Int: Int]]] = [:]) -> CostStore.Cache {
    var c = CostStore.Cache()
    c.timeZone = CostParse.timeZone.identifier
    for provider in CostProvider.allCases {
        let own = rows.filter { $0.provider == provider }, lost = missing[provider] ?? [:]
        guard !own.isEmpty || !lost.isEmpty else { continue }
        var file = CostStore.FileState(size: 1, mtime: 1, parsed: 1, rows: own, sourceRoot: provider == .claude ? "/fixture/projects" : "/fixture/sessions")
        file.spend.missing = lost.mapValues { days in Dictionary(uniqueKeysWithValues: days.map { (day($0), $1) }) }
        c.files["/fixture/\(provider.rawValue)" + (provider == .antigravity ? ".db" : ".jsonl")] = file
    }
    return c
}

/// 代替真实的 cost.log，写进来的只记在内存里。
final class CostLog {
    private let lock = NSLock()
    private var lines: [String] = []
    func write(_ line: String) { lock.withLock { lines.append(line) } }

    /// 日志在后台队列里写，等齐了再比；少了、多了都不行。
    func expect(_ wanted: [String], _ why: String) {
        let deadline = Date().addingTimeInterval(5)
        while lock.withLock({ lines.count }) < wanted.count, Date() < deadline { usleep(1000) }
        expectEqual(lock.withLock { lines }.sorted(), wanted.sorted(), why)
    }
}

/// 测试里的 `CostStore` 都从这里来：不开后台扫描，也写不到真实的 cost.log。
func testCostStore(log: CostLog = CostLog(), launch: @escaping (Int) -> Void = { _ in }) -> CostStore {
    CostStore(standIn: .init(launch: launch, log: log.write))
}

/// 真的 `CostStore`，只把后台扫描换成记账：`started` 是开过的每一轮的代次，扫描结果由测试交回去。
private final class Run {
    private(set) var started: [Int] = []
    let log = CostLog()
    private(set) lazy var store = testCostStore(log: log) { [unowned self] in started.append($0) }

    /// 和 App 启动一样：读回旧缓存，开第一轮。
    init(loaded: CostStore.Cache = CostStore.Cache()) {
        store.restoreCache(loaded)
        store.rescan()
    }

    /// 手上这轮（没有就先开一轮）扫完交回。`began` 是开始的时刻，`generation` 用来冒充旧的一轮。
    @discardableResult
    func finish(_ cache: CostStore.Cache, began: Date? = nil, at date: Date = now, unread: Set<CostProvider> = [], finished: Bool = true, generation: Int? = nil) -> Bool {
        if !store.scanInFlight { store.rescan() }
        let scan = CostStore.ScanResult(cache: cache, dirty: true, incompleteRoots: Set(unread.map { "/fixture/" + unreadRoot($0) }), unread: unread,
                                        day: CostParse.dayKey(began ?? date), finished: finished)
        return store.applyScanResult(scan, generation: generation ?? started.last!, expectedTimeZone: CostParse.timeZone.identifier, now: date)
    }
}

private func unreadRoot(_ provider: CostProvider) -> String { "\(provider.rawValue)-records" }

private func finishedRun() -> Run {
    let run = Run()
    expectTrue(run.finish(cache(full)), "a finished scan is accepted")
    return run
}

/// 把一份缓存交给真的 `CostStore` 数完，取它发布的结果。别的测试组核对金额也走这里。
func publishedSpend(_ cache: CostStore.Cache, now: Date, selection: [String: String] = [:]) -> SpendResult {
    let run = Run()
    run.store.setSpendAccounts(selection)
    expectTrue(run.finish(cache, at: now), "the cache belongs to the current time zone")
    return run.store.result(at: now)!
}

// MARK: 三个出口：界面、设置、手机

private func vm(_ store: CostStore, _ period: CostPeriod, at date: Date = now) -> CostVM {
    CostVM.make(store.result(at: date), period: period, now: date)
}
private func phone(_ store: CostStore, _ period: CostPeriod, at date: Date = now) -> RemoteCost {
    let m = RemoteStateBridge.costMessage(store.result(at: date), period: period, now: date), mac = vm(store, period, at: date)
    // 手机端对不齐就断开（UsageModels.kt 的 validate）。
    expectTrue(m.days.count == m.dayLabels.count && m.providers.allSatisfy { $0.daily.count == m.days.count }, "the phone's days, labels and daily values line up")
    // 手机上的每个数都是 Mac 写得出来的那个；Mac 写「—」的一个也不发。
    for sent in m.providers {
        let shown = mac.providers.first { $0.name == sent.name }
        expectEqual(sent.daily.map(Optional.some), shown?.days.map(\.known), "the phone and the Mac agree on every day")
        expectEqual(sent.total, shown?.known, "the phone and the Mac agree on the total")
    }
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
        expectTrue(v.knownTotal == nil && v.knownDay(0) == nil && !v.comparable, "\(why): the total and the days are unknown, not zero (\(period))")
        expectTrue(v.today == nil && v.weekChange == nil && v.updatedMinutes == nil, "\(why): no today or weekly change (\(period))")
        Lang.$parsing.withValue(.zh) { expectEqual(v.notice, .counting, "\(why): pages and blocks say counting"); expectEqual(NoticeSpec.counting.title, "正在统计", "in these words") }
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
    expectCounting(testCostStore(), "nothing read yet")
    let run = Run(loaded: cache(full))
    expectCounting(run.store, "a compatible cache from an earlier run")
    run.store.setSpendAccounts(["claude": a])
    expectCounting(run.store, "choosing an account before the first count")
    run.store.setSpendAccounts([:])
    run.finish(cache(full))
    expectTotals(run.store, week: 60, month: 100, today: 25, "the first finished scan")
}

private func testPartialScan() {
    // 真实合计 $100，读到一半只有今天的 $10。
    let run = Run(), partial = cache([row(0, 10, account: a)])
    expectFalse(run.finish(partial, finished: false), "a stopped scan is not accepted")
    expectCounting(run.store, "only $10 of $100 read")
    run.store.setSpendAccounts(["claude": a])
    expectCounting(run.store, "choosing an account half way")
    run.store.setSpendAccounts([:])
    run.finish(cache(full))
    expectTotals(run.store, week: 60, month: 100, today: 25, "after the scan finishes")
}

private func testRoutineRescan() {
    let run = finishedRun(), store = run.store, old = store.result(at: now)
    store.rescan()
    expectTrue(store.scanInFlight, "a routine rescan is running")
    expectEqual(store.result(at: now), old, "a routine rescan leaves the finished result alone")
    expectFalse(run.finish(cache([row(0, 10)]), finished: false), "a stopped routine rescan is not accepted")
    expectEqual(store.result(at: now), old, "a stopped routine rescan changes nothing")
    expectTotals(store, week: 60, month: 100, today: 25, "while rescanning")
    Lang.$parsing.withValue(.zh) { expectEqual(vm(store, .week).periodName, "近 7 天", "rescanning adds no mark") }

    // 换上新结果的全过程里，只见得到旧的一整份或新的一整份。
    var seen: [SpendResult?] = []
    let watch = store.objectWillChange.sink { seen.append(store.result(at: now)) }
    let later = now.addingTimeInterval(600)
    run.finish(cache(full + [row(0, 20, account: a)]), at: later)
    watch.cancel()
    expectTrue(!seen.isEmpty && seen.allSatisfy { $0 == old }, "nothing but the old result is visible until the swap")
    expectTotals(store, week: 80, month: 120, today: 45, at: later, "both periods swap together")
}

private func testFolderChange() {
    let run = finishedRun(), store = run.store, old = run.started.last!
    store.setSpendFolders([SpendFolder(provider: .codex, path: "/fixture/extra")])
    expectCounting(store, "folders changed")
    expectFalse(run.finish(cache(full), generation: old), "a scan of the old folders is rejected")
    expectCounting(store, "after a scan of the old folders returns")
    store.setSpendAccounts(["claude": a])
    expectCounting(store, "choosing an account cannot bring back the old folders")
    store.setSpendAccounts([:])
    run.finish(cache([row(0, 7)]))
    expectTotals(store, week: 7, month: 7, today: 7, "the new folders are counted")
}

private func testAccountChange() {
    let run = finishedRun(), store = run.store
    store.setSpendAccounts(["claude": b])
    expectTotals(store, week: 35, month: 75, today: 0, "another account is recomputed from the finished scan")
    store.setSpendAccounts(["claude": a, "codex": a])
    expectTotals(store, week: 25, month: 25, today: 25, "account filters apply to both periods")
    Lang.$parsing.withValue(.zh) {
        expectTrue(settings(store, .month, .claude).labels[""]?.contains("$65.00") == true, "settings keep listing every account")
        expectTrue(settings(store, .week, .claude).labels[""]?.contains("$25.00") == true, "settings follow the chosen period")
    }
    // 读到一半时换账号，仍按上一份数完的重算，不掺进新读到的。
    run.finish(cache([row(0, 10, account: a)]), finished: false)
    store.setSpendAccounts([:])
    expectTotals(store, week: 60, month: 100, today: 25, "changing accounts during a rescan uses the finished scan only")
}

private func testTimeZoneChange() {
    let run = finishedRun(), store = run.store, old = cache(full), before = run.started.last!
    defer { CostParse.timeZone = plus9 }
    CostParse.timeZone = TimeZone(secondsFromGMT: 8 * 3600)!        // 同一天，只有时区不同
    expectCounting(store, "the time zone changed but the timer has not fired")
    store.refreshForClockTick(now: now)
    expectCounting(store, "the time zone changed")
    expectFalse(run.finish(old, generation: before), "a scan in the old time zone is rejected")
    expectFalse(run.finish(old), "day keys of the old time zone are rejected")
    expectCounting(store, "after the old scan returns")
    run.finish(cache(full))
    expectTotals(store, week: 60, month: 100, today: 25, "recounted in the new time zone")

    // 扫到一半换了时区：回来的那轮作废。
    store.rescan()
    CostParse.timeZone = plus9
    expectFalse(run.finish(cache(full)), "a scan that saw the change is rejected even before the timer fires")
    expectCounting(store, "a time zone change noticed by a returning scan")
}

private func testDayChange() {
    let run = finishedRun(), store = run.store, tomorrow = now.addingTimeInterval(86_400), yesterday = cache(full)
    expectCounting(store, at: tomorrow, "past midnight before the timer fires")
    store.refreshForClockTick(now: now.addingTimeInterval(60))
    expectTotals(store, week: 60, month: 100, today: 25, "the timer does nothing within the same day")
    store.refreshForClockTick(now: tomorrow)
    expectCounting(store, at: tomorrow, "a new day")
    expectCounting(store, "yesterday's result is gone")
    store.setSpendAccounts(["claude": a])
    expectCounting(store, at: tomorrow, "choosing an account on a new day")
    store.setSpendAccounts([:])
    // 零点前开始、零点后才数完：缓存收下，金额不显示，接着补一轮。
    let rounds = run.started.count
    expectTrue(run.finish(yesterday, began: now, at: tomorrow), "the work is kept")
    expectTrue(store.scanInFlight && run.started.count == rounds + 1, "another round starts at once")
    expectCounting(store, at: tomorrow, "a scan that began yesterday")
    store.setSpendAccounts(["claude": a])
    expectCounting(store, at: tomorrow, "choosing an account after a scan that began yesterday")
    store.setSpendAccounts([:])
    run.finish(yesterday, at: tomorrow)
    expectTotals(store, week: 60, month: 100, today: 0, at: tomorrow, "recounted for the new day")
}

private func testUnread() {
    // 什么都没读到：不是 0，也不是没有记录。
    let run = Run(), store = run.store
    run.finish(cache([]), unread: [.claude])
    for period in CostPeriod.allCases {
        let v = vm(store, period), message = phone(store, period)
        expectTrue(!v.scanning && v.providers.isEmpty && v.today == nil, "nothing could be read: no amount")
        expectTrue(v.knownTotal == nil && v.knownDay(0) == nil && !v.comparable, "nothing could be read: unknown, not zero")
        expectTrue(message.scanning && message.providers.isEmpty, "the phone never gets a zero for unread records")
        Lang.$parsing.withValue(.zh) {
            expectEqual(v.notice?.title, "部分记录未读取", "nothing could be read: says so")
            expectEqual(settings(store, period, .claude).detail, "部分记录未读取", "settings say so instead of no records")
            expectEqual(settings(store, period, .codex).detail, "本期无记录", "other providers are unaffected")
        }
    }
    // Claude 读到了，Codex 没读到。
    run.finish(cache([row(0, 25, account: a), row(8, 10, account: a)]), unread: [.codex])
    Lang.$parsing.withValue(.zh) {
        for period in CostPeriod.allCases {
            let v = vm(store, period), codex = v.providers[1]
            expectEqual(v.knownTotal, period == .week ? 25 : 35, "the readable part is shown")
            expectTrue(v.periodName.contains("部分未读取"), "the total is marked as missing records")
            expectTrue(codex.known == nil && codex.zeroNote == "部分记录未读取", "an unread provider is not a zero")
            expectEqual(v.knownDay(0), nil, "a day without readable records is not a zero")
            expectTrue(v.today == nil && v.weekChange == nil && !v.comparable, "today and every comparison are withheld")
            expectTrue(v.only([.claude]).unread == false && v.only([.codex]).unread, "a filtered block carries its own mark")
            expectTrue(phone(store, period).scanning && phone(store, period).providers.isEmpty, "the phone never gets a low total")
        }
    }
    // 读到的那部分是 0：设置里也写「—」。
    run.finish(cache([row(0, 0, .codex, account: b)]), unread: [.codex])
    Lang.$parsing.withValue(.zh) {
        let labels = settings(store, .week, .codex).labels
        expectTrue(labels[""]?.hasSuffix("· —") == true && labels[b]?.hasSuffix("· —") == true, "settings do not write an unread zero, got \(labels)")
    }
    // 读全了就换掉；同一天里再遇到读不到的，留着读全的那份。
    run.finish(cache(full))
    expectTotals(store, week: 60, month: 100, today: 25, "a complete scan replaces an unread one")
    let complete = store.result(at: now)
    expectTrue(run.finish(cache([row(0, 10)]), unread: [.codex]), "the scan itself is kept")
    expectEqual(store.result(at: now), complete, "a scan with unread records never replaces a complete result")
    expectFalse(store.incompleteRoots.isEmpty, "settings still report the unread records")
    store.setSpendAccounts(["claude": a])
    expectTotals(store, week: 25 + 35, month: 25 + 35, today: 25, "accounts are recomputed from the complete scan")
    // 同一个目录一直读不到只记一次，读全过再坏才再记。
    run.log.expect([CostProvider.claude, .codex, .codex].map { "cost scan incomplete: \(unreadRoot($0)); kept existing totals" },
                   "each newly unread root is logged once, to the stand-in")
}

/// 没读到的是哪一家就只怪哪一家：别家都没有记录时，只看 Claude 的积木不说「没读到」。
private func testUnreadFilter() {
    let run = Run(), store = run.store
    for (unread, rows) in [(Set([CostProvider.codex]), [CostRow]()), ([.codex, .antigravity], []), ([.codex], [row(0, 4, .antigravity)])] {
        run.finish(cache(rows), unread: unread)
        for period in CostPeriod.allCases {
            let all = vm(store, period), claude = all.only([.claude]), codex = all.only([.codex]), both = all.only([.claude, .codex])
            expectEqual(all.unreadSources, unread, "the page data names the sources that were not read")
            expectTrue(!claude.unread && codex.unread && both.unread, "a filtered block only speaks for its own sources")
            expectEqual([claude, codex, both].map(\.notice), rows.isEmpty ? [.noRecords, .unread, .unread] : [nil, nil, nil], "and words its notice by them")
            expectEqual(claude.knownTotal, rows.isEmpty ? nil : 0, "a source that was read but not used is a real zero")
            expectEqual(codex.knownTotal, nil, "one that was not read is unknown")
        }
    }
}

private func testUnpriced() {
    let run = Run(), store = run.store
    run.finish(cache([row(0, 25, account: a)], missing: [.codex: [b: [0: 3]]]))
    Lang.$parsing.withValue(.zh) {
        let codex = vm(store, .week).providers[1]
        expectTrue(codex.known == nil && codex.zeroNote == "3 条缺价未计", "requests without a price are not a zero")
        expectEqual(vm(store, .week).knownTotal, 25, "priced spend is unaffected")
        expectFalse(vm(store, .week).comparable, "shares and the peak day need complete amounts")
        expectTrue(settings(store, .week, .codex).labels[b]?.hasSuffix("· —") == true, "settings do not write a zero either")
        store.setSpendAccounts(["claude": b])
        expectTrue(vm(store, .week).knownTotal == nil && vm(store, .week).today == nil, "only unpriced usage left: unknown, not zero")
        expectTrue(vm(store, .week).knownDay(0) == 0, "days without any usage are a real zero")
        store.setSpendAccounts(["claude": b, "codex": a])
        expectEqual(vm(store, .week).knownTotal, 0, "an account without unpriced requests is a real zero")
        expectTrue(vm(store, .week).comparable, "and can be compared")
    }
}

/// 本周比上周：哪一周有缺价的用量都不比，不把缺价当成少花。
private func testWeekChange() {
    func change(_ rows: [CostRow], _ missing: [CostProvider: [String: [Int: Int]]] = [:], selection: [String: String] = [:]) -> Double? {
        let result = publishedSpend(cache(rows, missing: missing), now: now, selection: selection)
        let seen = CostPeriod.allCases.map { CostVM.make(result, period: $0, now: now).weekChange }
        expectEqual(seen[0], seen[1], "both periods show the same comparison")
        return seen[0]
    }
    let both = [row(0, 10, account: a), row(8, 20, account: a)]
    expectEqual(change(both), -0.5, "two complete weeks are compared")
    expectEqual(change([row(8, 20, account: a)]), -1, "a week without any use is a real 100% drop")
    expectEqual(change([row(8, 20, account: a)], [.claude: [a: [0: 4]]]), nil, "only unpriced requests this week: not a 100% drop")
    expectEqual(change(both, [.codex: [b: [6: 1]]]), nil, "unpriced usage this week")
    expectEqual(change(both, [.claude: [a: [13: 1]]]), nil, "unpriced usage last week")
    expectEqual(change(both, [.claude: [a: [14: 1]]]), -0.5, "older unpriced usage does not matter")
    expectEqual(change(both, [.claude: [b: [0: 1]]], selection: ["claude": a]), -0.5, "nor does another account's")
}

/// 昨天有金额、今天只有缺价的用量：Mac 和手机都说不知道，不发 0。
private func testUnknownDay() {
    for provider in [CostProvider.claude, .codex] {
        let run = Run(), store = run.store
        run.finish(cache([row(1, 10, provider)], missing: [provider: ["unknown": [0: 2]]]))
        for period in CostPeriod.allCases {
            expectEqual(vm(store, period).knownTotal, 10, "yesterday's amount is shown")
            expectEqual(vm(store, period).today, nil, "today is unknown on the Mac")
            expectTrue(phone(store, period).scanning && phone(store, period).providers.isEmpty, "the phone does not get a zero for today")
        }
    }
    let run = Run(), store = run.store
    // 一家今天有金额、另一家今天缺价：Mac 的合计写得出来，但手机要按家发每天的数。
    run.finish(cache([row(1, 10), row(0, 5, .codex)], missing: [.claude: ["unknown": [0: 2]]]))
    expectEqual(vm(store, .week).today, 5, "the priced part of today is shown")
    expectTrue(phone(store, .week).scanning, "one provider's unknown day is enough")
    // 当天有算出来的金额：两边都写这个数。
    run.finish(cache([row(0, 10)], missing: [.claude: ["unknown": [0: 2]]]))
    expectEqual(vm(store, .week).today, 10, "a partly priced day shows the priced part")
    expectEqual(phone(store, .week).providers.first?.daily.last, 10, "and the phone sends the same number")
    // 缺价的那天只在本月里：近 7 天照发，本月不发。
    run.finish(cache([row(0, 10)], missing: [.claude: ["unknown": [10: 2]]]))
    expectTrue(!phone(store, .week).scanning && phone(store, .month).scanning, "only the period with the unknown day is withheld")
    // Antigravity 不发给手机，它缺价不影响手机。
    run.finish(cache([row(0, 10)], missing: [.antigravity: ["unknown": [0: 2]]]))
    expectTrue(!phone(store, .week).scanning && vm(store, .week).providers[2].known == nil, "a provider the phone never gets does not matter")
}

private func testNoRecords() {
    let run = Run(), store = run.store
    run.finish(cache([]))
    for period in CostPeriod.allCases {
        let v = vm(store, period), message = phone(store, period)
        expectTrue(!v.scanning && !v.unread && v.providers.isEmpty && v.today == nil, "no records is a finished result without amounts")
        expectTrue(!message.scanning && message.providers.isEmpty && message.updatedAt != nil, "the phone is told counting is done")
        Lang.$parsing.withValue(.zh) {
            expectEqual(v.notice?.title, "还没有可以统计的记录", "no records says so")
            expectEqual(settings(store, period, .claude).detail, "本期无记录", "settings say so")
        }
    }
    // 只有 Antigravity（不发给手机）：手机照样收到数完的消息。
    run.finish(cache([row(0, 5, .antigravity)]))
    expectEqual(vm(store, .week).knownTotal, 5, "Antigravity alone is shown on the Mac")
    expectTrue(!phone(store, .week).scanning && phone(store, .week).providers.allSatisfy { $0.total == 0 }, "the phone gets a finished message")
    // 有记录、这段时间没花，是真的 0。
    run.finish(cache([row(40, 5)]))
    expectTotals(store, week: 0, month: 0, today: 0, "records outside the period are a real zero")
}

/// 扫的时候时区变了又变回来，定时器一次也没撞见：这轮作废，要接着重数，不能停在「正在扫描」。
private func testTimeZoneFlip() {
    let run = finishedRun(), store = run.store
    store.rescan()
    let rounds = run.started.count, current = run.started.last!
    CostParse.timeZone = TimeZone(secondsFromGMT: 8 * 3600)!
    let flipped = cache(full)                                        // 这轮按 +8 归了日
    CostParse.timeZone = plus9
    expectFalse(run.finish(flipped), "a scan in a time zone that came and went is rejected")
    expectTrue(store.scanInFlight, "the recount is running")
    expectEqual(run.started.count, rounds + 1, "the recount starts at once, exactly once")
    expectEqual(run.started.last, current, "nothing was invalidated")
    expectTotals(store, week: 60, month: 100, today: 25, "the finished result stays meanwhile")
    expectTrue(run.finish(cache(full + [row(0, 20)])), "the recount is accepted")
    expectFalse(store.scanInFlight, "and ends the scan")
    expectTotals(store, week: 80, month: 120, today: 45, "the recount is shown")
}

/// 旧的一轮晚回来：新的一轮还在跑，不能被它标成跑完，也不多开一轮。
private func testOldScanReturns() {
    let run = Run(), store = run.store, old = run.started.last!
    store.setSpendFolders([SpendFolder(provider: .codex, path: "/fixture/extra")])
    let rounds = run.started.count
    for finished in [false, true] {
        expectFalse(run.finish(cache(full), finished: finished, generation: old), "an old scan is rejected")
        expectTrue(store.scanInFlight && run.started.count == rounds, "the newer scan keeps running")
    }
    expectTrue(run.finish(cache(full)), "the newer scan is accepted")
    expectFalse(store.scanInFlight, "and ends the scan")
}

/// 左栏的「今天」：数完才有金额；还没数完写「正在统计」；没有记录、没读到时整行不出。全从真页面画出来比。
/// 三种尺寸分别走带鱼屏原版页、横排和竖排的网格页。
@MainActor private func testTodayRow() {
    let snapshot = QuotaSnapshot(items: [], generatedAt: now, updatedAt: [:])
    func page(_ store: CostStore, _ size: CGSize) -> Pixels {
        let settings = SettingsStore(backend: MemoryBackend())
        settings.boardTargetSize = size
        settings.selectBoardPage(role: .quota)
        let root = RootView(settings: settings, music: NowPlayingStore(allowed: []), quota: QuotaStore(snapshot: snapshot), cost: store, fixedNow: now)
        return draw(root.frame(width: size.width, height: size.height))
    }
    let empty = Run(), unread = Run(), zero = Run(), counted = finishedRun()
    empty.finish(cache([]))
    unread.finish(cache([row(0, 25)]), unread: [.codex])
    zero.finish(cache([row(40, 5)]))
    for size in [CGSize(width: 2304, height: 528), CGSize(width: 1280, height: 720), CGSize(width: 720, height: 1280)] {
        let absent = page(empty.store, size), counting = page(testCostStore(), size)
        expectFalse(counting.same(absent), "counting is said at \(size)")
        expectTrue(page(Run(loaded: cache(full)).store, size).same(counting), "a cache from an earlier run adds nothing at \(size)")
        expectTrue(page(unread.store, size).same(absent), "no row, text or gap for a low amount at \(size)")
        let amount = page(counted.store, size), none = page(zero.store, size)
        expectFalse([amount, none].contains { $0.same(absent) || $0.same(counting) } || amount.same(none), "an amount and a real zero are shown at \(size)")
    }
}

/// 日志只进替身，真实的出口一次也没调用（数内存里的次数，不读主人的日志）；行数也对：同一个目录一直读不到只写一行，别的事一行也不写。
private func testLogOutlet() {
    let run = Run(), line = { (p: CostProvider) in "cost scan incomplete: \(unreadRoot(p)); kept existing totals" }
    run.finish(cache(full))
    run.store.setSpendAccounts(["claude": a])
    run.store.refreshForClockTick(now: now)
    run.finish(cache(full), finished: false)
    run.log.expect([], "a readable scan, another account or a stopped scan writes nothing")
    for _ in 1...3 { run.finish(cache(full), unread: [.claude]) }
    run.log.expect([line(.claude)], "one line while the folder stays unread")
    run.finish(cache(full)); run.finish(cache(full), unread: [.claude])
    run.log.expect([line(.claude), line(.claude)], "and one more when it breaks again")
    expectEqual(CostStore.logWrites.value, 0, "nothing in this run has written the real cost.log")
}

/// 直接造的 `CostStore` 会写主人真实的 cost.log；各组都要从 `testCostStore()` 拿。
private func testNoBareStore() {
    let folder = URL(fileURLWithPath: #filePath).deletingLastPathComponent(), bare = "CostStore" + "()"
    let files = try! FileManager.default.contentsOfDirectory(at: folder, includingPropertiesForKeys: nil).filter { $0.pathExtension == "swift" }
    expectTrue(files.count > 1, "the test sources are readable")
    for file in files {
        let calls = try! String(contentsOf: file, encoding: .utf8).replacingOccurrences(of: "test" + bare, with: "")
        expectFalse(calls.contains(bare), "\(file.lastPathComponent) must use testCostStore(), a bare store writes the real cost.log")
    }
}

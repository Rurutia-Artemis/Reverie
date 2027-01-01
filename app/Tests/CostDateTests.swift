import Foundation

func runCostDateTests() throws {
    try testAntigravityDatesOnReprice()
    try testAntigravityWithoutBirthDate()
    try testAntigravityFutureStepOnReprice()
}

private func testAntigravityDatesOnReprice() throws {
    let model = "gemini-test-mtime"
    let previousPrices = Pricing.dynamicSnapshot()
    defer { Pricing.setDynamicTable(previousPrices) }
    func price(_ input: Double) {
        Pricing.setDynamicTable([model: Price(input: input, output: 0, cacheRead: 0, cacheWrite: 0)])
    }
    try withAgyFixture { home, dir in
        let url = dir.appendingPathComponent("session.db")
        let now = Date()
        let dates = [now.addingTimeInterval(-2 * 86_400), now.addingTimeInterval(-86_400)]
        let birth = now
        let birthDay = CostParse.dayKey(birth)
        func scan(_ cache: CostStore.Cache) -> CostStore.ScanResult {
            CostStore.scan(from: cache, home: home.path, now: now)
        }
        func rows(_ result: CostStore.ScanResult) -> [CostRow] {
            result.cache.files.values.flatMap(\.rows)
        }
        withTestSQLite(at: url) { database in
            executeTestSQLite(database, "CREATE TABLE gen_metadata (idx INTEGER PRIMARY KEY, data BLOB);")
            executeTestSQLite(database, agyInsert(0, model: model))
        }
        try setDatabaseDate(url, modified: dates[0], created: birth)
        price(2)
        let first = scan(.init())
        expectEqual(rows(first).map(\.day), [birthDay], "creation date is valid even when it is later than mtime")
        expectEqual(rows(first).map(\.usd), [2], "first request is counted")

        withTestSQLite(at: url) { executeTestSQLite($0, agyInsert(1, model: model)) }
        try setDatabaseDate(url, modified: dates[1], created: birth)
        let initial = scan(first.cache)
        expectEqual(rows(initial).map(\.day), [birthDay], "both append operations use the stable creation date")
        expectEqual(rows(initial).map(\.usd), [4], "both requests are on the same stable date")
        expectEqual(rows(initial), CostStore.fullScanRows(home: home.path), "incremental file-date accounting matches an empty-cache scan")
        let serialized = try JSONDecoder().decode(CostStore.Cache.self, from: JSONEncoder().encode(initial.cache))
        price(4)
        let repriced = scan(serialized)
        expectEqual(rows(repriced).map(\.usd), [8], "dynamic price changes the amount but not the stable day")
        expectEqual(rows(repriced), CostStore.fullScanRows(home: home.path), "file-date repricing matches an empty-cache scan")
        expectEqual(repriced.cache.files.values.first?.usesModifiedDate, nil, "known birth times do not depend on mtime")

        var legacy = repriced.cache
        let key = legacy.files.keys.first!
        legacy.files[key]?.sqliteDateVersion = 1
        legacy.files[key]?.rows[0].day = CostParse.dayKey(dates[1])
        let migrated = scan(legacy)
        expectTrue(migrated.dirty, "old SQLite date logic migrates without changing prices or the database")
        expectEqual(rows(migrated), rows(repriced), "migration discards obsolete mtime overrides")
        expectEqual(migrated.cache.files[key]?.usesModifiedDate, nil, "migration recognizes the stable date")
        expectFalse(scan(migrated.cache).dirty, "steady prices and dates do not rewrite the cache")
    }
}

private func testAntigravityWithoutBirthDate() throws {
    let previousPrices = Pricing.dynamicSnapshot()
    defer { Pricing.setDynamicTable(previousPrices) }
    let model = "gemini-test-no-birth"
    func setPrice(_ input: Double) {
        Pricing.setDynamicTable([model: Price(input: input, output: 0, cacheRead: 0, cacheWrite: 0)])
    }
    try withAgyFixture { home, dir in
        let url = dir.appendingPathComponent("session.db")
        let now = Date()
        let day1 = now.addingTimeInterval(-2 * 86_400)
        let day2 = now.addingTimeInterval(-86_400)
        func scan(_ cache: CostStore.Cache) -> CostStore.ScanResult {
            CostStore.scan(from: cache, home: home.path, now: now, readBirthDate: { _ in nil })
        }
        func rows(_ scan: CostStore.ScanResult) -> [CostRow] {
            scan.cache.files.values.flatMap(\.rows)
        }
        func checkFull(_ result: CostStore.ScanResult, day: Date, usd: Double) {
            let full = CostStore.fullScanRows(home: home.path, readBirthDate: { _ in nil })
            expectEqual(rows(result), full, "mtime-only scan matches an empty cache")
            expectEqual(full.map(\.day), [CostParse.dayKey(day)], "all fallback requests use the current mtime date")
            expectEqual(full.map(\.usd), [usd], "all requests are billed exactly once")
        }

        withTestSQLite(at: url) { db in
            executeTestSQLite(db, "CREATE TABLE gen_metadata (idx INTEGER PRIMARY KEY, data BLOB);")
            executeTestSQLite(db, agyInsert(0, model: model))
        }
        try setDatabaseDate(url, modified: day1, created: now)
        setPrice(2)
        let first = scan(.init())
        expectEqual(first.cache.files.values.first?.usesModifiedDate, true, "missing birth and internal dates depend on mtime")
        checkFull(first, day: day1, usd: 2)

        withTestSQLite(at: url) { executeTestSQLite($0, agyInsert(1, model: model)) }
        try setDatabaseDate(url, modified: day2, created: now)
        let saved = try JSONDecoder().decode(CostStore.Cache.self, from: JSONEncoder().encode(first.cache))
        let appended = scan(saved)
        checkFull(appended, day: day2, usd: 4)
        expectEqual(rows(appended).map(\.requests), [2], "cross-day append neither drops nor duplicates old requests")

        setPrice(4)
        let repriced = scan(appended.cache)
        checkFull(repriced, day: day2, usd: 8)
        expectEqual(rows(repriced).map(\.day), rows(appended).map(\.day), "price changes do not move the billing date")
        expectFalse(scan(repriced.cache).dirty, "unchanged mtime and price can reuse the cache")

        try setDatabaseDate(url, modified: now, created: now)
        checkFull(scan(repriced.cache), day: now, usd: 8)
    }
}

private func testAntigravityFutureStepOnReprice() throws {
    let previousPrices = Pricing.dynamicSnapshot()
    defer { Pricing.setDynamicTable(previousPrices) }
    let model = "gemini-test-trajectory"
    func price(_ input: Double) {
        Pricing.setDynamicTable([model: Price(input: input, output: 0, cacheRead: 0, cacheWrite: 0)])
    }
    try withAgyFixture { home, dir in
        let url = dir.appendingPathComponent("session.db")
        let now = Date()
        let day1 = now.addingTimeInterval(-2 * 86_400)
        let day2 = now.addingTimeInterval(-86_400)
        withTestSQLite(at: url) { db in
            executeTestSQLite(db, "CREATE TABLE gen_metadata (idx INTEGER PRIMARY KEY, data BLOB);")
            executeTestSQLite(db, "CREATE TABLE steps (idx INTEGER PRIMARY KEY, metadata BLOB);")
            executeTestSQLite(db, "CREATE TABLE trajectory_metadata_blob (id TEXT PRIMARY KEY, data BLOB);")
            executeTestSQLite(db, "INSERT INTO trajectory_metadata_blob VALUES ('main', \(agyTimestampBlob(day1, field: 2)));")
            executeTestSQLite(db, agyInsert(0, model: model, step: "1"))
        }
        try setDatabaseDate(url, modified: day1, created: now)
        price(2)
        let first = CostStore.scan(from: .init(), home: home.path, now: now)
        expectEqual(first.cache.files.values.first?.rows.map(\.day), [CostParse.dayKey(day1)],
                    "the early request uses the conversation timestamp before there are any steps")

        withTestSQLite(at: url) { db in
            executeTestSQLite(db, "INSERT INTO steps VALUES (5, \(agyTimestampBlob(day2, field: 1)));")
            executeTestSQLite(db, agyInsert(1, model: model, step: "5"))
        }
        try setDatabaseDate(url, modified: day2, created: now)
        let incremental = CostStore.scan(from: first.cache, home: home.path, now: now)
        let incrementalRows = incremental.cache.files.values.flatMap(\.rows)
        expectEqual(incrementalRows.map(\.usd), [2, 2], "incremental scan initially bills one request on each day")
        expectEqual(incrementalRows, CostStore.fullScanRows(home: home.path), "empty-cache scan cannot date the early request from a later step")

        price(4)
        let repriced = CostStore.scan(from: incremental.cache, home: home.path, now: now)
        let rows = repriced.cache.files.values.flatMap(\.rows)
        expectEqual(rows.map(\.day), [day1, day2].map(CostParse.dayKey), "repricing retains both original days")
        expectEqual(rows.map(\.requests), [1, 1], "repricing retains one request per day")
        expectEqual(rows.map(\.usd), [4, 4], "only the price changes")
        expectEqual(rows, CostStore.fullScanRows(home: home.path), "repriced scan still matches an empty-cache scan")
    }
}

func testTimeZoneAwarenessAndCacheCompatibility() {
    let saved = CostParse.timeZone
    defer { CostParse.timeZone = saved }
    let instant = CostParse.date("2026-12-07T15:30:00Z")!
    CostParse.timeZone = TimeZone(identifier: "Asia/Tokyo")!
    expectEqual(CostParse.dayKey(instant), 20261208, "15:30Z is Dec 8 in Tokyo")
    CostParse.timeZone = TimeZone(identifier: "America/New_York")!
    expectEqual(CostParse.dayKey(instant), 20261207, "15:30Z is still Dec 7 in New York")

    let legacyCache = CostStore.Cache(version: CostStore.Cache().version, pricing: Pricing.version, timeZone: nil, files: [:], dynamicPrices: [:])
    expectTrue(CostStore.cacheCompatible(legacyCache, currentTimeZone: "Asia/Tokyo"),
               "legacy cache without timeZone stays valid in Tokyo")
    expectFalse(CostStore.cacheCompatible(legacyCache, currentTimeZone: "America/New_York"),
                "legacy Tokyo cache invalidates outside Tokyo")
    let nyCache = CostStore.Cache(version: CostStore.Cache().version, pricing: Pricing.version, timeZone: "America/New_York", files: [:], dynamicPrices: [:])
    expectTrue(CostStore.cacheCompatible(nyCache, currentTimeZone: "America/New_York"),
               "matching timeZone cache is reused")
    expectFalse(CostStore.cacheCompatible(nyCache, currentTimeZone: "Asia/Shanghai"),
                "changing timeZone invalidates cache")

    // scan 入口遇时区不匹配的旧缓存必须从新时区重扫，且不保留旧时区归日。
    let fm = FileManager.default
    let home = fm.temporaryDirectory.appendingPathComponent("reverie-tz-\(UUID())").resolvingSymlinksInPath()
    defer { try? fm.removeItem(at: home) }
    let folder = home.appendingPathComponent(".claude/projects")
    try! fm.createDirectory(at: folder, withIntermediateDirectories: true)
    let file = folder.appendingPathComponent("s.jsonl")
    let line = #"{"timestamp":"2026-12-07T15:30:00Z","message":{"id":"m1","model":"claude-opus-4-6","usage":{"input_tokens":1000000,"output_tokens":0}}}"# + "\n"
    try! line.write(to: file, atomically: true, encoding: .utf8)
    let now = CostParse.date("2026-12-07T16:00:00Z")!
    try! fm.setAttributes([.modificationDate: now], ofItemAtPath: file.path)

    CostParse.timeZone = TimeZone(identifier: "Asia/Tokyo")!
    let tokyoScan = CostStore.scan(from: CostStore.Cache(), home: home.path, now: now)
    expectEqual(tokyoScan.cache.timeZone, "Asia/Tokyo", "scan tags cache with Tokyo timezone")
    expectEqual(tokyoScan.cache.files.values.first?.rows.first?.day, 20261208, "Tokyo scan buckets 15:30Z into Dec 8")

    CostParse.timeZone = TimeZone(identifier: "America/New_York")!
    let nyScan = CostStore.scan(from: tokyoScan.cache, home: home.path, now: now)
    expectEqual(nyScan.cache.timeZone, "America/New_York", "scan resets stale Tokyo cache to New York")
    expectEqual(nyScan.cache.files.values.first?.rows.first?.day, 20261207, "New York scan re-buckets 15:30Z into Dec 7")

    // 运行期切换时区：清空旧汇总并显示统计中（不发布假 $0），且丢弃旧代次在途扫描结果。
    CostParse.timeZone = TimeZone(identifier: "Asia/Tokyo")!
    let store = testCostStore()
    /// 两个周期各自真的取一遍：没有结果时只能是统计中，没有合计也没有明细。
    func expectNoAmounts(at date: Date, _ why: String) {
        expectTrue(store.result(at: date) == nil, why)
        for period in CostPeriod.allCases {
            let vm = CostVM.make(store.result(at: date), period: period, now: date)
            expectEqual(vm.period, period, "\(why): the asked period is read")
            expectTrue(vm.scanning && vm.providers.isEmpty && vm.knownTotal == nil && vm.today == nil, "\(why) (\(period))")
        }
    }
    func expectAmounts(month days: Int, today: Int, _ why: String) {
        guard let result = store.result(at: now) else { expectTrue(false, "\(why): no result"); return }
        let week = result.period(.week).summary, month = result.period(.month).summary
        expectEqual(week.period, .week, "\(why): week"); expectEqual(month.period, .month, "\(why): month")
        expectEqual(week.days.count, 7, "\(why): the week has seven days")
        expectEqual(month.days.first, 20261201, "\(why): the month starts on the 1st")
        expectEqual(month.days.count, days, "\(why): the month runs through today")
        for summary in [week, month] {
            expectEqual(summary.days.last, today, "\(why): ends today")
            expectEqual(summary.providers.first?.daily.last, 5, "\(why): the request is on today")
        }
        expectEqual(result.totals.day, today, "\(why): totals use the same day")
        expectEqual(result.totals.today.known, 5, "\(why): today's total")
        for period in CostPeriod.allCases { expectFalse(CostVM.make(result, period: period, now: now).scanning, "\(why): not counting") }
    }
    let appliedTokyo = store.applyScanResult(tokyoScan, generation: 0, expectedTimeZone: "Asia/Tokyo", now: now)
    expectTrue(appliedTokyo, "initial Tokyo scan applies")
    expectAmounts(month: 8, today: 20261208, "initial summary and totals populated")

    CostParse.timeZone = TimeZone(identifier: "America/New_York")!
    store.handleTimeZoneChange(to: "America/New_York")
    expectNoAmounts(at: now, "timezone switch clears stale summary instead of publishing fake $0")

    // 重建期间遇到跨日定时检查或切换统计周期，绝不能拿空缓存发布假 $0。
    let nextDay = now.addingTimeInterval(24 * 3600)
    store.refreshForClockTick(now: nextDay)
    for date in [now, nextDay] { expectNoAmounts(at: date, "day tick during timezone rebuild does not publish fake $0") }

    let staleRejected = store.applyScanResult(tokyoScan, generation: 0, expectedTimeZone: "Asia/Tokyo", now: now)
    expectFalse(staleRejected, "stale in-flight Tokyo scan is discarded after timezone switch")
    expectNoAmounts(at: now, "discarded stale scan does not repopulate old-timezone totals")

    let appliedNY = store.applyScanResult(nyScan, generation: 1, expectedTimeZone: "America/New_York", now: now)
    expectTrue(appliedNY, "fresh New York scan applies")
    expectAmounts(month: 7, today: 20261207, "applied New York totals use Dec 7 day key")
}

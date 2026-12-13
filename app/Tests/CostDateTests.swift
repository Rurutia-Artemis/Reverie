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

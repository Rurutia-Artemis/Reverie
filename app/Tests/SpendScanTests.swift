import Foundation

func runSpendScanTests() {
    try! testDetachedThirdCopy()
    try! testDisconnectedFork()
    try! testOrcaSpendRoots()
    try! testSeparateSpendFolders()
    try! testGrowingSpendCopies()
    try! testLegacyCopyStateRebuilds()
    try! testComparisonRaceNotCached()
    try! testComparisonRestoreNotCached()
    print("SpendScanTests passed")
}

private func testGrowingSpendCopies() throws {
    let fm = FileManager.default
    let now = Date(timeIntervalSince1970: 1_790_000_000)
    let stamp = ISO8601DateFormatter().string(from: now)
    for provider in [CostProvider.claude, .codex] {
        let home = fm.temporaryDirectory.appendingPathComponent("reverie-copies-\(UUID())").resolvingSymlinksInPath()
        defer { try? fm.removeItem(at: home) }
        let mounted = home.appendingPathComponent("mounted")
        let profile = home.appendingPathComponent("profile")
        let folder = SpendFolder(provider: provider, path: profile.path)
        let relative = provider == .claude ? "projects/session.jsonl" : "sessions/session.jsonl"
        let original = home.appendingPathComponent(".\(provider.rawValue)/\(relative)")
        let copy = mounted.appendingPathComponent(relative)
        // Each batch has one priced call ($1, then $2) and a distinct call to the same unpriced model.
        func batch(_ n: Int) -> Data {
            if provider == .claude {
                return Data("""
                {"timestamp":"\(stamp)","message":{"id":"a-\(n)","model":"claude-opus-5-5","usage":{"input_tokens":\(250000*n)}}}
                {"timestamp":"\(stamp)","message":{"id":"b-\(n)","model":"claude-unpriced","usage":{"input_tokens":\(n)}}}

                """.utf8)
            }
            return Data("""
            {"type":"turn_context","payload":{"model":"gpt-5.6-sol"}}
            {"timestamp":"\(stamp)","payload":{"type":"token_count","info":{"last_token_usage":{"output_tokens":\(50000*n)}}}}
            {"type":"turn_context","payload":{"model":"gpt-unpriced"}}
            {"timestamp":"\(stamp)","payload":{"type":"token_count","info":{"last_token_usage":{"input_tokens":\(n)}}}}

            """.utf8)
        }
        for file in [original, copy] {
            try fm.createDirectory(at: file.deletingLastPathComponent(), withIntermediateDirectories: true)
            try batch(1).write(to: file)
            try fm.setAttributes([.modificationDate: now], ofItemAtPath: file.path)
        }
        try fm.createSymbolicLink(at: profile, withDestinationURL: mounted)
        func scan(_ cache: CostStore.Cache, includeProfile: Bool = true) -> CostStore.ScanResult {
            CostStore.scan(from: cache, home: home.path, now: now,
                           folders: includeProfile ? [folder] : [], dynamicPrices: [:])
        }
        func check(_ result: CostStore.ScanResult, batches: Int, stage: String) {
            let report = publishedSpend(result.cache, now: now)
            let accounts = report.period(.week).accounts[provider] ?? []
            let models = report.period(.week).summary.providers.first { $0.provider == provider }!.models
            let expected = batches == 1 ? 1.0 : 3.0
            let label = "\(provider) \(stage)"
            expectEqual(report.totals.today.known, expected, label + ": shared history charged once")
            expectEqual(models.reduce(0) { $0 + $1.requests }, batches, label + ": priced requests")
            expectEqual(accounts.reduce(0) { $0 + $1.spend.usd }, expected, label + ": account sum")
            expectEqual(accounts.reduce(0) { $0 + $1.spend.unpriced }, batches, label + ": unpriced requests, not model count")
        }
        let initial = scan(.init())
        expectEqual(initial.cache.files.count, 2, "both JSONL copies are cached")
        check(initial, batches: 1, stage: "identical copies")
        // Exercise both directions, including the default file growing beyond an identified copy.
        let target = provider == .claude ? copy : original
        let writer = try FileHandle(forWritingTo: target)
        try writer.seekToEnd()
        try writer.write(contentsOf: batch(2))
        try writer.close()
        try fm.setAttributes([.modificationDate: now.addingTimeInterval(1)], ofItemAtPath: target.path)
        let incremental = scan(initial.cache)
        let cold = scan(.init())
        expectTrue(incremental.incompleteRoots.isEmpty && cold.incompleteRoots.isEmpty, "both roots still readable")
        check(incremental, batches: 2, stage: "incremental")
        check(cold, batches: 2, stage: "cold")
        expectEqual(publishedSpend(incremental.cache, now: now).period(.week).summary,
                    publishedSpend(cold.cache, now: now).period(.week).summary,
                    "shared JSONL prefix reconciles identically after a cold scan")
        let saved = try JSONDecoder().decode(CostStore.Cache.self, from: JSONEncoder().encode(incremental.cache))
        let peer = provider == .claude ? original : copy
        try (batch(1) + batch(3)).write(to: peer)
        let fork = scan(saved)
        let combined = publishedSpend(fork.cache, now: now)
        expectEqual(combined.totals.today.known, 6, "both copies can grow without charging shared history twice")
        expectEqual(combined.period(.week).accounts[provider]?.reduce(0) { $0 + $1.spend.unpriced }, 3,
                    "forked history preserves each new unpriced request")
        try batch(1).write(to: peer)
        try fm.moveItem(at: mounted, to: home.appendingPathComponent("offline"))
        let offline = scan(saved)
        expectFalse(offline.incompleteRoots.isEmpty, "a dangling profile preserves cached copies")
        check(offline, batches: 2, stage: "unavailable copy")
        let removed = scan(offline.cache, includeProfile: false)
        expectTrue(removed.incompleteRoots.isEmpty, "unregistered profile no longer blocks completion")
        expectEqual(removed.cache.files.count, 1, "only the default file survives profile removal")
        check(removed, batches: provider == .claude ? 1 : 2, stage: "removed copy")
    }
}

private func testOrcaSpendRoots() throws {
    try withAgyFixture { home, standard in
        let fm = FileManager.default
        let now = Date(timeIntervalSince1970: 1_790_000_000)
        let parent = home.appendingPathComponent("Library/Application Support/orca/agy-sessions")
        let external = home.appendingPathComponent("mounted")
        let detached = home.appendingPathComponent("detached")
        try fm.createDirectory(at: parent.deletingLastPathComponent(), withIntermediateDirectories: true)
        try fm.createDirectory(at: external, withIntermediateDirectories: true)
        try fm.createSymbolicLink(at: parent, withDestinationURL: external)
        let future = "gemini-9.9-neon"
        func database(_ directory: URL, _ inserts: String) throws -> URL {
            try fm.createDirectory(at: directory, withIntermediateDirectories: true)
            let file = directory.appendingPathComponent("session.db")
            withTestSQLite(at: file) { db in
                executeTestSQLite(db, "CREATE TABLE gen_metadata (idx INTEGER PRIMARY KEY, data BLOB);")
                executeTestSQLite(db, "CREATE TABLE trajectory_metadata_blob (id TEXT PRIMARY KEY, data BLOB);")
                executeTestSQLite(db, "INSERT INTO trajectory_metadata_blob VALUES ('main', \(agyTimestampBlob(now, field: 2)));")
                executeTestSQLite(db, inserts)
            }
            try fm.setAttributes([.modificationDate: now], ofItemAtPath: file.path)
            return file
        }
        let main = try database(standard, agyInsert(0) + agyInsert(1))
        let session = external.appendingPathComponent("abcdef0123456789abcdef0123456789/conversations")
        let copy = try database(session, agyInsert(0) + agyInsert(2) + agyInsert(3, model: future))
        _ = try database(external.appendingPathComponent("unrelated/conversations"), agyInsert(99))
        func scan(_ cache: CostStore.Cache, rate: Double? = nil) -> CostStore.ScanResult {
            let prices = rate.map { [future: Price(input: $0, output: 0, cacheRead: 0, cacheWrite: 0)] } ?? [:]
            return CostStore.scan(from: cache, home: home.path, now: now, dynamicPrices: prices)
        }
        func check(_ cache: CostStore.Cache, usd: Double, requests: Int) {
            let report = publishedSpend(cache, now: now)
            expectEqual(report.totals.today.known, usd, "AGY totals count shared requests once")
            let agy = report.period(.week).summary.providers.first { $0.provider == .antigravity }!
            expectEqual(agy.total, usd, "AGY models agree with totals")
            expectEqual(agy.models.reduce(0) { $0 + $1.requests }, requests, "AGY priced request count")
        }
        let initial = scan(.init())
        expectTrue(initial.incompleteRoots.isEmpty, "discover sessions through the linked parent")
        expectEqual(initial.cache.files.count, 2, "only standard and 32-hex Orca sessions are included")
        expectEqual(initial.unpriced, [future], "the new source reports missing model prices")
        check(initial.cache, usd: 9, requests: 3)
        let saved = try JSONDecoder().decode(CostStore.Cache.self, from: JSONEncoder().encode(initial.cache))
        expectFalse(scan(saved).dirty, "deduplication stays stable across a cache round trip")
        try fm.moveItem(at: external, to: detached)
        let offline = scan(saved)
        expectFalse(offline.incompleteRoots.isEmpty, "a dangling sessions parent is not an empty directory")
        expectEqual(offline.cache.files, saved.files, "disappearing mount keeps Orca records and deduplication")
        check(offline.cache, usd: 9, requests: 3)
        try fm.moveItem(at: detached, to: external)
        let backfill = scan(offline.cache, rate: 5)
        expectTrue(backfill.incompleteRoots.isEmpty && backfill.unpriced.isEmpty, "remount and backfill without touching the database")
        check(backfill.cache, usd: 14, requests: 4)
        withTestSQLite(at: copy) { executeTestSQLite($0, agyInsert(4)) }
        try fm.setAttributes([.modificationDate: now.addingTimeInterval(1)], ofItemAtPath: copy.path)
        let added = scan(backfill.cache, rate: 5)
        check(added.cache, usd: 17, requests: 5)
        let repriced = scan(added.cache, rate: 7)
        check(repriced.cache, usd: 19, requests: 5)
        let full = scan(.init(), rate: 7)
        expectEqual(publishedSpend(repriced.cache, now: now).period(.week).summary,
                    publishedSpend(full.cache, now: now).period(.week).summary,
                    "incremental pricing and deduplication agree with a cold scan")
        // Remove each copy in turn so the test is independent of which source wins the tie.
        let parked = home.appendingPathComponent("parked.db")
        for (file, usd, count) in [(main, 16.0, 4), (copy, 6.0, 2)] {
            try fm.moveItem(at: file, to: parked)
            let remaining = scan(repriced.cache, rate: 7)
            expectTrue(remaining.incompleteRoots.isEmpty, "a missing database under a readable root is retired")
            expectEqual(remaining.cache.files.count, 1, "only the surviving copy remains")
            check(remaining.cache, usd: usd, requests: count)
            try fm.moveItem(at: parked, to: file)
            check(scan(remaining.cache, rate: 7).cache, usd: 19, requests: 5)
        }
    }
}

private func testSeparateSpendFolders() throws {
    let fm = FileManager.default
    let home = fm.temporaryDirectory.appendingPathComponent("reverie-spend-\(UUID())").resolvingSymlinksInPath()
    defer { try? fm.removeItem(at: home) }
    let now = Date(timeIntervalSince1970: 1_790_000_000)
    let stamp = ISO8601DateFormatter().string(from: now)
    func log(_ path: String, _ text: String) throws {
        let url = home.appendingPathComponent(path)
        try fm.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        try Data((text + "\n").utf8).write(to: url)
        try fm.setAttributes([.modificationDate: now], ofItemAtPath: url.path)
    }
    func claude(_ id: String, _ tokens: Int) -> String {
        #"{"timestamp":"\#(stamp)","message":{"id":"\#(id)","model":"claude-opus-5-5","usage":{"input_tokens":\#(tokens)}}}"#
    }
    func codex(_ tokens: Int) -> String {
        #"{"type":"turn_context","payload":{"model":"gpt-5.6-sol"}}"# + "\n" +
        #"{"timestamp":"\#(stamp)","payload":{"type":"token_count","info":{"last_token_usage":{"output_tokens":\#(tokens)}}}}"#
    }
    try log(".claude/projects/default.jsonl", claude("a", 250_000))
    try log("work-claude/projects/other.jsonl", claude("b", 500_000))
    try log(".codex/sessions/default.jsonl", codex(50_000))
    try log("work-codex/sessions/current.jsonl", codex(100_000))
    try log("work-codex/archived_sessions/past.jsonl", codex(150_000))
    let a = SpendFolder(provider: .claude, path: home.appendingPathComponent("work-claude").path)
    let b = SpendFolder(provider: .codex, path: home.appendingPathComponent("work-codex").path)
    let result = CostStore.scan(from: .init(), home: home.path, now: now, folders: [a, b], dynamicPrices: [:])
    expectTrue(result.incompleteRoots.isEmpty, "explicit folders and both Codex subdirectories are readable")
    func total(_ selection: [String: String]) -> Double {
        publishedSpend(result.cache, now: now, selection: selection).totals.today.usd
    }
    expectEqual(total([:]), 9, "all folders combined")
    expectEqual(total(["claude": a.id]), 8, "Claude selection does not affect Codex")
    expectEqual(total(["claude": a.id, "codex": b.id]), 7, "both explicit folders including archived sessions")
    expectEqual(total(["claude": "unknown", "codex": "unknown"]), 2, "unattributed usage stays separate")
    let removed = CostStore.scan(from: result.cache, home: home.path, now: now, folders: [], dynamicPrices: [:])
    expectEqual(publishedSpend(removed.cache, now: now).totals.today.known, 2,
                "removing folders also retires their cached charges")
}

private func testDisconnectedFork() throws {
    let fm = FileManager.default
    let home = fm.temporaryDirectory.appendingPathComponent("reverie-fork-\(UUID())")
    defer { try? fm.removeItem(at: home) }
    let now = Date()
    let stamp = ISO8601DateFormatter().string(from: now)
    func line(_ id: Int) -> Data {
        Data((#"{"timestamp":"\#(stamp)","message":{"id":"\#(id)","model":"claude-opus-5-5","usage":{"input_tokens":250000}}}"# + "\n").utf8)
    }
    let mounted = home.appendingPathComponent("b")
    let offline = home.appendingPathComponent("offline")
    let link = home.appendingPathComponent("link")
    let a = home.appendingPathComponent("a/projects/shared.jsonl")
    let b = mounted.appendingPathComponent("projects/shared.jsonl")
    for url in [a, b] { try fm.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true) }
    try fm.createSymbolicLink(at: link, withDestinationURL: mounted)
    try line(1).write(to: a)
    try (line(1) + line(2) + line(3)).write(to: b)
    let folders = [SpendFolder(provider: .claude, path: home.appendingPathComponent("a").path),
                   SpendFolder(provider: .claude, path: link.path)]
    func scan(_ cache: CostStore.Cache) -> CostStore.ScanResult {
        CostStore.scan(from: cache, home: home.path, now: now, folders: folders, dynamicPrices: [:])
    }
    func amount(_ scan: CostStore.ScanResult) -> Double {
        publishedSpend(scan.cache, now: now).totals.today.usd
    }
    let initial = scan(.init())
    expectEqual(amount(initial), 3, "shared fork before disconnect")
    try fm.moveItem(at: mounted, to: offline)
    try (line(1) + line(2) + line(4)).write(to: a)
    let detached = scan(initial.cache)
    expectEqual(amount(detached), 3, "an unverifiable fork retains the last consistent group")
    expectFalse(detached.incompleteRoots.isEmpty, "unverifiable fork marked incomplete")
    try fm.moveItem(at: offline, to: mounted)
    let reunited = scan(detached.cache)
    expectEqual(amount(reunited), 4, "retry both forks on reconnect, charge common prefix once")
    expectEqual(amount(reunited), amount(scan(.init())), "reconnected fork matches cold scan")
    expectFalse(scan(reunited.cache).dirty, "stable reconnected copies stay clean")
}

private func testDetachedThirdCopy() throws {
    let fm = FileManager.default
    let home = fm.temporaryDirectory.appendingPathComponent("three-copies-\(UUID())")
    defer { try? fm.removeItem(at: home) }
    let now = Date()
    let stamp = ISO8601DateFormatter().string(from: now)
    func line(_ id: Int) -> Data {
        Data((#"{"timestamp":"\#(stamp)","message":{"id":"\#(id)","model":"claude-opus-5-5","usage":{"input_tokens":250000}}}"# + "\n").utf8)
    }
    let c = home.appendingPathComponent("c"), offline = home.appendingPathComponent("offline")
    for name in ["a", "b", "c"] {
        let dir = home.appendingPathComponent(name + "/projects")
        try fm.createDirectory(at: dir, withIntermediateDirectories: true)
        try (line(1) + line(name == "c" ? 3 : 2)).write(to: dir.appendingPathComponent("copy.jsonl"))
    }
    try fm.createSymbolicLink(at: home.appendingPathComponent("link"), withDestinationURL: c)
    var folders = ["a", "b", "link"].map { SpendFolder(provider: .claude, path: home.appendingPathComponent($0).path) }
    func scan(_ cache: CostStore.Cache) -> CostStore.ScanResult {
        CostStore.scan(from: cache, home: home.path, now: now, folders: folders, dynamicPrices: [:])
    }
    func check(_ scan: CostStore.ScanResult, _ label: String) {
        let publication = publishedSpend(scan.cache, now: now)
        expectEqual(publication.totals.today.known, 3, label)
    }
    let initial = scan(.init())
    check(initial, "three copies share line 1")
    try fm.moveItem(at: c, to: offline)
    folders.removeFirst()
    let detached = scan(initial.cache)
    expectFalse(detached.incompleteRoots.isEmpty, "third copy missing")
    check(detached, "remaining copy takes over when primary removed with third copy offline")
    let saved = try JSONDecoder().decode(CostStore.Cache.self, from: JSONEncoder().encode(detached.cache))
    check(scan(saved), "retained takeover survives cache round trip while third copy offline")
    try fm.moveItem(at: offline, to: c)
    let resumed = scan(saved)
    check(resumed, "original third copy returns without timestamp change")
    expectTrue(resumed.incompleteRoots.isEmpty, "no pending fork after reconnect")
    expectFalse(scan(resumed.cache).dirty, "steady scan clean after reconnect")
    check(scan(.init()), "same result as cold scan")
}

private func legacyLine(_ id: Int, _ stamp: String) -> Data {
    Data((#"{"timestamp":"\#(stamp)","message":{"id":"\#(id)","model":"claude-opus-5-5","usage":{"input_tokens":250000}}}"# + "\n").utf8)
}

/// 12-17 版本留下的两个相同副本：B 无 cuts/retryCopies，旧缓存版本号不能再被接受，否则移除 A 后金额变 0。
private func testLegacyCopyStateRebuilds() throws {
    let fm = FileManager.default
    let home = fm.temporaryDirectory.appendingPathComponent("legacy-copies-\(UUID())")
    defer { try? fm.removeItem(at: home) }
    let now = Date()
    let stamp = ISO8601DateFormatter().string(from: now)
    for name in ["a", "b"] {
        let dir = home.appendingPathComponent(name + "/projects")
        try fm.createDirectory(at: dir, withIntermediateDirectories: true)
        try legacyLine(1, stamp).write(to: dir.appendingPathComponent("copy.jsonl"))
    }
    func folders(_ names: [String]) -> [SpendFolder] {
        names.map { SpendFolder(provider: .claude, path: home.appendingPathComponent($0).path) }
    }
    func scan(_ cache: CostStore.Cache, _ names: [String]) -> CostStore.ScanResult {
        CostStore.scan(from: cache, home: home.path, now: now, folders: folders(names), dynamicPrices: [:])
    }
    func today(_ r: CostStore.ScanResult) -> Double { publishedSpend(r.cache, now: now).totals.today.usd }
    func legacyCache() -> CostStore.Cache {
        var legacy = scan(.init(), ["a", "b"]).cache
        for key in legacy.files.keys {
            legacy.files[key]?.spend.cuts = nil
            legacy.files[key]?.spend.retryCopies = nil
        }
        legacy.version = 3
        return legacy
    }
    // 版本 3 旧缓存直接交给正式入口，首次扫描只保留 B。
    let first = scan(legacyCache(), ["b"])
    expectEqual(today(first), 1, "legacy cache with only B published through scan")
    expectEqual(today(scan(first.cache, ["b"])), 1, "steady scan after rebuild keeps the charge")
    // 缓存里只剩 B 且 credited=[]（金额已错成 0）：扫描后恢复。
    var broken = legacyCache()
    for key in broken.files.keys where key.contains("/a/") { broken.files[key] = nil }
    for key in broken.files.keys { broken.files[key]?.spend.credited = [] }
    expectEqual(broken.files.count, 1, "only B remains in broken cache")
    expectEqual(today(scan(broken, ["b"])), 1, "zeroed legacy charge recovers to one charge")
}

/// 比较期间 A 被改写：错误扣减不能绑到 A 的旧摘要上，A 恢复后必须重新算。
private func testComparisonRaceNotCached() throws {
    let fm = FileManager.default
    let home = fm.temporaryDirectory.appendingPathComponent("race-copies-\(UUID())").resolvingSymlinksInPath()
    defer { try? fm.removeItem(at: home) }
    let now = Date()
    let stamp = ISO8601DateFormatter().string(from: now)
    let a = home.appendingPathComponent("a/projects/copy.jsonl"), b = home.appendingPathComponent("b/projects/copy.jsonl")
    for (url, id) in [(a, 1), (b, 2)] {
        try fm.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        try legacyLine(id, stamp).write(to: url)
    }
    let folders = ["a", "b"].map { SpendFolder(provider: .claude, path: home.appendingPathComponent($0).path) }
    func scan(_ cache: CostStore.Cache, hook: @escaping (URL) -> Void = { _ in }) -> CostStore.ScanResult {
        CostStore.scan(from: cache, home: home.path, now: now, folders: folders, dynamicPrices: [:], beforeJSONLCommit: hook)
    }
    func today(_ r: CostStore.ScanResult) -> Double { publishedSpend(r.cache, now: now).totals.today.usd }
    var hit = false
    let raced = scan(.init()) { url in
        guard url.path.hasSuffix("/b/projects/copy.jsonl"), !hit else { return }
        hit = true
        try! legacyLine(2, stamp).write(to: a)
    }
    expectTrue(hit, "race hook fired")
    try legacyLine(1, stamp).write(to: a)
    try fm.setAttributes([.modificationDate: now.addingTimeInterval(60)], ofItemAtPath: a.path)
    expectEqual(today(scan(raced.cache)), 2, "wrong shared-prefix cut from a mid-scan rewrite is not reused")
}

/// 比较读完 A 之后、A 被恢复成快照内容：比较读到的是 [2]，摘要必须在同一次读取里核对，不能事后重开文件。
private func testComparisonRestoreNotCached() throws {
    let fm = FileManager.default
    let home = fm.temporaryDirectory.appendingPathComponent("restore-copies-\(UUID())").resolvingSymlinksInPath()
    defer { try? fm.removeItem(at: home); JSONLReader.afterSharedPrefixRead = nil }
    let now = Date()
    let stamp = ISO8601DateFormatter().string(from: now)
    let a = home.appendingPathComponent("a/projects/copy.jsonl"), b = home.appendingPathComponent("b/projects/copy.jsonl")
    for (url, id) in [(a, 1), (b, 2)] {
        try fm.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        try legacyLine(id, stamp).write(to: url)
    }
    let folders = ["a", "b"].map { SpendFolder(provider: .claude, path: home.appendingPathComponent($0).path) }
    func scan(_ cache: CostStore.Cache, hook: @escaping (URL) -> Void = { _ in }) -> CostStore.ScanResult {
        CostStore.scan(from: cache, home: home.path, now: now, folders: folders, dynamicPrices: [:], beforeJSONLCommit: hook)
    }
    func today(_ r: CostStore.ScanResult) -> Double { publishedSpend(r.cache, now: now).totals.today.usd }
    var rewritten = false, restored = false
    let raced = scan(.init()) { url in
        guard url.path.hasSuffix("/b/projects/copy.jsonl"), !rewritten else { return }
        rewritten = true
        try! legacyLine(2, stamp).write(to: a)
        JSONLReader.afterSharedPrefixRead = {
            guard !restored else { return }
            restored = true
            try! legacyLine(1, stamp).write(to: a)
        }
    }
    JSONLReader.afterSharedPrefixRead = nil
    expectTrue(rewritten && restored, "rewrite and restore hooks fired")
    expectEqual(today(scan(raced.cache)), 2, "comparison that read rewritten bytes is not cached even if restored before any reopen")
}

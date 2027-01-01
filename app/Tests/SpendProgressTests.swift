import Foundation

/// 第一次统计中途退出能接着数；任何时候中断、搬走、归档，接着数的结果都等于从头数一遍。读不到的目录照实说明，不冒充 0。
func runSpendProgressTests() {
    try! testInterruptedMovedArchived()
    try! testMovedWhileCounting()
    try! testProgressInvalidated()
    try! testZoneChangeWhileCounting()
    try! testUnreadable()
    print("SpendProgressTests passed")
}

private let now = CostParse.date("2026-12-30T12:00:00Z")!

private func withHome(_ body: (URL, (String, [(String, Int)], Double) throws -> URL) throws -> Void) throws {
    let fm = FileManager.default, zone = CostParse.timeZone
    CostParse.timeZone = TimeZone(identifier: "Asia/Tokyo")!
    defer { CostParse.timeZone = zone }
    let home = fm.temporaryDirectory.appendingPathComponent("reverie-spend-progress-\(UUID())").resolvingSymlinksInPath()
    defer { try? fm.removeItem(at: home) }
    try fm.createDirectory(at: home, withIntermediateDirectories: true)
    // 一份 Codex 会话：(时间, 输出 token)；age 是文件几天前改过。
    try body(home) { path, tokens, age in
        let url = home.appendingPathComponent(path)
        try fm.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        var text = "{\"type\":\"turn_context\",\"payload\":{\"model\":\"gpt-5.6-sol\"}}\n"
        for (date, count) in tokens {
            text += "{\"timestamp\":\"\(date)\",\"payload\":{\"type\":\"token_count\",\"info\":{\"last_token_usage\":{\"output_tokens\":\(count)}}}}\n"
        }
        try Data(text.utf8).write(to: url)
        try fm.setAttributes([.modificationDate: now.addingTimeInterval(-age * 86_400)], ofItemAtPath: url.path)
        return url
    }
}

private func rows(_ cache: CostStore.Cache) -> [CostRow] { CostStore.accountRows(cache, selection: [:]) }

/// 读完 `files` 份就叫停，返回写到磁盘又读回来的进度。
private func interrupted(_ old: CostStore.Cache, home: URL, after files: Int, prices: [String: Price] = [:]) throws -> CostStore.ScanProgress {
    let disk = home.appendingPathComponent("progress/cost-progress.json")
    var read = 0, saves = 0
    let scan = CostStore.scan(from: old, home: home.path, now: now, dynamicPrices: prices, beforeJSONLCommit: { _ in read += 1 },
                              saveProgress: { try! $0.save(at: disk); saves += 1 }, shouldStop: { read >= files })
    expectFalse(scan.finished, "stopping after \(files) files does not count as finished")
    expectEqual(saves, 1, "progress is saved when the scan is stopped")
    let store = testCostStore()
    expectFalse(store.applyScanResult(scan, generation: 0, expectedTimeZone: CostParse.timeZone.identifier, now: now), "a stopped scan is rejected")
    expectTrue(store.result(at: now) == nil, "a stopped scan shows no amount")
    let saved = CostStore.ScanProgress.load(at: disk)
    expectEqual(saved.files.count, files, "progress survives a restart")
    return saved
}

private func testInterruptedMovedArchived() throws {
    let fm = FileManager.default
    for stop in 1...4 {
        try withHome { home, put in
            var files: [URL] = []
            func add(_ days: Range<Int>) throws {
                for i in days { files.append(try put(".codex/sessions/2026/s\(i).jsonl", [("2026-12-\(25 + i)T03:00:00Z", 10_000 * (i + 1))], Double(5 - i))) }
            }
            // 上次数完时只有第一份；后来的五份在这一轮里读到一半停下。
            try add(0..<1)
            let old = CostStore.scan(from: .init(), home: home.path, now: now.addingTimeInterval(-3 * 86_400)).cache
            try add(1..<6)
            let saved = try interrupted(old, home: home, after: stop)
            let moved = home.appendingPathComponent(".codex/sessions/moved/s1.jsonl")
            let archived = home.appendingPathComponent(".codex/archived_sessions/s4.jsonl")
            for target in [moved, archived] { try fm.createDirectory(at: target.deletingLastPathComponent(), withIntermediateDirectories: true) }
            try fm.moveItem(at: files[1], to: moved)
            try fm.moveItem(at: files[4], to: archived)
            _ = try put(".codex/sessions/2026/s5.jsonl", [("2026-12-30T03:00:00Z", 60_000), ("2026-12-30T04:00:00Z", 5_000)], 0)
            var parsed: [String] = []
            let resumed = CostStore.scan(from: old, home: home.path, now: now, beforeJSONLCommit: { parsed.append($0.lastPathComponent) }, progress: saved)
            for name in ["s2.jsonl", "s3.jsonl"] where saved.files.keys.contains(where: { $0.hasSuffix("/" + name) }) {
                expectFalse(parsed.contains(name), "stop \(stop): \(name) is not read again")
            }
            expectTrue(resumed.finished && resumed.incompleteRoots.isEmpty, "stop \(stop): the resumed scan finishes")
            let full = CostStore.scan(from: .init(), home: home.path, now: now)
            expectEqual(rows(resumed.cache), rows(full.cache), "stop \(stop): interrupted + moved + archived equals a full count")
            expectEqual(full.cache.files.count, 6, "stop \(stop): every session is counted once")
        }
    }
}

private func testMovedWhileCounting() throws {
    let fm = FileManager.default
    try withHome { home, put in
        var files: [URL] = []
        for i in 0..<4 { files.append(try put(".codex/sessions/s\(i).jsonl", [("2026-12-2\(6 + i)T03:00:00Z", 10_000)], Double(3 - i))) }
        let archive = home.appendingPathComponent(".codex/archived_sessions")
        try fm.createDirectory(at: archive, withIntermediateDirectories: true)
        var moved = false
        let during = CostStore.scan(from: .init(), home: home.path, now: now, beforeJSONLCommit: { url in
            guard !moved else { return }
            moved = true
            try! fm.moveItem(at: url, to: archive.appendingPathComponent(url.lastPathComponent))
        })
        expectTrue(moved && during.unread == [.codex], "a session that moves while being read leaves Codex not fully read")
        let next = CostStore.scan(from: during.cache, home: home.path, now: now)
        expectTrue(next.incompleteRoots.isEmpty, "the next round reads everything")
        expectEqual(rows(next.cache), rows(CostStore.scan(from: .init(), home: home.path, now: now).cache), "and equals a full count")
    }
}

/// 价格或时区变了，存下的进度不能照用。
private func testProgressInvalidated() throws {
    try withHome { home, put in
        let model = "gpt-9-progress", first = Price(input: 1, output: 10, cacheRead: 0, cacheWrite: 0), second = Price(input: 1, output: 30, cacheRead: 0, cacheWrite: 0)
        for i in 0..<3 {
            let url = try put(".codex/sessions/s\(i).jsonl", [("2026-12-30T03:00:00Z", 1_000_000)], 0)
            let text = try String(contentsOf: url, encoding: .utf8).replacingOccurrences(of: "gpt-5.6-sol", with: model)
            try Data(text.utf8).write(to: url)
            try FileManager.default.setAttributes([.modificationDate: now], ofItemAtPath: url.path)
        }
        let saved = try interrupted(.init(), home: home, after: 2, prices: [model: first])
        let resumed = CostStore.scan(from: .init(), home: home.path, now: now, dynamicPrices: [model: second], progress: saved)
        expectEqual(rows(resumed.cache).reduce(0) { $0 + $1.usd }, 90, "a new price recounts the saved sessions")

        CostParse.timeZone = TimeZone(identifier: "Etc/UTC")!
        var parsed = 0
        _ = CostStore.scan(from: .init(), home: home.path, now: now, dynamicPrices: [model: first], beforeJSONLCommit: { _ in parsed += 1 }, progress: saved)
        expectEqual(parsed, 3, "progress from another time zone is not reused")
    }
}

/// 读到一半系统换了时区：这一轮仍全按开始时的时区归日，回来后整轮作废。
private func testZoneChangeWhileCounting() throws {
    try withHome { home, put in
        // 东京是 30 日，UTC 是 29 日。
        for i in 0..<3 { _ = try put(".codex/sessions/s\(i).jsonl", [("2026-12-29T20:00:00Z", 100_000)], 0) }
        let store = testCostStore(), tokyo = CostParse.timeZone.identifier
        let scan = CostStore.scan(from: .init(), home: home.path, now: now, beforeJSONLCommit: { _ in CostParse.timeZone = TimeZone(identifier: "Etc/UTC")! })
        expectEqual(Set(rows(scan.cache).map(\.day)), [20261230], "one scan never mixes day keys of two time zones")
        expectEqual(scan.cache.timeZone, tokyo, "the scan is tagged with the time zone it started in")
        expectFalse(store.applyScanResult(scan, generation: 0, expectedTimeZone: tokyo, now: now), "and is rejected after the change")
        expectTrue(store.result(at: now) == nil, "so no amount is shown")
    }
}

private func testUnreadable() throws {
    let fm = FileManager.default
    // 各种读不到：会话目录本身、它的上一级、里面的子目录、单个文件。
    let cases = [".codex/sessions", ".codex", ".codex/sessions/day", ".codex/sessions/day/a.jsonl",
                 ".codex/archived_sessions", ".claude/projects", ".claude"]
    for locked in cases {
        for warm in [false, true] {
            try withHome { home, put in
                _ = try put(".codex/sessions/day/a.jsonl", [("2026-12-30T03:00:00Z", 100_000)], 0)
                _ = try put(".codex/archived_sessions/b.jsonl", [("2026-12-30T03:00:00Z", 50_000)], 0)
                try fm.createDirectory(at: home.appendingPathComponent(".claude/projects/p"), withIntermediateDirectories: true)
                let before = CostStore.scan(from: .init(), home: home.path, now: now).cache
                let path = home.appendingPathComponent(locked).path
                let mode = try fm.attributesOfItem(atPath: path)[.posixPermissions]!
                if locked.hasSuffix(".jsonl") { try fm.setAttributes([.modificationDate: now.addingTimeInterval(1)], ofItemAtPath: path) }
                try fm.setAttributes([.posixPermissions: 0], ofItemAtPath: path)
                defer { try? fm.setAttributes([.posixPermissions: mode], ofItemAtPath: path) }
                let scan = CostStore.scan(from: warm ? before : .init(), home: home.path, now: now), tag = "\(locked) warm=\(warm)"
                let provider: CostProvider = locked.hasPrefix(".codex") ? .codex : .claude
                expectEqual(scan.unread, [provider], "\(tag): names the provider that could not be read")
                if warm { expectEqual(rows(scan.cache), rows(before), "\(tag): keeps the amounts already counted") }
                let store = testCostStore()
                store.applyScanResult(scan, generation: 0, expectedTimeZone: CostParse.timeZone.identifier, now: now)
                for period in CostPeriod.allCases {
                    let vm = CostVM.make(store.result(at: now), period: period, now: now)
                    expectTrue(vm.unread && vm.today == nil && vm.weekChange == nil, "\(tag): marked, without today or a comparison")
                    expectFalse(vm.providers.contains { $0.spend.unread && $0.known == 0 }, "\(tag): never a $0 for the unread provider")
                    let phone = RemoteStateBridge.costMessage(store.result(at: now), period: period, now: now)
                    expectTrue(phone.scanning && phone.providers.isEmpty, "\(tag): the phone gets no amount")
                }
            }
        }
    }
}

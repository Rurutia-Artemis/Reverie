import Foundation
import Darwin

func runCostTests() {
    let savedTZ = CostParse.timeZone
    CostParse.timeZone = CostParse.tokyo
    defer { CostParse.timeZone = savedTZ }
    testPricingNormalizeAndNames()
    testPricingUSD()
    testModelsDevCatalog()
    try! testPricingCatalogStream()
    try! testDynamicPriceBackfill()
    testClaudeParse()
    testCodexParse()
    testAntigravityParse()
    testSummary()
    testSplitLines()
    testTotals()
    testTimeZoneAwarenessAndCacheCompatibility()
    try! testColdClaudeScan()
    try! testRewrittenSession()
    try! testOversizedLogLine()
    try! testColdAntigravityScan()
    try! testAntigravityDatabaseIdentity()
    try! runCostDateTests()
    try! testAntigravityInternalDates()
    try! verifyCostBoundaries()
    print("CostTests passed")
}

private func testColdClaudeScan() throws {
    let fm = FileManager.default
    let home = fm.temporaryDirectory.appendingPathComponent("reverie-cost-\(UUID())").resolvingSymlinksInPath()
    let folder = home.appendingPathComponent(".claude/projects")
    try fm.createDirectory(at: folder, withIntermediateDirectories: true)
    defer { try? fm.removeItem(at: home) }
    let url = folder.appendingPathComponent("session.jsonl")
    let now = Date()
    let beforeCold = now.addingTimeInterval(-86_400)
    func record(_ id: Int) -> String {
        #"{"timestamp":"2026-12-07T12:00:00Z","requestId":"r\#(id)","message":{"id":"m\#(id)","model":"claude-opus-5-5","usage":{"input_tokens":250000}}}"# + "\n"
    }
    let initial = Data(((1...12).map(record).joined() + "\n").utf8)
    try initial.write(to: url)
    try fm.setAttributes([.modificationDate: now.addingTimeInterval(-90_000)], ofItemAtPath: url.path)

    // 先构造尚未裁剪的 v3 缓存，磁盘上的会话文件不变，只让扫描时钟走过 24 小时。
    let first = CostStore.scan(from: .init(), home: home.path, now: beforeCold)
    expectTrue(first.dirty, "new Claude file makes the scan dirty")
    expectEqual(first.cache.files.count, 1, "only the fixture Claude file is scanned")
    let key = first.cache.files.keys.first!
    expectEqual(first.cache.files[key]?.seen.count, 12, "recent Claude cache retains all keys")
    let legacy = try JSONDecoder().decode(CostStore.Cache.self, from: JSONEncoder().encode(first.cache))
    let cold = CostStore.scan(from: legacy, home: home.path, now: now)
    expectEqual(cold.cache.version, 4, "pruning keeps existing cache version")
    expectTrue(cold.dirty, "pruning alone is a cache change")
    expectEqual(cold.cache.files[key]?.seen, (5...12).map { "m\($0):r\($0)" }, "cold file retains only the last eight keys")
    expectEqual(cold.cache.files[key]?.rows, legacy.files[key]?.rows, "pruning does not rebuild historical rows")
    expectEqual(cold.cache.files[key]?.parsed, initial.count, "pruning preserves the byte offset")
    expectFalse(CostStore.scan(from: cold.cache, home: home.path, now: now).dirty, "unchanged compacted scan is clean")

    let saved = try JSONDecoder().decode(CostStore.Cache.self, from: JSONEncoder().encode(cold.cache))
    let writer = try FileHandle(forWritingTo: url)
    try writer.seekToEnd()
    // 重放一个被裁掉的旧 ID、一个仍保留的旧 ID，只让第 13 笔计费。
    try writer.write(contentsOf: Data((record(2) + record(12) + record(13)).utf8))
    try writer.close()
    try fm.setAttributes([.modificationDate: now], ofItemAtPath: url.path)
    let resumed = CostStore.scan(from: saved, home: home.path, now: now)
    expectTrue(resumed.dirty, "appending marks the scan dirty")
    let rows = resumed.cache.files[key]?.rows
    expectEqual(rows, CostStore.fullScanRows(home: home.path), "resumed Claude amount and token counts match a full scan")
    expectEqual(rows?.first?.requests, 13, "appended duplicates do not bill old Claude requests again")
    expectEqual(rows?.first?.usd, 13, "Claude resume adds exactly the one new request")
    expectFalse(CostStore.scan(from: resumed.cache, home: home.path, now: now).dirty, "unchanged resumed scan is clean")

    try fm.removeItem(at: url)
    let removed = CostStore.scan(from: resumed.cache, home: home.path, now: now)
    expectTrue(removed.dirty, "removing a file marks the scan dirty")
    expectTrue(removed.cache.files.isEmpty, "missing file no longer contributes to the cache")
    let published = publishedSpend(removed.cache, now: now)
    expectEqual(published.totals.today.known, 0, "clearing files publishes zero today")
    expectTrue(published.period(.week).summary.providers.flatMap(\.models).isEmpty, "clearing files publishes no charged models")
}

private func testPricingNormalizeAndNames() {
    expectEqual(Pricing.normalize("claude-opus-5-5-20260801", provider: .claude), "claude-opus-5-5", "date suffix dropped")
    expectEqual(Pricing.normalize("anthropic.claude-sonnet-5", provider: .claude), "claude-sonnet-5", "vendor prefix dropped")
    expectEqual(Pricing.normalize("gpt-5.6", provider: .codex), "gpt-5.6-sol", "unsuffixed 5.6 is Sol")
    expectEqual(Pricing.normalize("openai/gpt-6-astra", provider: .codex), "gpt-6-astra", "openai/ prefix dropped")
    expectEqual(Pricing.displayName("claude-opus-5-5"), "Opus 5.5", "claude name")
    expectEqual(Pricing.displayName("claude-fable-5-1"), "Fable 5.1", "claude name 2")
    expectEqual(Pricing.displayName("claude-haiku-4-5"), "Haiku 4.5", "claude name 3")
    expectEqual(Pricing.displayName("gpt-6-astra"), "GPT-6 Astra", "codex name")
    expectEqual(Pricing.displayName("gpt-5.6-luna"), "GPT-5.6 Luna", "codex name 2")
    expectEqual(Pricing.displayName("chatgpt-web/medium"), "chatgpt-web/medium", "unknown stays as is")
    expectEqual(Pricing.displayName("gpt-6.3-astra"), "GPT-6.3 Astra", "new Codex model display name")
    for (alias, model) in [("gemini-pro-orchestrator-neon", "gemini-4-neon"),
                           ("gemini-pro-orchestrator", "gemini-4-carbon"),
                           ("gemini-pro-orchestrator-argon", "gemini-4-argon"),
                           ("gemini-4-hydrogen-tiered-xhigh", "gemini-4-hydrogen")] {
        expectEqual(Pricing.normalize(alias, provider: .antigravity), model, "Antigravity alias")
    }
    let unpriced = Pricing.normalize("gemini-3.8-flash-n", provider: .antigravity)
    expectEqual(unpriced, "gemini-3.8-flash-n", "keep the distinct -n model")
    expectEqual(Pricing.price(for: unpriced), nil, "no guessing an unlisted model's price")
}

private func testPricingUSD() {
    let m = 1_000_000
    expectEqual(Pricing.usd(TokenUsage(input: m), model: "claude-opus-5-5"), 4, "opus 5.5 input")
    expectEqual(Pricing.usd(TokenUsage(cacheRead: m), model: "claude-opus-5-5"), 0.2, "opus 5.5 cache read")
    expectEqual(Pricing.usd(TokenUsage(output: m), model: "claude-opus-5-5"), 20, "opus 5.5 output")
    expectEqual(Pricing.usd(TokenUsage(input: 300_000), model: "gpt-6-astra"), 6, "astra above 272K uses long-context input rate")
    expectEqual(Pricing.usd(TokenUsage(input: 200_000), model: "gpt-6-astra"), 2, "astra below threshold")
    expectEqual(Pricing.usd(TokenUsage(input: 10), model: "nope"), nil, "unknown model has no price")
    let regular = TokenUsage(input: 200_000, cacheWrite: 32_000, cacheRead: 40_000, output: 100_000)
    let long = TokenUsage(input: 200_000, cacheWrite: 32_000, cacheRead: 40_001, output: 100_000)
    for (model, rates, longRates) in [("gpt-6.3-astra", [8.0, 10, 0.4, 40], [16.0, 20, 0.8, 60]),
                                    ("gpt-6.1-sol", [2.0, 2.5, 0.1, 10], [4.0, 5, 0.2, 15])] {
        func verify(_ usage: TokenUsage, _ price: [Double]) {
            let tokens = [usage.input, usage.cacheWrite, usage.cacheRead, usage.output]
            let expected = zip(tokens, price).reduce(0.0) { $0 + Double($1.0) * $1.1 } / Double(m)
            expectTrue(abs(Pricing.usd(usage, model: model)! - expected) < 1e-10, "\(model) uses the right rates at the context boundary")
        }
        verify(regular, rates)
        verify(long, longRates)
    }
    let original = Pricing.price(for: "gpt-6.2-astra")
    expectEqual(Pricing.price(for: "gpt-6.2-astra-healthcare"), original, "healthcare uses its base model's rates")
}

private func modelsDevFixture() -> Data {
    let openai: [String: Any] = [
        "gpt-7.1-test": ["input": 2.0, "output": 10.0, "cache_read": 0.1, "cache_write": 2.5,
                        "tiers": [["tier": ["type": "context", "size": 272_000], "input": 4, "output": 15, "cache_read": 0.2]]],
        "gpt-7.2-test": ["input": true, "output": 1],
        "gpt-7.3-test": ["input": 1, "output": 10_001],
        "gpt-7.4-test": ["input": 1, "output": 1, "cache_write": -1],
        "gpt-7.5-test": ["input": 1, "output": 1, "tiers": [["tier": ["type": "context", "size": 272_000], "input": "2"]]],
        "gpt-7.6-test": ["input": 0, "output": 1, "cache_read": 1],
        "gpt-7.7-test": ["input": 2, "output": 8, "cache_read": 0.5,
                        "tiers": [["tier": ["type": "context", "size": 500_000], "input": 8],
                                  ["tier": ["type": "context", "size": 200_000], "input": 4, "cache_read": 1]]],
        "gpt-bool-size": ["input": 1, "output": 1, "tiers": [["tier": ["type": "context", "size": true]]]],
        "gpt-bad-entry": ["input": 1, "output": 1, "tiers": [["tier": ["size": 200_000]]]],
        "gpt-bad-shape": ["input": 1, "output": 1, "tiers": ["tier": ["type": "context", "size": 200_000]]],
        "gpt-bad-legacy": ["input": 1, "output": 1, "context_over_200k": ["output": true],
                           "tiers": [["tier": ["type": "context", "size": 200_000], "input": 4]]]
    ]
    let anthropic: [String: Any] = [
        "claude-opus-7-1-20261212": ["input": 1, "output": 5, "cache_write": 1.25],
        "claude-sonnet-7-1": ["input": 2, "output": 10],
        "claude-haiku-7-1": ["input": 0.2, "output": 1]
    ]
    let google: [String: Any] = [
        "google/gemini-7-pro-preview": ["input": 2, "output": 12, "context_over_200k": ["input": 4, "output": 18]],
        "gemini-7-flash": ["input": 0.5, "output": 3],
        "gemini-7-lite": ["input": 0.1, "output": 0.5],
        "gemini-7-ultra": ["input": 10, "output": 30]
    ]
    return try! JSONSerialization.data(withJSONObject: [
        "openai": ["models": openai.mapValues { ["cost": $0] }],
        "anthropic": ["models": anthropic.mapValues { ["cost": $0] }],
        "google": ["models": google.mapValues { ["cost": $0] }],
        "other": ["models": ["should-not-exist": ["cost": ["input": 1, "output": 2]]]]
    ])
}

private func testModelsDevCatalog() {
    let prices = Pricing.parseModelsDevCatalog(modelsDevFixture())
    expectEqual(prices?.count, 10, "valid records from exactly the three providers survive")
    let codex = prices?["gpt-7.1-test"]
    expectEqual(codex, Price(input: 2, output: 10, cacheRead: 0.1, cacheWrite: 2.5,
                             longThreshold: 272_000, longInput: 4, longOutput: 15, longCacheRead: 0.2), "context tier and both base cache prices")
    expectEqual(prices?["claude-opus-7-1"]?.cacheWrite, 1.25, "date normalization and cache write")
    expectEqual(prices?["gemini-7-pro-preview"]?.longThreshold, 200_000, "legacy context tier")
    expectEqual(prices?["gemini-7-pro-preview"]?.longOutput, 18, "legacy context output price")
    expectEqual(prices?["gemini-7-flash"]?.cacheRead, 0, "missing optional cache rates default to zero")
    expectEqual(prices?["gpt-7.6-test"]?.cacheRead, 1, "one is a number and is not mistaken for a boolean")
    for name in ["gpt-bool-size", "gpt-bad-entry", "gpt-bad-shape", "gpt-bad-legacy"] {
        expectEqual(prices?[name], nil, "malformed tier invalidates the entire model: \(name)")
    }
    let multi = prices!["gpt-7.7-test"]!
    expectEqual(multi.contextTiers?.map(\.threshold), [200_000, 500_000], "tier order is canonical")
    expectEqual(Pricing.usd(TokenUsage(input: 150_000), price: multi), 0.3, "150k uses base rate")
    expectEqual(Pricing.usd(TokenUsage(input: 300_000), price: multi), 1.2, "300k uses the first rate")
    expectEqual(Pricing.usd(TokenUsage(input: 1_000_000), price: multi), 8, "1M uses the highest matching rate")
    expectEqual(Pricing.usd(TokenUsage(input: 490_000, cacheRead: 10_000), price: multi), 1.97, "exactly 500k stays in the first tier")
    expectEqual(Pricing.usd(TokenUsage(input: 490_000, cacheRead: 11_000), price: multi), 3.9255, "cached input crosses threshold and the omitted rate falls back to base")
    let cached = try! JSONDecoder().decode(Price.self, from: JSONEncoder().encode(multi))
    expectEqual(cached, multi, "all context tiers survive the local price cache")
    expectEqual(Pricing.parseModelsDevCatalog(Data(#"{"openai":{"models":{"small":{"cost":{"input":1,"output":2}}}}}"#.utf8)), nil,
                "partial catalog is rejected")
    expectEqual(Pricing.parseModelsDevCatalog(Data("<html>Portal</html>".utf8)), nil, "portal is rejected")
    let original = Pricing.dynamicSnapshot()
    defer { Pricing.setDynamicTable(original) }
    Pricing.setDynamicTable(["gpt-6.3-astra": Price(input: 0, output: 0, cacheRead: 0, cacheWrite: 0)])
    expectEqual(Pricing.price(for: "gpt-6.3-astra"), Pricing.builtInTable["gpt-6.3-astra"], "calibrated rates win")
}

private final class ModelsDevProtocol: URLProtocol, @unchecked Sendable {
    enum Scenario { case success, notOK, tooLong, streamingOverflow, redirect }
    private static let lock = NSLock()
    nonisolated(unsafe) private static var scenario = Scenario.success
    static func prepare(_ scenario: Scenario) { lock.withLock { self.scenario = scenario } }

    override class func canInit(with request: URLRequest) -> Bool { true }
    override class func canonicalRequest(for request: URLRequest) -> URLRequest { request }
    override func stopLoading() {}

    override func startLoading() {
        guard request.url == PricingCatalog.endpoint else {
            expectTrue(false, "unexpected host or redirected request reached the offline transport")
            return
        }
        let scenario = Self.lock.withLock { Self.scenario }
        if scenario == .redirect {
            let target = URL(string: "https://example.invalid/api.json")!
            let redirect = HTTPURLResponse(url: request.url!, statusCode: 302, httpVersion: "HTTP/1.1",
                                           headerFields: ["Location": target.absoluteString])!
            client?.urlProtocol(self, wasRedirectedTo: URLRequest(url: target), redirectResponse: redirect)
            return
        }
        let body = modelsDevFixture()
        let headers = scenario == .tooLong ? ["Content-Length": String(PricingCatalog.byteLimit + 1)] : nil
        let response = HTTPURLResponse(url: request.url!, statusCode: scenario == .notOK ? 503 : 200,
                                       httpVersion: "HTTP/1.1", headerFields: headers)!
        client?.urlProtocol(self, didReceive: response, cacheStoragePolicy: .notAllowed)
        client?.urlProtocol(self, didLoad: body)
        if scenario == .streamingOverflow {
            let chunk = Data(repeating: 0x20, count: 1 << 20)
            for _ in 0..<16 { client?.urlProtocol(self, didLoad: chunk) }
        }
        client?.urlProtocolDidFinishLoading(self)
    }
}

private func testPricingCatalogStream() throws {
    final class Result: @unchecked Sendable {
        var catalog: PricingCatalog?
        let done = DispatchSemaphore(value: 0)
    }
    func fetch(_ scenario: ModelsDevProtocol.Scenario) -> PricingCatalog? {
        ModelsDevProtocol.prepare(scenario)
        let result = Result()
        let config = URLSessionConfiguration.ephemeral
        config.protocolClasses = [ModelsDevProtocol.self]
        PricingCatalog.fetch(configuration: config) { catalog in
            result.catalog = catalog
            result.done.signal()
        }
        expectEqual(result.done.wait(timeout: .now() + 5), .success, "offline transfer completes: \(scenario)")
        return result.catalog
    }
    let received = fetch(.success)
    expectEqual(received?.prices.count, 10, "HTTP 200 parses offline")
    expectTrue(fetch(.notOK) == nil, "HTTP failure rejected")
    expectTrue(fetch(.tooLong) == nil, "oversize Content-Length rejected before parse")
    expectTrue(fetch(.streamingOverflow) == nil, "cumulative stream over 16 MiB rejected")
    expectTrue(fetch(.redirect) == nil, "cross-host redirect rejected")
    expectFalse(PricingCatalog.allows(URL(string: "http://models.dev/api.json")), "HTTPS required")

    let dir = FileManager.default.temporaryDirectory.appendingPathComponent("reverie-catalog-\(UUID())")
    defer { try? FileManager.default.removeItem(at: dir) }
    let url = dir.appendingPathComponent("pricing-catalog.json")
    try received?.save(to: url)
    let loaded = PricingCatalog.load(from: url)
    expectEqual(loaded?.prices, received?.prices, "disk catalog preserves only parsed prices")
    expectEqual(loaded?.fetchedAt, received?.fetchedAt, "disk catalog preserves refresh time")
}

private func testDynamicPriceBackfill() throws {
    let original = Pricing.dynamicSnapshot()
    Pricing.setDynamicTable([:])
    defer { Pricing.setDynamicTable(original) }
    let fm = FileManager.default
    let home = fm.temporaryDirectory.appendingPathComponent("reverie-backfill-\(UUID())").resolvingSymlinksInPath()
    defer { try? fm.removeItem(at: home) }
    func fixture(_ path: String, _ contents: String) throws -> URL {
        let url = home.appendingPathComponent(path)
        try fm.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        try Data(contents.utf8).write(to: url)
        return url
    }

    let cold = try fixture(".claude/projects/cold.jsonl",
                           #"{"timestamp":"2026-12-07T12:00:00Z","message":{"id":"m","model":"claude-opus-5-5","usage":{"input_tokens":250000}}}"# + "\n")
    try fm.setAttributes([.modificationDate: Date().addingTimeInterval(-90_000)], ofItemAtPath: cold.path)
    _ = try fixture(".codex/sessions/new.jsonl", """
    {"type":"turn_context","payload":{"model":"gpt-6.9-astra"}}
    {"timestamp":"2026-12-07T12:00:00Z","payload":{"type":"token_count","info":{"last_token_usage":{"input_tokens":100000,"output_tokens":1000}}}}

    """)
    let sqlite = home.appendingPathComponent(".gemini/antigravity-cli/conversations/new.db")
    try fm.createDirectory(at: sqlite.deletingLastPathComponent(), withIntermediateDirectories: true)
    withTestSQLite(at: sqlite) { db in
        executeTestSQLite(db, "CREATE TABLE gen_metadata (idx INTEGER PRIMARY KEY, data BLOB);")
        let data = agyRow(model: "gemini-9.9-neon", request: "one", input: 100_000, cacheRead: 5000, output: 180)
        let hex = data.map { String(format: "%02x", $0) }.joined()
        executeTestSQLite(db, "INSERT INTO gen_metadata VALUES (0, X'\(hex)');")
    }
    var first = CostStore.scan(from: .init(), home: home.path)
    expectEqual(first.unpriced, ["gpt-6.9-astra", "gemini-9.9-neon"], "both future models are skipped and persisted by file")
    // Cache keys use the actual enumerated path, which can include /private on macOS.
    let codexKey = first.cache.files.keys.first { $0.hasSuffix("/.codex/sessions/new.jsonl") }!
    let sqliteKey = first.cache.files.keys.first { $0.hasSuffix("/.gemini/antigravity-cli/conversations/new.db") }!
    let coldKey = first.cache.files.keys.first { $0.hasSuffix("/.claude/projects/cold.jsonl") }!
    expectEqual(first.cache.files[codexKey]?.unpriced, ["gpt-6.9-astra"], "Codex unpriced per file")
    expectEqual(first.cache.files[sqliteKey]?.unpriced, ["gemini-9.9-neon"], "SQLite unpriced per file")
    let oldCache = try JSONDecoder().decode(CostStore.Cache.self, from: Data("""
    {"version":3,"pricing":"\(Pricing.version)","files":{"legacy":{"size":8,"mtime":0,"parsed":8,"rows":[]}}}
    """.utf8))
    expectEqual(oldCache.files["legacy"]?.unpriced, [], "old v3 file without unpriced key decodes")
    expectEqual(oldCache.dynamicPrices, [:], "old v3 cache without prices decodes")
    let codexStamp = first.cache.files[codexKey]!
    let sqliteStamp = first.cache.files[sqliteKey]!
    first.cache.files[coldKey]?.prefixHash = 42 // Re-reading the cold file would replace this marker.
    expectEqual(first.cache.files[coldKey]?.prefixHash, 42, "cold file has the cache-only marker")
    let same = CostStore.scan(from: first.cache, home: home.path)
    expectFalse(same.dirty, "cache hit without prices is clean")
    expectEqual(same.unpriced, first.unpriced, "cache hit still offers unknown models to background sync")

    let price = Price(input: 9, output: 40, cacheRead: 0.3, cacheWrite: 10)
    let prices = ["gpt-6.9-astra": price, "gemini-9.9-neon": price]
    Pricing.setDynamicTable(prices)
    let second = CostStore.scan(from: same.cache, home: home.path)
    expectTrue(second.dirty, "backfill writes updated cache")
    expectEqual(second.cache.dynamicPrices, prices, "only used dynamic prices persisted")
    expectEqual(second.cache.files[codexKey]?.mtime, codexStamp.mtime, "Codex modification time did not change")
    expectEqual(second.cache.files[codexKey]?.size, codexStamp.size, "Codex size did not change")
    expectEqual(second.cache.files[sqliteKey]?.mtime, sqliteStamp.mtime, "SQLite modification time did not change")
    expectEqual(second.cache.files[sqliteKey]?.size, sqliteStamp.size, "SQLite size did not change")
    expectEqual(second.cache.files[coldKey], first.cache.files[coldKey], "unrelated cold file was not reread")
    expectEqual(second.unpriced, [], "now both new models have prices")
    func checkFull(_ result: CostStore.ScanResult) {
        let rows = result.cache.files.keys.sorted().flatMap { result.cache.files[$0]!.rows }
        expectEqual(rows, CostStore.fullScanRows(home: home.path), "targeted backfill matches full scan")
    }
    checkFull(second)
    expectFalse(CostStore.scan(from: second.cache, home: home.path).dirty, "third scan has no work")

    let changed = Price(input: 11, output: 70, cacheRead: 0.5, cacheWrite: 20)
    Pricing.setDynamicTable(["gpt-6.9-astra": changed, "gemini-9.9-neon": price])
    let updated = CostStore.scan(from: second.cache, home: home.path)
    expectTrue(updated.dirty, "dynamic price change recomputes Codex file")
    expectEqual(updated.cache.files[sqliteKey], second.cache.files[sqliteKey], "unchanged dynamic model does not cause a rescan")
    expectEqual(updated.cache.files[coldKey], first.cache.files[coldKey], "cold built-in price remains untouched")
    checkFull(updated)

    Pricing.setDynamicTable(["gpt-6.9-astra": changed])
    let removed = CostStore.scan(from: updated.cache, home: home.path)
    expectEqual(removed.unpriced, ["gemini-9.9-neon"], "removed official price returns to unknown")
    checkFull(removed)
}

private func testClaudeParse() {
    let a = #"{"type":"assistant","timestamp":"2026-09-25T15:30:00.000Z","requestId":"r1","message":{"id":"m1","model":"claude-opus-5-5","usage":{"input_tokens":2,"cache_creation_input_tokens":100,"cache_read_input_tokens":1000,"output_tokens":50}}}"#
    let dup = a
    let synthetic = #"{"type":"assistant","timestamp":"2026-09-25T15:31:00Z","requestId":"r2","message":{"id":"m2","model":"<synthetic>","usage":{"input_tokens":1,"output_tokens":1}}}"#
    let b = #"{"type":"assistant","timestamp":"2026-09-25T15:32:00Z","requestId":"r3","message":{"id":"m3","model":"claude-sonnet-5-20260101","usage":{"input_tokens":5,"output_tokens":7}}}"#
    var seen: [String] = []
    let first = CostParse.claude(lines: [a, dup, synthetic].map { Data($0.utf8) }, seen: &seen)
    expectEqual(first.count, 1, "duplicate and synthetic lines are skipped")
    expectEqual(first[0].usage, TokenUsage(input: 2, cacheWrite: 100, cacheRead: 1000, output: 50), "usage fields")
    expectEqual(first[0].model, "claude-opus-5-5", "model normalized")
    let second = CostParse.claude(lines: [dup, b].map { Data($0.utf8) }, seen: &seen)
    expectEqual(second.map(\.model), ["claude-sonnet-5"], "seen keys carry across chunks")
    expectEqual(CostParse.dayKey(first[0].date), 20260926, "15:30Z is the 26th in Tokyo")
}

private func testCodexParse() {
    let ctx = #"{"timestamp":"2026-09-25T06:24:00.000Z","type":"turn_context","payload":{"model":"gpt-5.6-luna"}}"#
    let tc = #"{"timestamp":"2026-09-25T06:24:27.932Z","type":"event_msg","payload":{"type":"token_count","info":{"last_token_usage":{"input_tokens":30629,"cached_input_tokens":9984,"cache_write_input_tokens":0,"output_tokens":271,"reasoning_output_tokens":71,"total_tokens":30900}}}}"#
    let noModel = #"{"timestamp":"2026-09-25T06:20:00Z","type":"event_msg","payload":{"type":"token_count","info":{"last_token_usage":{"input_tokens":5,"output_tokens":1}}}}"#
    var model: String? = nil
    let events = CostParse.codex(lines: [noModel, ctx, tc].map { Data($0.utf8) }, model: &model)
    expectEqual(events.count, 1, "events before any turn_context are skipped")
    expectEqual(events[0].model, "gpt-5.6-luna", "model from turn_context")
    expectEqual(events[0].usage, TokenUsage(input: 20645, cacheWrite: 0, cacheRead: 9984, output: 271), "cached tokens split out of input")
    expectEqual(model, "gpt-5.6-luna", "model state carried out")
}

private func testSummary() {
    let now = Date(timeIntervalSince1970: 1_790_400_000)     // 2026-09-26 14:20 JST
    let today = CostParse.dayKey(now)
    let rows = [
        CostRow(day: today, provider: .claude, model: "claude-opus-5-5", input: 10, usd: 3, requests: 1),
        CostRow(day: today - 1, provider: .claude, model: "claude-opus-5-5", input: 10, usd: 1, requests: 1),
        CostRow(day: today, provider: .claude, model: "claude-sonnet-5", input: 10, usd: 5, requests: 2),
        CostRow(day: 20260101, provider: .claude, model: "claude-sonnet-5", input: 10, usd: 99, requests: 1),
        CostRow(day: today, provider: .codex, model: "gpt-6-astra", input: 10, usd: 2, requests: 1),
    ]
    let s = CostSummary.build(rows: rows, period: .week, now: now)
    expectEqual(s.days.count, 7, "a week is seven days")
    expectEqual(s.days.last, today, "last day is today")
    expectEqual(s.providers.map(\.provider), [.claude, .codex, .antigravity], "provider order")
    expectEqual(s.providers[0].models.map(\.model), ["claude-sonnet-5", "claude-opus-5-5"], "sorted by usd desc; January row excluded")
    expectEqual(s.providers[0].total, 9, "claude total in window")
    expectEqual(s.providers[0].daily.last, 8, "today's total")
    expectEqual(s.providers[0].daily[5], 1, "yesterday")
    let m = CostSummary.build(rows: rows, period: .month, now: now)
    expectEqual(m.days.first, 20260901, "month starts on the 1st")
    expectEqual(m.days.count, 26, "26 days into September")
}

private func testSplitLines() {
    let d = Data("a\nbb\nccc".utf8)
    let (lines, consumed) = d.splitLines()
    expectEqual(lines.map { String(decoding: $0, as: UTF8.self) }, ["a", "bb"], "partial last line is held back")
    expectEqual(consumed, 5, "consumed up to the last newline")
    expectTrue(Data("x\"usage\"y".utf8).contains(ascii: "\"usage\""), "ascii contains")
    expectTrue(!Data("x\"usag".utf8).contains(ascii: "\"usage\""), "ascii contains: shorter data")
    // 切片（startIndex 不是 0）、空行、CRLF、开头就是换行。
    let big = Data("zz\n\nfirst\r\nsecond\nrest".utf8)
    let slice = big[big.index(big.startIndex, offsetBy: 2)...]
    let (sl, sc) = slice.splitLines()
    expectEqual(sl.map { String(decoding: $0, as: UTF8.self) }, ["first\r", "second"], "slice: empty lines skipped, CR kept")
    expectEqual(sc, 16, "slice: consumed counts from the slice start")
    expectEqual(Data().splitLines().consumed, 0, "empty data")
    // 时间：快速路径只认整秒或三位小数，结果与格式化器相同；别的写法 fastUTC 返回 nil、交给格式化器。
    let f = ISO8601DateFormatter(); f.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
    let plain = ISO8601DateFormatter(); plain.formatOptions = [.withInternetDateTime]
    for s in ["2026-12-07T10:55:19.123Z", "2026-01-01T00:00:00.000Z", "2024-02-29T23:59:59.999Z", "2026-12-07T14:59:59.999Z"] {
        expectEqual(CostParse.fastUTC(s)?.timeIntervalSince1970, f.date(from: s)?.timeIntervalSince1970, "fast UTC = formatter \(s)")
    }
    for s in ["2026-12-07T14:59:59.999999999Z", "1999-12-31T12:00:00.987654Z", "2024-02-29T23:59:59.5Z", "2026-12-07T14:59:60.000Z",
              "2026-12-07T14:59:60Z", "2026-02-30T00:00:00Z", "2026-12-07T19:55:19+09:00"] {
        expectTrue(CostParse.fastUTC(s) == nil, "fast path declines \(s)")
        expectEqual(CostParse.date(s)?.timeIntervalSince1970, (f.date(from: s) ?? plain.date(from: s))?.timeIntervalSince1970, "same as formatter \(s)")
    }
    expectEqual(CostParse.date("2026-12-07T10:55:19Z")?.timeIntervalSince1970, 1796640919, "plain Z")
    expectEqual(CostParse.date("2026-12-07T19:55:19+09:00")?.timeIntervalSince1970, 1796640919, "offset goes through formatter")
    // 东京零点两侧：14:59:59.999Z 还是 7 号，15:00:00.000Z 是 8 号；九位小数不会被进位到 8 号。
    expectEqual(CostParse.date("2026-12-07T14:59:59.999Z").map(CostParse.dayKey), 20261207, "just before Tokyo midnight")
    expectEqual(CostParse.date("2026-12-07T15:00:00.000Z").map(CostParse.dayKey), 20261208, "Tokyo midnight")
    expectEqual(CostParse.date("2026-12-07T14:59:59.999999999Z").map(CostParse.dayKey), 20261207, "nine digits stay on the 7th")
    let edge = [("2026-12-07T14:59:59.999Z", "e1"), ("2026-12-07T15:00:00.000Z", "e2")].map { ts, id in
        Data(#"{"timestamp":"\#(ts)","requestId":"\#(id)","message":{"id":"\#(id)","model":"claude-opus-5-5","usage":{"input_tokens":1000000,"output_tokens":0}}}"#.utf8)
    }
    var edgeSeen: [String] = []
    let edgeEvents = CostParse.claude(lines: edge, seen: &edgeSeen)
    expectEqual(edgeEvents.map { CostParse.dayKey($0.date) }, [20261207, 20261208], "events land on either side of midnight")
    // 字段顺序打乱、正文里带转义的 "usage" 字样，照样只按真正的 usage 算。
    let shuffled = #"{"message":{"usage":{"output_tokens":7,"input_tokens":5},"content":"say \"usage\": 99","model":"claude-opus-5-5","id":"s1"},"requestId":"s1","timestamp":"2026-12-07T00:00:00.000Z"}"#
    var shuffledSeen: [String] = []
    expectEqual(CostParse.claude(lines: [Data(shuffled.utf8)], seen: &shuffledSeen).map(\.usage), [TokenUsage(input: 5, cacheWrite: 0, cacheRead: 0, output: 7)], "shuffled fields")
    expectTrue(CostParse.date("garbage") == nil, "garbage")
}

private func testTotals() {
    let now = Date(timeIntervalSince1970: 1_790_400_000)     // 2026-09-26 14:20 JST
    let rows = [
        CostRow(day: 20260926, provider: .claude, model: "a", usd: 3),      // 今天
        CostRow(day: 20260926, provider: .codex, model: "b", usd: 2),       // 今天，另一个来源
        CostRow(day: 20260920, provider: .claude, model: "a", usd: 5),      // 最近 7 天的第一天
        CostRow(day: 20260919, provider: .claude, model: "a", usd: 4),      // 前 7 天的最后一天
        CostRow(day: 20260913, provider: .codex, model: "b", usd: 6),       // 前 7 天的第一天
        CostRow(day: 20260912, provider: .claude, model: "a", usd: 100),    // 更早，只算进本月
        CostRow(day: 20260831, provider: .claude, model: "a", usd: 1000),   // 上个月，都不算
        CostRow(day: 20260927, provider: .claude, model: "a", usd: 7),      // 明天（时钟偏差），都不算
    ]
    let t = CostTotals.build(rows: rows, unpriced: [:], unread: false, now: now)
    expectEqual(t.today.known, 5, "today sums both providers")
    // 本月视图的周期总额（9 月 1 日到今天，不含上月和明天）。
    let month = CostSummary.build(rows: rows, period: .month, now: now)
    expectEqual(month.providers.reduce(0) { $0 + $1.total }, 120, "month view total = Sep 1 … today")
    expectEqual(month.providers.reduce(0) { $0 + $1.daily.reduce(0, +) }, 120, "month view daily bars add up to the same total")
    expectEqual(t.last7.known, 10, "last 7 days include today")
    expectEqual(t.prev7.known, 10, "previous 7 days")
    expectEqual(t.weekChange, 0, "same spend = 0% change")
    expectEqual(CostTotals(last7: Spend(usd: 5)).weekChange, nil, "no previous spend = no change shown")
    expectEqual(t.current(at: now)?.today.known, 5, "same Tokyo day: shown")
    expectEqual(t.current(at: now.addingTimeInterval(9 * 3600 + 40 * 60 + 1)), nil, "after Tokyo midnight, before recompute: hidden (not yesterday as today)")
}

// MARK: - Antigravity

private func pbVarint(_ v: Int) -> [UInt8] {
    var v = UInt64(v), out: [UInt8] = []
    while v >= 0x80 { out.append(UInt8(v & 0x7F) | 0x80); v >>= 7 }
    out.append(UInt8(v)); return out
}
private func pbInt(_ f: Int, _ v: Int) -> [UInt8] { pbVarint(f << 3) + pbVarint(v) }
private func pbBytes(_ f: Int, _ b: [UInt8]) -> [UInt8] { pbVarint(f << 3 | 2) + pbVarint(b.count) + b }
private func pbStr(_ f: Int, _ s: String) -> [UInt8] { pbBytes(f, Array(s.utf8)) }
private func pbKV(_ k: String, _ v: String) -> [UInt8] { pbBytes(20, pbStr(1, k) + pbStr(2, v)) }

/// 手工拼一行 gen_metadata：顶层字段 1 是主体。
private func agyRow(model: String, request: String?, input: Int, cacheRead: Int?, output: Int, step: String = "5") -> Data {
    var usage = pbInt(1, 1532) + pbInt(2, input) + pbInt(3, output)
    if let cacheRead { usage += pbInt(5, cacheRead) }
    usage += pbInt(9, max(0, output - 25)) + pbInt(10, min(output, 25))
    var body = pbBytes(4, usage) + pbStr(19, model) + pbKV("trajectory_id", "t") + pbKV("last_step_index", step)
    if let request { body += pbKV("request_id", request) }
    return Data(pbStr(2, "x") + pbBytes(1, body))
}

private func sqliteBlob(_ data: Data) -> String {
    "X'" + data.map { String(format: "%02x", $0) }.joined() + "'"
}

func agyTimestampBlob(_ date: Date, field: Int) -> String {
    sqliteBlob(Data(pbBytes(field, pbInt(1, Int(date.timeIntervalSince1970)))))
}

func withAgyFixture(_ body: (URL, URL) throws -> Void) throws {
    let fm = FileManager.default
    let home = fm.temporaryDirectory.appendingPathComponent("reverie-agy-\(UUID())")
    let dir = URL(fileURLWithPath: AntigravityReader.root(home: home.path))
    try fm.createDirectory(at: dir, withIntermediateDirectories: true)
    defer { try? fm.removeItem(at: home) }
    try body(home, dir)
}

func setDatabaseDate(_ url: URL, modified: Date, created: Date) throws {
    let fm = FileManager.default
    // macOS 会顺带把创建日期提早到修改日期；随后显式恢复夹具的创建日期。
    try fm.setAttributes([.modificationDate: modified], ofItemAtPath: url.path)
    try fm.setAttributes([.creationDate: created], ofItemAtPath: url.path)
}

func agyInsert(_ idx: Int, model: String = "gemini-4-neon", input: Int = 1_000_000, step: String = "5") -> String {
    let data = agyRow(model: model, request: "q-\(idx)", input: input, cacheRead: nil, output: 0, step: step)
    return "INSERT INTO gen_metadata VALUES (\(idx), \(sqliteBlob(data)));"
}

private func testAntigravityDatabaseIdentity() throws {
    try withAgyFixture { home, dir in
        let url = dir.appendingPathComponent("session.db")
        let replacement = dir.appendingPathComponent("replacement.tmp")
        let wal = dir.appendingPathComponent("session.db-wal")
        let now = Date()
        let day1 = now.addingTimeInterval(-2 * 86_400)
        let day2 = now.addingTimeInterval(-86_400)
        let birth = now.addingTimeInterval(86_400)
        for (file, input) in [(url, 1_000_000), (replacement, 2_000_000)] {
            withTestSQLite(at: file) { database in
                executeTestSQLite(database, "CREATE TABLE gen_metadata (idx INTEGER PRIMARY KEY, data BLOB);")
                executeTestSQLite(database, agyInsert(0, input: input))
            }
            try setDatabaseDate(file, modified: day1, created: birth)
        }
        let mainInode = AntigravityReader.stamp(of: url)!.inode
        try Data().write(to: wal)
        try setDatabaseDate(wal, modified: day1, created: birth)
        let oldStamp = AntigravityReader.stamp(of: url)!
        expectEqual(oldStamp.inode, mainInode, "empty WAL does not overwrite main database inode")
        let initial = CostStore.scan(from: .init(), home: home.path, now: now)
        expectEqual(initial.cache.files.values.first?.rows.first?.usd, 3, "original database counted")

        expectEqual(Darwin.rename(replacement.path, url.path), 0, "replace the main database atomically")
        let replacedStamp = AntigravityReader.stamp(of: url)!
        expectEqual(replacedStamp.size, oldStamp.size, "replaced database has the same size")
        expectEqual(replacedStamp.mtime, oldStamp.mtime, "replaced database has the same mtime")
        expectTrue(replacedStamp.inode != oldStamp.inode, "only the main database inode identifies replacement")
        let replaced = CostStore.scan(from: initial.cache, home: home.path, now: now)
        let row = replaced.cache.files.values.first?.rows.first
        expectEqual(row?.usd, 6, "atomic replacement with unchanged WAL rescans the new database")
        expectEqual(row?.day, CostParse.dayKey(birth), "new database uses its creation date, not the copied mtime")

        try FileManager.default.removeItem(at: wal)
        try setDatabaseDate(url, modified: day2, created: birth)
        let checkpoint = CostStore.scan(from: replaced.cache, home: home.path, now: now)
        expectEqual(checkpoint.cache.files.values.first?.rows, row.map { [$0] }, "checkpoint with unchanged last index does not redate or double-count")
        expectEqual(checkpoint.cache.files.values.first?.inode, replacedStamp.inode, "WAL disappearance does not reset database identity")
        expectEqual(checkpoint.cache.files.values.first?.parsed, 1, "checkpoint keeps the cursor")
    }
}

private func testAntigravityInternalDates() throws {
    try withAgyFixture { home, dir in
        let steps = dir.appendingPathComponent("steps.db")
        let trajectory = dir.appendingPathComponent("trajectory.db")
        let now = Date()
        let birth = now.addingTimeInterval(-3 * 86_400)
        let day1 = now.addingTimeInterval(-2 * 86_400)
        let day2 = now.addingTimeInterval(-86_400)
        withTestSQLite(at: steps) { database in
            executeTestSQLite(database, "CREATE TABLE gen_metadata (idx INTEGER PRIMARY KEY, data BLOB);")
            executeTestSQLite(database, "CREATE TABLE steps (idx INTEGER PRIMARY KEY, metadata BLOB);")
            executeTestSQLite(database, "INSERT INTO steps VALUES (5, \(agyTimestampBlob(day1, field: 1))), (8, X'00'), (10, \(agyTimestampBlob(day2, field: 1)));")
            executeTestSQLite(database, agyInsert(0, step: "3") + agyInsert(1, step: "8"))
        }
        withTestSQLite(at: trajectory) { database in
            executeTestSQLite(database, "CREATE TABLE gen_metadata (idx INTEGER PRIMARY KEY, data BLOB);")
            executeTestSQLite(database, "CREATE TABLE trajectory_metadata_blob (id TEXT PRIMARY KEY, data BLOB);")
            executeTestSQLite(database, "INSERT INTO trajectory_metadata_blob VALUES ('main', \(agyTimestampBlob(day1, field: 2)));")
            executeTestSQLite(database, agyInsert(0))
        }
        for url in [steps, trajectory] { try setDatabaseDate(url, modified: day1, created: birth) }
        let first = CostStore.scan(from: .init(), home: home.path, now: now)
        withTestSQLite(at: steps) { executeTestSQLite($0, agyInsert(2, step: "10")) }
        withTestSQLite(at: trajectory) { executeTestSQLite($0, agyInsert(1)) }
        for url in [steps, trajectory] { try setDatabaseDate(url, modified: day2, created: birth) }
        let incremental = CostStore.scan(from: first.cache, home: home.path, now: now)
        let rows = incremental.cache.files.keys.sorted().flatMap { incremental.cache.files[$0]!.rows }
        expectEqual(rows, CostStore.fullScanRows(home: home.path), "internal times make full and incremental scans agree")
        let stepRows = incremental.cache.files.first { $0.key.hasSuffix("/steps.db") }!.value.rows
        expectEqual(stepRows.map(\.day), [birth, day1, day2].map(CostParse.dayKey),
                    "future steps are ignored; older valid and exact steps still supply their dates")
        expectEqual(stepRows.map(\.requests), [1, 1, 1], "each request keeps the appropriate date")
        let trajectoryRows = incremental.cache.files.first { $0.key.hasSuffix("/trajectory.db") }!.value.rows
        expectEqual(trajectoryRows.map(\.day), [CostParse.dayKey(day1)], "both requests fall back to trajectory creation")
        expectEqual(trajectoryRows.map(\.requests), [2], "trajectory time is stable across appends")
        expectTrue(incremental.cache.files.values.allSatisfy { $0.usesModifiedDate == nil }, "internal database dates do not depend on mtime")
    }
}

private func testAntigravityParse() {
    let stepMeta = Data(pbBytes(1, pbInt(1, 1_790_000_000) + pbInt(2, 500_000_000)))
    let fallback = Date(timeIntervalSince1970: 1_000)
    func rec(_ i: Int, _ d: Data, step: Data? = nil) -> CostParse.AgyRecord { .init(idx: i, data: d, stepMeta: step, fallback: fallback) }

    let a = agyRow(model: "gemini-4-neon", request: "q-1", input: 3094, cacheRead: 315_893, output: 202)
    var seen: [String] = []
    let first = CostParse.antigravity(records: [rec(0, a, step: stepMeta), rec(1, a), rec(2, agyRow(model: "gemini-4-neon-high", request: "q-2", input: 10, cacheRead: nil, output: 5))], seen: &seen)
    expectEqual(first.count, 2, "same request_id counts once")
    expectEqual(first[0].usage, TokenUsage(input: 3094, cacheWrite: 0, cacheRead: 315_893, output: 202), "new input / cache read / output (thinking included)")
    expectEqual(first[0].model, "gemini-4-neon", "model id")
    expectEqual(first[0].date, Date(timeIntervalSince1970: 1_790_000_000.5), "time from the last step's metadata")
    expectEqual(first[1].date, fallback, "no step metadata falls back to file time")
    expectEqual(first[1].model, "gemini-4-neon", "tier suffix -high dropped")
    expectEqual(first[1].usage.cacheRead, 0, "missing cache_read is 0")
    let usd = Pricing.usd(first[0].usage, model: first[0].model) ?? -1
    expectTrue(abs(usd - (3094 * 3 + 202 * 15 + 315_893 * 0.15) / 1e6) < 1e-9, "neon price applied")
    let again = CostParse.antigravity(records: [rec(3, a), rec(4, agyRow(model: "gemini-3.5-flash-lite", request: "q-3", input: 100, cacheRead: nil, output: 10))], seen: &seen)
    expectEqual(again.map(\.model), ["gemini-3.5-flash-lite"], "seen request_ids carry across batches")
    expectEqual(CostParse.agyLastStepIndex(a), 5, "last_step_index read from key/value pairs")
    var unpriced: Set<String> = []
    let rows = CostParse.rows(first + [CostEvent(date: fallback, provider: .antigravity, model: "gemini-9-unknown", usage: TokenUsage(input: 1))], unpriced: &unpriced)
    expectTrue(!rows.contains { $0.model == "gemini-9-unknown" }, "unpriced model produces no row")
    expectEqual(unpriced, ["gemini-9-unknown"], "unpriced model reported")
    for t in ["high", "xhigh", "medium", "low", "tiered-high", "trial"] {
        expectEqual(Pricing.normalize("gemini-4-argon-\(t)", provider: .antigravity), "gemini-4-argon", "suffix \(t)")
    }
    expectEqual(Pricing.normalize("gemini-3.5-flash-lite", provider: .antigravity), "gemini-3.5-flash-lite", "no suffix unchanged")
    expectEqual(CostParse.antigravity(records: [rec(9, Data([0x0A, 0xFF, 0xFF]))], seen: &seen).count, 0, "garbage blob is skipped, not a crash")
}

private func testColdAntigravityScan() throws {
    let fm = FileManager.default
    let home = fm.temporaryDirectory.appendingPathComponent("reverie-agy-\(UUID())").resolvingSymlinksInPath()
    let folder = URL(fileURLWithPath: AntigravityReader.root(home: home.path))
    try fm.createDirectory(at: folder, withIntermediateDirectories: true)
    defer { try? fm.removeItem(at: home) }
    let url = folder.appendingPathComponent("session.db")
    let now = Date()
    func sqlBlob(_ data: Data) -> String { "X'" + data.map { String(format: "%02x", $0) }.joined() + "'" }
    func insert(_ index: Int, request: Int) -> String {
        let data = agyRow(model: "gemini-4-neon", request: "q-\(request)", input: 1_000_000, cacheRead: nil, output: 0)
        return "INSERT INTO gen_metadata VALUES (\(index), \(sqlBlob(data)));"
    }
    withTestSQLite(at: url) { database in
        executeTestSQLite(database, "CREATE TABLE gen_metadata (idx INTEGER PRIMARY KEY, data BLOB);")
        executeTestSQLite(database, "CREATE TABLE steps (idx INTEGER PRIMARY KEY, metadata BLOB);")
        let metadata = Data(pbBytes(1, pbInt(1, 1_790_000_000)))
        executeTestSQLite(database, "INSERT INTO steps VALUES (5, \(sqlBlob(metadata)));")
        executeTestSQLite(database, (1...12).map { insert($0, request: $0) }.joined())
    }
    try fm.setAttributes([.modificationDate: now.addingTimeInterval(-90_000)], ofItemAtPath: url.path)
    let cold = CostStore.scan(from: .init(), home: home.path, now: now)
    expectEqual(cold.cache.files.count, 1, "only the fixture Antigravity database is scanned")
    let key = cold.cache.files.keys.first!
    expectEqual(cold.cache.files[key]?.seen, (5...12).map { "q-\($0)" }, "cold SQLite session retains the last eight request IDs")
    expectFalse(CostStore.scan(from: cold.cache, home: home.path, now: now).dirty, "unchanged SQLite session is clean")
    try fm.setAttributes([.modificationDate: now.addingTimeInterval(-89_000)], ofItemAtPath: url.path)
    let checkpoint = CostStore.scan(from: cold.cache, home: home.path, now: now)
    expectTrue(checkpoint.dirty, "database timestamp change refreshes the file stamp")
    expectEqual(checkpoint.cache.files[key]?.seenTrimmed, true, "same last index avoids rebuilding cold IDs")
    expectEqual(checkpoint.cache.files[key]?.rows, cold.cache.files[key]?.rows, "same last index retains totals")

    withTestSQLite(at: url) { database in
        executeTestSQLite(database, insert(13, request: 2) + insert(14, request: 12) + insert(15, request: 13))
    }
    try fm.setAttributes([.modificationDate: now], ofItemAtPath: url.path)
    let resumed = CostStore.scan(from: cold.cache, home: home.path, now: now)
    expectTrue(resumed.dirty, "appending SQLite requests marks the scan dirty")
    let rows = resumed.cache.files[key]?.rows
    expectEqual(rows, CostStore.fullScanRows(home: home.path), "resumed Antigravity amount and token counts match a full scan")
    expectEqual(rows?.first?.requests, 13, "older duplicate request IDs do not bill again")
    expectEqual(rows?.first?.usd, 39, "Antigravity resume adds exactly the one new request")

    withTestSQLite(at: url) { database in
        executeTestSQLite(database, (16...272).map { insert($0, request: $0) }.joined())
    }
    var batches: [Int] = []
    let streamed = AntigravityReader.read(url: url, after: 15, restoreSeen: false, fallback: now,
                                         prepare: { _ in }, consume: { batch, historical in
        expectFalse(historical, "incremental stream contains only new requests")
        batches.append(batch.count)
    })
    expectEqual(batches, [128, 128, 1], "large database yields bounded batches")
    expectEqual(streamed?.lastRead, 272, "stream advances to the last request it read")
}


private func testRewrittenSession() throws {
    let fm = FileManager.default
    let home = fm.temporaryDirectory.appendingPathComponent("reverie-rewrite-\(UUID())").resolvingSymlinksInPath()
    let folder = home.appendingPathComponent(".claude/projects")
    try fm.createDirectory(at: folder, withIntermediateDirectories: true)
    defer { try? fm.removeItem(at: home) }
    let url = folder.appendingPathComponent("rewrite.jsonl")
    let now = Date()
    func record(_ id: Int, tokens: Int) -> Data {
        Data((#"{"timestamp":"2026-12-07T12:00:00Z","requestId":"r\#(id)","message":{"id":"m\#(id)","model":"claude-opus-5-5","usage":{"input_tokens":\#(tokens)}}}"# + "\n").utf8)
    }
    let original = (1...12).reduce(into: Data()) { $0.append(record($1, tokens: 250000)) }
    try original.write(to: url)
    try fm.setAttributes([.modificationDate: now.addingTimeInterval(-100_000)], ofItemAtPath: url.path)
    let cold = CostStore.scan(from: .init(), home: home.path, now: now).cache
    let key = cold.files.keys.first!
    let first = cold.files[key]!
    expectTrue(first.seenTrimmed == true, "rewrite test starts from cold cache")
    let writer = try FileHandle(forWritingTo: url)
    try writer.write(contentsOf: record(1, tokens: 500000))
    try writer.close()
    try fm.setAttributes([.modificationDate: now.addingTimeInterval(-90_000)], ofItemAtPath: url.path)
    let rewritten = CostStore.scan(from: cold, home: home.path, now: now).cache
    expectEqual(rewritten.files[key]?.inode, first.inode, "equal-length fixture really rewrites in place")
    expectEqual(rewritten.files[key]?.size, first.size, "equal-length rewrite keeps file size")
    expectEqual(rewritten.files[key]?.rows, CostStore.fullScanRows(home: home.path), "equal-length rewrite matches full scan")
    expectEqual(rewritten.files[key]?.rows.first?.usd, 13, "original billed value was replaced")
    let append = try FileHandle(forWritingTo: url)
    try append.write(contentsOf: record(1, tokens: 750000))
    try append.seekToEnd()
    try append.write(contentsOf: record(13, tokens: 250000))
    try append.close()
    try fm.setAttributes([.modificationDate: now], ofItemAtPath: url.path)
    let result = CostStore.scan(from: rewritten, home: home.path, now: now).cache
    expectEqual(result.files[key]?.rows, CostStore.fullScanRows(home: home.path), "rewrite plus append matches full scan")
    expectEqual(result.files[key]?.rows.first?.usd, 15, "revised and appended requests count exactly once")
}

private func testOversizedLogLine() throws {
    let url = FileManager.default.temporaryDirectory.appendingPathComponent("reverie-long-\(UUID()).jsonl")
    defer { try? FileManager.default.removeItem(at: url) }
    var bytes = Data("first\n".utf8)
    bytes.append(Data(repeating: 65, count: JSONLReader.maxLineSize + 37))
    try bytes.write(to: url)
    var rows: [String] = []
    var oversized: [Int] = []
    let paused = JSONLReader.read(url: url, from: 0, chunkSize: 131_071, onOversize: { oversized.append($0) }) {
        rows += $0.map { String(decoding: $0, as: UTF8.self) }
    }
    expectEqual(paused, 6, "unfinished oversized line leaves last complete position")
    expectEqual(oversized, [], "unfinished tail is not yet reported as dropped")
    expectEqual(rows, ["first"], "oversized unfinished line is not parsed")
    bytes.append(Data("\nlast\n".utf8))
    try bytes.write(to: url)
    let done = JSONLReader.read(url: url, from: paused!, chunkSize: 131_071, onOversize: { oversized.append($0) }) {
        rows += $0.map { String(decoding: $0, as: UTF8.self) }
    }
    expectEqual(done, bytes.count, "progress includes the skipped long line after newline")
    expectEqual(rows, ["first", "last"], "the following line survives the skip")
    expectEqual(oversized, [6], "completed non-foldable line reports its byte offset")
}

import Foundation

func runOrcaAccountIndexTests() {
    let fm = FileManager.default
    let home = fm.temporaryDirectory.appendingPathComponent("reverie-orca-\(UUID())")
    let base = home.appendingPathComponent("Library/Application Support/orca")
    let database = base.appendingPathComponent("agent-session-domain.db")
    defer { try? fm.removeItem(at: home) }
    try! fm.createDirectory(at: base, withIntermediateDirectories: true)
    expectFalse(OrcaAccountIndex(home: home.path).available, "Orca 缺失不妨碍合并")
    expectFalse(fm.fileExists(atPath: database.path), "只读查询不创建库")

    let first = "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa"
    let second = "bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb"
    let handle = "cccccccc-cccc-4ccc-8ccc-cccccccccccc"
    let system = "dddddddd-dddd-4ddd-8ddd-dddddddddddd"
    let placeholder = "eeeeeeee-eeee-4eee-8eee-eeeeeeeeeeee"
    let stale = "ffffffff-ffff-4fff-8fff-ffffffffffff"
    let agy = base.path + "/agy-sessions/"
    // SHA256("mixed" / "fixed" / "second") 的前 16 字节，非账号摘要。
    let mixed = agy + "3f8fee624f43b2a9d685353269a0ab3e/conversations"
    let fixed = agy + "992a93455c71fedd36ac9bbc439952c0/conversations"
    let other = agy + "16367aacb67a4a017c8da8ab95682ccb/conversations"
    withTestSQLite(at: database) { db in
        executeTestSQLite(db, """
            CREATE TABLE agent_session_records(session_id TEXT, record_json TEXT);
            CREATE TABLE journal_items(session_id TEXT, owner_fence INTEGER, placement_json TEXT,
                turn_completed_at REAL, launch_account_json TEXT, turn_marker INTEGER, kind TEXT);
            CREATE INDEX journal_items_raw_turn_marker ON journal_items(session_id,owner_fence) WHERE turn_marker=1;
            INSERT INTO agent_session_records VALUES
            ('mixed','{"provider":"antigravity","launchedAccount":{"fence":4,"accountId":"\(second)"},"providerHandleChain":[{"mintedAtFence":1},{"mintedAtFence":2},{"mintedAtFence":3},{"mintedAtFence":4}]}'),
            ('fixed','{"provider":"antigravity","launchedAccount":{"fence":1,"accountId":"\(first)"},"providerHandleChain":[{"mintedAtFence":1}]}'),
            ('second','{"provider":"antigravity","launchedAccount":{"fence":1,"accountId":"\(first)"},"providerHandleChain":[{"mintedAtFence":1}]}'),
            ('claude','{"provider":"claude","launchedAccount":{"fence":1,"accountId":"\(first)"},"providerHandleChain":[{"mintedAtFence":1,"handle":{"sessionId":"\(handle)"}}]}'),
            ('codex','{"provider":"codex","launchedAccount":{"fence":1,"accountId":"\(second)"},"providerHandleChain":[{"mintedAtFence":1,"handle":{"threadId":"\(handle)"}}]}'),
            ('stale','{"provider":"codex","launchedAccount":{"fence":2,"accountId":"\(second)"},"providerHandleChain":[{"mintedAtFence":1,"handle":{"threadId":"\(stale)"}}]}'),
            ('system','{"provider":"claude","launchedAccount":{"fence":1,"route":"system","accountId":"\(first)"},"providerHandleChain":[{"mintedAtFence":1,"handle":{"sessionId":"\(system)"}}]}'),
            ('unknown','{"provider":"claude","launchedAccount":{"fence":1,"accountId":"system"},"providerHandleChain":[{"mintedAtFence":1,"handle":{"sessionId":"\(placeholder)"}}]}');
            INSERT INTO journal_items VALUES
            ('stale',1,'{"observedAt":1000}',3000,'{"fence":1,"route":"managed","accountId":"\(first)"}',1,'turn'),
            ('mixed',1,'{"observedAt":1000}',5000,'{"fence":1,"route":"managed","accountId":"\(first)"}',1,'turn'),
            ('mixed',2,'{"observedAt":4000}',6000,'{"fence":2,"route":"managed","accountId":"\(second)"}',1,'turn'),
            ('mixed',3,'{"observedAt":7000}',8000,NULL,1,'turn'),
            ('mixed',4,'{"observedAt":9000}',10000,NULL,1,'turn'),
            ('mixed',4,'{"observedAt":11000}',NULL,NULL,1,'turn'),
            ('mixed',1,'not json',NULL,'not json',0,'message');
            """)
    }

    let index = OrcaAccountIndex(home: home.path)
    expectTrue(index.available, "兼容的 Orca 索引可用")
    let a = SpendIdentity.digest(provider: .antigravity, value: first)
    let b = SpendIdentity.digest(provider: .antigravity, value: second)
    let resolve = index.resolver(provider: .antigravity, path: mixed + "/sub.db", sourceRoot: mixed)
    func at(_ seconds: Double) -> String? { resolve(Date(timeIntervalSince1970: seconds)) }
    expectEqual(resolve(nil), nil, "切换账号的会话不能套用最后一个账号")
    expectEqual(at(1), a, "轮次起点可计入第一账号")
    expectEqual(at(4.5), nil, "重叠账号不硬分")
    expectEqual(at(6), b, "REAL 轮次终点可计入第二账号")
    expectEqual(at(6.5), nil, "轮次之间不推测")
    expectEqual(at(7.5), nil, "历史轮次不借用最新 fence")
    expectEqual(at(9.5), b, "缺旧版轮次账号时只接受同一 fence 的启动账号")
    expectEqual(at(12), nil, "跨账号会话未结束轮次保留未知")
    expectTrue(index.signature(provider: .antigravity, path: "", sourceRoot: mixed) != nil, "多账号时间线提供缓存签名")
    for root in [fixed, other] {
        expectEqual(index.account(provider: .antigravity, path: "entry.db", sourceRoot: root), a, "同账号的不同会话合并")
    }
    expectEqual(index.account(provider: .antigravity, path: "", sourceRoot: "/other" + fixed), nil, "不按任意目录同名会话归属")
    expectEqual(index.account(provider: .claude, path: "/projects/\(handle).jsonl", sourceRoot: ""),
                SpendIdentity.digest(provider: .claude, value: first), "Claude 识别 sessionId")
    expectEqual(index.account(provider: .codex, path: "/sessions/rollout-2026-12-12T12-00-00-\(handle).jsonl", sourceRoot: ""),
                SpendIdentity.digest(provider: .codex, value: second), "Codex 识别 threadId")
    let pending = index.resolver(provider: .codex, path: "rollout-\(stale).jsonl", sourceRoot: "")
    expectEqual(pending(Date(timeIntervalSince1970: 2)), SpendIdentity.digest(provider: .codex, value: first), "旧轮次仍可独立识别")
    expectEqual(pending(Date(timeIntervalSince1970: 4)), nil, "新一代没有句柄时不能按旧账号认领整个文件")
    for name in [system, placeholder, "agent-" + handle] {
        expectEqual(index.account(provider: .claude, path: name + ".jsonl", sourceRoot: ""), nil, "不认系统、占位账号或不匹配的文件")
    }
    expectEqual(try! fm.contentsOfDirectory(atPath: base.path), [database.lastPathComponent], "只读打开不创建 WAL 或其他文件")
    // 同库内先后两个账号，另一个请求没有可靠时段。刷新归属不得改动总额。
    let source = URL(fileURLWithPath: mixed)
    try! fm.createDirectory(at: source, withIntermediateDirectories: true)
    let file = source.appendingPathComponent("shared.db")
    let date = Date(timeIntervalSince1970: 10)
    withTestSQLite(at: file) { db in
        executeTestSQLite(db, "CREATE TABLE gen_metadata (idx INTEGER PRIMARY KEY, data BLOB); CREATE TABLE steps (idx INTEGER PRIMARY KEY, metadata BLOB);")
        for i in [2, 7, 9] {
            executeTestSQLite(db, "INSERT INTO steps VALUES (\(i), \(agyTimestampBlob(Date(timeIntervalSince1970: Double(i)), field: 1)));" + agyInsert(i, step: String(i)))
        }
        executeTestSQLite(db, agyInsert(10, model: "gemini-9.9-neon", step: "9"))
    }
    let result = CostStore.scan(from: .init(), home: home.path, now: date, dynamicPrices: [:])
    let store = testCostStore()
    expectTrue(store.applyScanResult(result, generation: 0, expectedTimeZone: CostParse.timeZone.identifier, now: date), "mixed account scan applied")
    func week() -> SpendResult.Period? { store.result(at: date)?.period(.week) }
    expectEqual(store.result(at: date)?.totals.today.known, 9, "all accounts include unassigned")
    expectEqual(week()?.accounts[.antigravity]?.count, 3, "two accounts plus unassigned")
    expectEqual(week()?.accounts[.antigravity]?.first { $0.id == b }?.spend.unpriced, 1, "unknown rate attached to the right account")
    store.setSpendAccounts(["antigravity": b])
    expectEqual(store.result(at: date)?.totals.today.known, 3, "switch without rescanning")
    expectEqual(week()?.accounts[.antigravity]?.count, 3, "other accounts remain selectable")
    withTestSQLite(at: database) { db in
        executeTestSQLite(db, """
            UPDATE journal_items SET launch_account_json='{"fence":3,"route":"managed","accountId":"\(first)"}' WHERE owner_fence=3;
            """)
    }
    let mapped = CostStore.scan(from: result.cache, home: home.path, now: date, dynamicPrices: [:])
    expectEqual(publishedSpend(mapped.cache, now: date, selection: ["antigravity": a]).totals.today.known,
                6, "backfill account metadata even with unchanged session stamps")
    expectEqual(publishedSpend(mapped.cache, now: date).totals.today.known, 9, "remap does not change merged cost")
    withTestSQLite(at: database) { executeTestSQLite($0, "DROP INDEX journal_items_raw_turn_marker") }
    expectFalse(OrcaAccountIndex(home: home.path).available, "无轮次索引不扫描消息大表")
    let offline = CostStore.scan(from: mapped.cache, home: home.path, now: date, dynamicPrices: [:])
    expectEqual(offline.cache.files, mapped.cache.files, "keep known accounts while metadata is unavailable")
    let rate = Price(input: 4, output: 0, cacheRead: 0, cacheWrite: 0)
    let priced = CostStore.scan(from: offline.cache, home: home.path, now: date, dynamicPrices: ["gemini-9.9-neon": rate])
    expectEqual(publishedSpend(priced.cache, now: date, selection: ["antigravity": b]).totals.today.known,
                7, "offline repricing keeps account for known and newly priced requests")
    withTestSQLite(at: database) { executeTestSQLite($0, "CREATE INDEX journal_items_raw_turn_marker ON journal_items(session_id,owner_fence) WHERE turn_marker=1;") }
    withTestSQLite(at: file) { executeTestSQLite($0, agyInsert(11, step: "11")) }
    let fallback = CostStore.scan(from: priced.cache, home: home.path, now: date, dynamicPrices: ["gemini-9.9-neon": rate])
    expectEqual(publishedSpend(fallback.cache, now: date, selection: ["antigravity": "unknown"]).totals.today.known,
                3, "prior valid step supplies day but cannot assign a subsequent request to an earlier turn")
}

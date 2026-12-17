import Foundation
import CryptoKit
import SQLite3

/// 只取 Orca 会话、轮次和启动账号的投影；不读取凭证库、消息、完整记录或登录目录。
/// 一次后台扫描建立一次。索引不可用只影响归属，不决定是否纳入消费。
struct OrcaAccountIndex {
    private struct Span {
        let start: Int64
        let end: Int64?
        let account: String?
    }

    private struct Timeline {
        let fixed: String?
        let spans: [Span]
        private let maxEnds: [Int64]
        let signature: String?

        init(_ source: [Span]) {
            // 只有每一代都指向同一已知账号，才可以不依赖事件时间。
            let ids = Set(source.map(\.account))
            fixed = ids.count == 1 ? source.first?.account : nil
            spans = fixed == nil ? source.sorted { $0.start < $1.start } : []
            var end: Int64 = 0
            maxEnds = spans.map { span in
                end = max(end, span.end ?? .max)
                return end
            }
            if let fixed { signature = fixed }
            else if source.contains(where: { $0.account != nil }) {
                let text = source.map { "\($0.start):\($0.end ?? -1):\($0.account ?? "-")" }.sorted().joined(separator: ";")
                signature = Data(SHA256.hash(data: Data(text.utf8))).base64EncodedString()
            } else { signature = nil }
        }

        func resolve(_ at: Date?) -> String? {
            if let fixed { return fixed }
            guard signature != nil, let at else { return nil }
            let time = at.timeIntervalSince1970 * 1000
            // 前缀最大结束时间单调递增，二分跳过所有已结束的轮次，仍检查相交轮次。
            var first = 0, last = spans.count
            while first < last {
                let mid = (first + last) / 2
                if Double(maxEnds[mid]) < time { first = mid + 1 } else { last = mid }
            }
            var match: String?
            for span in spans[first...] {
                if Double(span.start) > time { break }
                if let end = span.end, Double(end) < time { continue }
                // 未知、未完结或冲突的记录不能替另一账号背书。
                guard span.start > 0, span.end != nil, let id = span.account,
                      match == nil || match == id else { return nil }
                match = id
            }
            return match
        }
    }

    private struct Session {
        let provider: CostProvider
        let latestFence: Int64?
        let latestAccount: String?
        var handles = [Int64: Set<String>]()
        var turns = [Int64: [Span]]()
    }

    private let agyPrefix: String
    private var entries = [CostProvider: [String: Timeline]]()
    private(set) var available = false

    init(home: String) {
        let base = home + "/Library/Application Support/orca/"
        agyPrefix = base + "agy-sessions/"
        guard let sessions = Self.read(base + "agent-session-domain.db") else { return }
        var byKey = [CostProvider: [String: [Span]]]()
        for (sessionID, session) in sessions {
            let directory = session.provider == .antigravity
                ? SHA256.hash(data: Data(sessionID.utf8)).prefix(16).map { String(format: "%02x", $0) }.joined() : ""
            var fences = Set(session.handles.keys).union(session.turns.keys)
            if let latest = session.latestFence { fences.insert(latest) }
            for fence in fences {
                let keys: Set<String>
                if session.provider == .antigravity {
                    keys = [directory]
                } else if let handles = session.handles[fence] {
                    keys = handles
                } else {
                    // 新一代的句柄尚未落盘：不能把旧句柄整份文件锁在上一账号上。
                    for key in Set(session.handles.values.flatMap { $0 }) {
                        byKey[session.provider, default: [:]][key, default: []].append(Span(start: 0, end: 0, account: nil))
                    }
                    continue
                }
                let fallback = Span(start: 0, end: 0, account: fence == session.latestFence ? session.latestAccount : nil)
                for key in keys {
                    byKey[session.provider, default: [:]][key, default: []] += session.turns[fence] ?? [fallback]
                }
            }
        }
        entries = byKey.mapValues { $0.mapValues(Timeline.init) }
        available = true
    }

    private func timeline(_ provider: CostProvider, _ path: String, _ sourceRoot: String) -> Timeline? {
        let key: String
        if provider == .antigravity {
            guard sourceRoot.hasPrefix(agyPrefix), sourceRoot.hasSuffix("/conversations") else { return nil }
            key = String(sourceRoot.dropFirst(agyPrefix.count).dropLast("/conversations".count))
        } else {
            let name = URL(fileURLWithPath: path).deletingPathExtension().lastPathComponent
            guard name.count == 36 || (provider == .codex && name.hasPrefix("rollout-")) else { return nil }
            key = String(name.suffix(36)).lowercased()
        }
        return entries[provider]?[key]
    }

    func resolver(provider: CostProvider, path: String, sourceRoot: String) -> (Date?) -> String? {
        let info = timeline(provider, path, sourceRoot)
        return { info?.resolve($0) }
    }

    func account(provider: CostProvider, path: String, sourceRoot: String, at: Date? = nil) -> String? {
        timeline(provider, path, sourceRoot)?.resolve(at)
    }

    func signature(provider: CostProvider, path: String, sourceRoot: String) -> String? {
        timeline(provider, path, sourceRoot)?.signature
    }

    private static func read(_ path: String) -> [String: Session]? {
        let fm = FileManager.default
        guard fm.fileExists(atPath: path) else { return nil }
        let wal = fm.fileExists(atPath: path + "-wal")
        guard !wal || fm.fileExists(atPath: path + "-shm") else { return nil }
        let uri = URL(fileURLWithPath: path).absoluteString + (wal ? "?mode=ro" : "?mode=ro&immutable=1")
        var raw: OpaquePointer?
        guard sqlite3_open_v2(uri, &raw, SQLITE_OPEN_READONLY | SQLITE_OPEN_URI, nil) == SQLITE_OK, let db = raw else {
            sqlite3_close(raw); return nil
        }
        defer { sqlite3_close(db) }
        sqlite3_busy_timeout(db, 100)
        guard sqlite3_exec(db, "PRAGMA query_only=ON; PRAGMA trusted_schema=OFF; BEGIN", nil, nil, nil) == SQLITE_OK else { return nil }
        defer { sqlite3_exec(db, "ROLLBACK", nil, nil, nil) }
        func query(_ sql: String, _ consume: (OpaquePointer) -> Void) -> Bool {
            var statement: OpaquePointer?
            guard sqlite3_prepare_v2(db, sql, -1, &statement, nil) == SQLITE_OK, let statement else { return false }
            defer { sqlite3_finalize(statement) }
            var status = sqlite3_step(statement)
            while status == SQLITE_ROW {
                consume(statement)
                status = sqlite3_step(statement)
            }
            return status == SQLITE_DONE
        }
        func text(_ row: OpaquePointer, _ index: Int32) -> String? {
            guard sqlite3_column_type(row, index) == SQLITE_TEXT, let value = sqlite3_column_text(row, index) else { return nil }
            return String(cString: value)
        }
        func identity(_ row: OpaquePointer, _ index: Int32, _ provider: CostProvider) -> String? {
            // 系统路由和旧版占位符不是稳定的账号 ID。
            guard let raw = text(row, index), UUID(uuidString: raw) != nil else { return nil }
            return SpendIdentity.digest(provider: provider, value: raw.lowercased())
        }
        var sessions = [String: Session]()
        let records = """
            SELECT r.session_id, json_extract(r.record_json,'$.provider'),
                   json_extract(r.record_json,'$.launchedAccount.fence'),
                   CASE WHEN coalesce(json_extract(r.record_json,'$.launchedAccount.route'),'managed')='managed'
                        THEN json_extract(r.record_json,'$.launchedAccount.accountId') END,
                   json_extract(h.value,'$.mintedAtFence'),
                   CASE json_extract(r.record_json,'$.provider')
                       WHEN 'claude' THEN json_extract(h.value,'$.handle.sessionId')
                       WHEN 'codex' THEN json_extract(h.value,'$.handle.threadId') END
            FROM agent_session_records r, json_each(r.record_json,'$.providerHandleChain') h
            """
        guard query(records, { row in
            guard let id = text(row, 0), let provider = CostProvider(rawValue: text(row, 1) ?? ""),
                  sqlite3_column_type(row, 4) == SQLITE_INTEGER else { return }
            if sessions[id] == nil {
                let latest = sqlite3_column_type(row, 2) == SQLITE_INTEGER ? sqlite3_column_int64(row, 2) : nil
                sessions[id] = Session(provider: provider, latestFence: latest,
                                       latestAccount: identity(row, 3, provider))
            }
            let fence = sqlite3_column_int64(row, 4)
            if let key = text(row, 5), UUID(uuidString: key) != nil {
                sessions[id]?.handles[fence, default: []].insert(key.lowercased())
            } else if provider == .antigravity {
                sessions[id]?.handles[fence] = []
            }
        }) else { return nil }

        // 强制走轮次部分索引；遇到不兼容的旧表则降级，不为查询账号遍历消息大表。
        let turns = """
            SELECT session_id, owner_fence, json_extract(placement_json,'$.observedAt'), turn_completed_at,
                   CASE WHEN json_extract(launch_account_json,'$.route')='managed'
                          AND json_extract(launch_account_json,'$.fence')=owner_fence
                        THEN json_extract(launch_account_json,'$.accountId') END,
                   launch_account_json IS NULL
            FROM journal_items INDEXED BY journal_items_raw_turn_marker
            WHERE turn_marker=1 AND kind='turn'
            """
        guard query(turns, { row in
            guard let id = text(row, 0), let provider = sessions[id]?.provider else { return }
            let fence = sqlite3_column_int64(row, 1)
            let start = sqlite3_column_int64(row, 2)
            // Orca 的结束毫秒时间戳使用 REAL 列；旧库和测试库也可以存整数。
            let end = [SQLITE_INTEGER, SQLITE_FLOAT].contains(sqlite3_column_type(row, 3)) ? sqlite3_column_int64(row, 3) : nil
            var account = identity(row, 4, provider)
            if fence == sessions[id]?.latestFence {
                let latest = sessions[id]?.latestAccount
                if sqlite3_column_int(row, 5) == 1 { account = latest }
                else if latest != nil && latest != account { account = nil }
            }
            let span = Span(start: start, end: end, account: account)
            sessions[id]?.turns[fence, default: []].append(span)
        }) else { return nil }
        return sessions
    }
}

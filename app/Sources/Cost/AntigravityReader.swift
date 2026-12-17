import Foundation
import SQLite3
import Darwin

/// 读 Antigravity CLI 的会话库（每个会话一个 sqlite，WAL 模式）：只读打开，读不了就返回 nil，由调用方跳过并写日志。
/// 解码在 `CostParse.antigravity`（纯逻辑），这里只负责从 gen_metadata / steps 里把 blob 拿出来。
enum AntigravityReader {
    static func root(home: String) -> String { home + "/.gemini/antigravity-cli/conversations" }

    /// WAL 模式下新写的内容先进 -wal 文件，增量判断要把两个文件都算上。
    static func stamp(of url: URL) -> (mtime: Date, size: Int, inode: UInt64)? {
        var info = stat()
        guard fstatat(AT_FDCWD, url.path, &info, 0) == 0, info.st_mode & S_IFMT == S_IFREG else { return nil }
        func modified(_ info: stat) -> Double {
            Double(info.st_mtimespec.tv_sec) + Double(info.st_mtimespec.tv_nsec) / 1e9
        }
        var size = Int(info.st_size)
        var mtime = modified(info)
        let mainInode = UInt64(info.st_ino)
        var walInfo = stat()
        if fstatat(AT_FDCWD, url.path + "-wal", &walInfo, 0) == 0 {
            guard walInfo.st_mode & S_IFMT == S_IFREG else { return nil }
            mtime = max(mtime, modified(walInfo))
            size += Int(walInfo.st_size)
        } else if errno != ENOENT {
            return nil
        }
        return (Date(timeIntervalSince1970: mtime), size, mainInode)
    }

    enum ReadMode { case reset, reprice, restore, append }
    struct ReadResult { let lastRead: Int? }

    static func birthDate(of url: URL) throws -> Date? {
        var info = stat()
        guard fstatat(AT_FDCWD, url.path, &info, 0) == 0 else {
            throw POSIXError(POSIXErrorCode(rawValue: errno) ?? .EIO)
        }
        let birth = info.st_birthtimespec
        guard birth.tv_sec > 0 else { return nil }
        return Date(timeIntervalSince1970: Double(birth.tv_sec) + Double(birth.tv_nsec) / 1e9)
    }

    /// 在同一只读快照里判断进度，最多每 128 条把 blob 交给消费方。
    /// 调用者只在返回成功后提交汇总，避免半途读失败留下部分数据。
    static func read(url: URL, after: Int, restoreSeen: Bool, fallback: Date, reprice: Bool = false,
                     readBirthDate: (URL) throws -> Date? = birthDate(of:),
                     prepare: (ReadMode) -> Void,
                     consume: ([CostParse.AgyRecord], _ historical: Bool) -> Void) -> ReadResult? {
        var db: OpaquePointer?
        // 系统自带的 sqlite 只读打开 WAL 库时，目录里没有 -shm / -wal 就会报「打不开」（它建不了 -shm）。
        // 没有 -wal 说明没有等着合并的新写入，主库文件就是全部内容，这时用 immutable 打开；有 -wal 就老老实实只读打开并读 WAL。
        let walSize = (try? FileManager.default.attributesOfItem(atPath: url.path + "-wal")[.size] as? Int) ?? 0
        let query = walSize == 0 ? "?mode=ro&immutable=1" : "?mode=ro"
        let allowed = CharacterSet.urlPathAllowed.subtracting(CharacterSet(charactersIn: "?#%"))
        guard let enc = url.path.addingPercentEncoding(withAllowedCharacters: allowed),
              sqlite3_open_v2("file:" + enc + query, &db, SQLITE_OPEN_READONLY | SQLITE_OPEN_URI, nil) == SQLITE_OK, let db else {
            sqlite3_close(db); return nil
        }
        defer { sqlite3_close(db) }
        sqlite3_busy_timeout(db, 500)
        // 最大序号和新增记录在同一个读事务（同一快照）里查，中间有新写入也不会一个看到一个看不到。
        guard sqlite3_exec(db, "BEGIN", nil, nil, nil) == SQLITE_OK else { return nil }
        defer { sqlite3_exec(db, "COMMIT", nil, nil, nil) }

        var maxStmt: OpaquePointer?
        guard sqlite3_prepare_v2(db, "SELECT COALESCE(MAX(idx), -1) FROM gen_metadata", -1, &maxStmt, nil) == SQLITE_OK else { return nil }
        guard sqlite3_step(maxStmt) == SQLITE_ROW else {
            sqlite3_finalize(maxStmt); return nil
        }
        let maxIdx = Int(sqlite3_column_int64(maxStmt, 0))
        sqlite3_finalize(maxStmt)
        if maxIdx == after, !reprice { return ReadResult(lastRead: nil) }
        let mode: ReadMode = maxIdx < after ? .reset : reprice ? .reprice : restoreSeen ? .restore : .append
        prepare(mode)

        var gen: OpaquePointer?
        guard sqlite3_prepare_v2(db, "SELECT idx, data FROM gen_metadata WHERE idx > ? ORDER BY idx", -1, &gen, nil) == SQLITE_OK else { return nil }
        defer { sqlite3_finalize(gen) }
        sqlite3_bind_int64(gen, 1, mode == .append ? Int64(after) : -1)

        func blob(_ s: OpaquePointer?, _ col: Int32) -> Data? {
            guard sqlite3_column_type(s, col) == SQLITE_BLOB else { return nil }
            let n = Int(sqlite3_column_bytes(s, col))
            guard n > 0, let p = sqlite3_column_blob(s, col) else { return Data() }
            return Data(bytes: p, count: n)
        }
        func statement(_ sql: String) -> OpaquePointer? {
            var stmt: OpaquePointer?
            guard sqlite3_prepare_v2(db, sql, -1, &stmt, nil) == SQLITE_OK else { return nil }
            return stmt
        }
        // <= 同时覆盖精确命中；如果其 metadata 没有有效时间，就继续找更早的一步。
        let step = statement("SELECT metadata, idx FROM steps WHERE idx <= ? AND metadata IS NOT NULL ORDER BY idx DESC")
        defer { sqlite3_finalize(step) }
        func stepDate(_ stmt: OpaquePointer?) -> (Date, Int64)? {
            guard let stmt else { return nil }
            while sqlite3_step(stmt) == SQLITE_ROW {
                if let data = blob(stmt, 0), let date = CostParse.agyTimestamp(data, field: 1) { return (date, sqlite3_column_int64(stmt, 1)) }
            }
            return nil
        }
        var conversationDate: Date?
        let trajectory = statement("SELECT data FROM trajectory_metadata_blob WHERE id = 'main' LIMIT 1")
        if let trajectory, sqlite3_step(trajectory) == SQLITE_ROW, let data = blob(trajectory, 0) {
            conversationDate = CostParse.agyTimestamp(data, field: 2, after: 946_684_800)
        }
        sqlite3_finalize(trajectory)
        let birth: Date?
        do { birth = try readBirthDate(url) } catch { return nil }
        var lastRead: Int?
        var rc: Int32 = SQLITE_ROW
        while rc == SQLITE_ROW {
            autoreleasepool {
                var history: [CostParse.AgyRecord] = []
                var fresh: [CostParse.AgyRecord] = []
                for _ in 0..<128 {
                    rc = sqlite3_step(gen)
                    guard rc == SQLITE_ROW else { break }
                    let idx = Int(sqlite3_column_int64(gen, 0))
                    guard idx >= 0, idx < Int.max else { rc = SQLITE_CORRUPT; break }
                    let historical = mode == .restore && idx <= after
                    if !historical { lastRead = idx }
                    guard let data = blob(gen, 1) else { continue }
                    var date: Date?, exact: Date?
                    if let step, let n = CostParse.agyLastStepIndex(data) {
                        sqlite3_reset(step)
                        sqlite3_bind_int64(step, 1, Int64(n))
                        if let (found, index) = stepDate(step) {
                            date = found
                            if index == Int64(n) { exact = found }
                        }
                    }
                    let internalDate = date ?? conversationDate
                    let record = CostParse.AgyRecord(idx: idx, data: data, stepMeta: nil,
                                                     fallback: internalDate ?? birth ?? fallback,
                                                     usesModifiedDate: internalDate == nil && birth == nil, stepTime: exact)
                    if historical { history.append(record) } else { fresh.append(record) }
                }
                if !history.isEmpty { consume(history, true) }
                if !fresh.isEmpty { consume(fresh, false) }
            }
        }
        return rc == SQLITE_DONE ? ReadResult(lastRead: lastRead) : nil
    }
}

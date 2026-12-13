import Foundation
import SQLite3

func withTestSQLite(at url: URL, _ body: (OpaquePointer) throws -> Void) rethrows {
    var handle: OpaquePointer?
    expectEqual(sqlite3_open(url.path, &handle), SQLITE_OK, "open SQLite fixture")
    let database = handle!
    defer { expectEqual(sqlite3_close(database), SQLITE_OK, "close SQLite fixture") }
    try body(database)
}

func executeTestSQLite(_ database: OpaquePointer, _ sql: String) {
    let result = sqlite3_exec(database, sql, nil, nil, nil)
    expectEqual(result, SQLITE_OK, "write SQLite fixture: \(String(cString: sqlite3_errmsg(database)))")
}

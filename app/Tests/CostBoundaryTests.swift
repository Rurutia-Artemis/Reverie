import Foundation

func verifyCostBoundaries() throws {
    try concurrentJSONLChanges()
    try migrateLegacyFingerprint()
    try middleRewriteThenAppend()
    try temporarilyUnavailableRoots()
    try legacyCacheOnIncompleteRelocation()
    try legacyCacheAcrossSplitCodexRoots()
    try unprojectableRecordDoesNotCommit()
}

private func claudeLine(id: Int, timestamp: String, tokens: Int = 250_000, padding: String = "") -> Data {
    let json = #"{"timestamp":"\#(timestamp)","padding":"\#(padding)","requestId":"r\#(id)","message":{"id":"m\#(id)","model":"claude-opus-5-5","usage":{"input_tokens":\#(tokens)}}}"#
    return Data((json + "\n").utf8)
}

private func middleRewriteThenAppend() throws {
    let fm = FileManager.default
    let home = fm.temporaryDirectory.appendingPathComponent("reverie-middle-\(UUID())").resolvingSymlinksInPath()
    let folder = home.appendingPathComponent(".claude/projects")
    try fm.createDirectory(at: folder, withIntermediateDirectories: true)
    defer { try? fm.removeItem(at: home) }
    let url = folder.appendingPathComponent("middle.jsonl")
    let now = Date()
    let timestamp = ISO8601DateFormatter().string(from: now)
    let padding = String(repeating: "x", count: 2048)
    let rows = (1...24).map { claudeLine(id: $0, timestamp: timestamp, padding: padding) }
    let initial = rows.reduce(into: Data()) { $0.append($1) }
    try initial.write(to: url)
    try fm.setAttributes([.modificationDate: now.addingTimeInterval(-90_000)], ofItemAtPath: url.path)
    let cold = CostStore.scan(from: .init(), home: home.path, now: now)
    let previous = cold.cache.files.values.first!
    expectEqual(previous.seen.count, 8, "middle rewrite starts with the trimmed cold cache")
    expectEqual(previous.seenTrimmed, true, "cold cache retains only a suffix of its deduplication history")

    let offset = rows.prefix(11).reduce(0) { $0 + $1.count }
    let changed = claudeLine(id: 12, timestamp: timestamp, tokens: 500_000, padding: padding)
    expectTrue(initial.count > 32 << 10 && offset > 4096 && offset + changed.count < initial.count - 4096,
               "middle edit is outside both previous samples")
    expectEqual(changed.count, rows[11].count, "middle edit has exactly the same length")
    let writer = try FileHandle(forWritingTo: url)
    try writer.seek(toOffset: UInt64(offset))
    try writer.write(contentsOf: changed)
    try writer.seekToEnd()
    try writer.write(contentsOf: claudeLine(id: 25, timestamp: timestamp))
    try writer.close()
    try fm.setAttributes([.modificationDate: now], ofItemAtPath: url.path)

    let increment = CostStore.scan(from: cold.cache, home: home.path, now: now)
    let full = CostStore.scan(from: .init(), home: home.path, now: now)
    let updatedRows = increment.cache.files.values.first?.rows
    expectEqual(updatedRows, full.cache.files.values.first?.rows, "middle edit plus append matches a full scan")
    expectEqual(updatedRows?.first?.tokens, 6_500_000, "rewritten tokens replace the prior amount")
    expectEqual(updatedRows?.first?.usd, 26, "rewritten and appended usage are charged once")
}

private func temporarilyUnavailableRoots() throws {
    let fm = FileManager.default
    let home = fm.temporaryDirectory.appendingPathComponent("reverie-offline-\(UUID())").resolvingSymlinksInPath()
    try fm.createDirectory(at: home, withIntermediateDirectories: true)
    defer { try? fm.removeItem(at: home) }
    let external = home.appendingPathComponent("external")
    let unplugged = home.appendingPathComponent("unplugged")
    let sources = CostStore.roots(home: home.path).map { $0.1 } + [AntigravityReader.root(home: home.path)]
    let directories = try sources.enumerated().map { i, path in
        let link = URL(fileURLWithPath: path)
        let destination = external.appendingPathComponent("source-\(i)")
        try fm.createDirectory(at: link.deletingLastPathComponent(), withIntermediateDirectories: true)
        try fm.createDirectory(at: destination, withIntermediateDirectories: true)
        try fm.createSymbolicLink(at: link, withDestinationURL: destination)
        return destination
    }
    let claude = directories[0].appendingPathComponent("claude.jsonl")
    let codex = directories[1].appendingPathComponent("codex.jsonl")
    let agy = directories[3].appendingPathComponent("agy.db")
    let today = Date()
    let timestamp = ISO8601DateFormatter().string(from: today)
    try claudeLine(id: 1, timestamp: timestamp).write(to: claude)
    let context = #"{"type":"turn_context","payload":{"model":"gpt-5.6-luna"}}"#
    let usage = #"{"timestamp":"\#(timestamp)","type":"event_msg","payload":{"type":"token_count","info":{"last_token_usage":{"input_tokens":1000000}}}}"#
    try Data((context + "\n" + usage + "\n").utf8).write(to: codex)
    withTestSQLite(at: agy) { db in
        executeTestSQLite(db, "CREATE TABLE gen_metadata (idx INTEGER PRIMARY KEY, data BLOB); INSERT INTO gen_metadata VALUES (1, X'');")
    }

    let saved = CostStore.scan(from: .init(), home: home.path, now: today)
    expectEqual(saved.cache.files.count, 3, "each mounted provider is scanned")
    expectTrue(saved.incompleteRoots.isEmpty, "all roots complete while mounted")
    func total(_ cache: CostStore.Cache) -> Double { CostStore.publication(cache, period: .week, now: today).totals.today }
    let amount = total(saved.cache)
    expectTrue(amount > 0, "test files contribute a nonzero amount")
    try fm.moveItem(at: external, to: unplugged)

    let offline = CostStore.scan(from: saved.cache, home: home.path, now: today)
    expectEqual(offline.incompleteRoots, Set(sources), "dangling roots are recorded as incomplete")
    expectEqual(offline.cache.files, saved.cache.files, "temporary loss keeps all cached physical paths")
    expectEqual(total(offline.cache), amount, "unplugging does not zero the reported amount")
    expectFalse(offline.dirty, "unplugging by itself does not write the cache")
    let first = CostStore.scan(from: .init(), home: home.path, now: today)
    expectTrue(first.cache.files.isEmpty && !first.dirty, "unavailable first scan does not persist an empty result")
    var legacy = saved.cache
    for path in legacy.files.keys { legacy.files[path]?.sourceRoot = nil }
    let legacyOffline = CostStore.scan(from: legacy, home: home.path, now: today)
    expectEqual(legacyOffline.cache.files, legacy.files, "older cache using only physical paths also survives")
    expectFalse(legacyOffline.dirty, "unplugging does not rewrite older cache entries")

    try fm.moveItem(at: unplugged, to: external)
    let append = try FileHandle(forWritingTo: claude)
    try append.seekToEnd()
    try append.write(contentsOf: claudeLine(id: 2, timestamp: timestamp))
    try append.close()
    let restored = CostStore.scan(from: offline.cache, home: home.path, now: today)
    expectTrue(restored.incompleteRoots.isEmpty, "restoring the directories completes the scan")
    expectEqual(total(restored.cache), amount + 1, "restored source resumes incrementally")

    let broken = directories[3].appendingPathComponent("broken.db")
    try Data("not a database".utf8).write(to: broken)
    let partial = CostStore.scan(from: restored.cache, home: home.path, now: today)
    expectEqual(partial.incompleteRoots, [sources[3]], "unreadable database marks just that root incomplete")
    expectEqual(partial.cache.files, restored.cache.files, "database read failure does not delete existing rows")
    let relocated = external.appendingPathComponent("new-database-mount")
    let link = URL(fileURLWithPath: sources[3])
    try fm.moveItem(at: directories[3], to: relocated)
    try fm.removeItem(at: link)
    try fm.createSymbolicLink(at: link, withDestinationURL: relocated)
    let partialMove = CostStore.scan(from: restored.cache, home: home.path, now: today)
    expectEqual(partialMove.cache.files, restored.cache.files, "incomplete relocation cannot add duplicate physical paths")
    try fm.removeItem(at: relocated.appendingPathComponent(broken.lastPathComponent))
    let afterMove = CostStore.scan(from: partialMove.cache, home: home.path, now: today)
    expectTrue(afterMove.incompleteRoots.isEmpty, "the relocated directory can complete")
    expectEqual(afterMove.cache.files.count, 3, "completed relocation replaces the old physical path")

    for url in [claude, codex, relocated.appendingPathComponent(agy.lastPathComponent)] {
        try fm.removeItem(at: url)
    }
    let deleted = CostStore.scan(from: afterMove.cache, home: home.path, now: today)
    expectTrue(deleted.dirty && deleted.cache.files.isEmpty, "complete enumeration prunes genuinely deleted files")
    expectEqual(total(deleted.cache), 0, "genuine deletions clear the amount")
}

private func legacyCacheOnIncompleteRelocation() throws {
    let fm = FileManager.default
    let home = fm.temporaryDirectory.appendingPathComponent("reverie-relocated-\(UUID())").resolvingSymlinksInPath()
    let original = home.appendingPathComponent("original")
    let relocated = home.appendingPathComponent("relocated")
    let link = home.appendingPathComponent(".claude/projects")
    defer { try? fm.removeItem(at: home) }
    for directory in [original, relocated, link.deletingLastPathComponent()] {
        try fm.createDirectory(at: directory, withIntermediateDirectories: true)
    }
    let oldFile = original.appendingPathComponent("a.jsonl")
    let newFile = relocated.appendingPathComponent("a.jsonl")
    let unreadable = relocated.appendingPathComponent("b.jsonl")
    let today = Date()
    let record = claudeLine(id: 1, timestamp: ISO8601DateFormatter().string(from: today), tokens: 25_750_000)
    try record.write(to: oldFile)
    try fm.createSymbolicLink(at: link, withDestinationURL: original)
    var legacy = CostStore.scan(from: .init(), home: home.path, now: today).cache
    expectEqual(legacy.files.count, 1, "legacy cache stores a single physical path")
    let oldPath = legacy.files.keys.first!
    expectTrue(oldPath.hasSuffix("/original/a.jsonl"), "first scan records the original mount path")
    legacy.files[oldPath]?.sourceRoot = nil
    legacy.files[oldPath]?.prefixHash = nil
    // 过一次 Codable，确保走的是缺字段的旧版 v3 数据形态。
    legacy = try JSONDecoder().decode(CostStore.Cache.self, from: JSONEncoder().encode(legacy))
    expectEqual(legacy.files[oldPath]?.rows.first?.input, 25_750_000, "legacy cached input")
    expectEqual(legacy.files[oldPath]?.sourceRoot, nil, "legacy cache has no root identifier")

    try fm.copyItem(at: oldFile, to: newFile)
    try Data("{}\n".utf8).write(to: unreadable)
    try fm.setAttributes([.posixPermissions: 0], ofItemAtPath: unreadable.path)
    try fm.removeItem(at: link)
    try fm.createSymbolicLink(at: link, withDestinationURL: relocated)

    let partial = CostStore.scan(from: legacy, home: home.path, now: today)
    expectEqual(partial.incompleteRoots, [link.path], "new directory cannot be fully read")
    expectEqual(partial.cache.files, legacy.files, "leave the legacy path and tokens exactly as they were")
    expectFalse(partial.dirty, "do not persist a partially relocated v3 cache")

    try fm.setAttributes([.posixPermissions: 0o600], ofItemAtPath: unreadable.path)
    let complete = CostStore.scan(from: partial.cache, home: home.path, now: today)
    expectTrue(complete.incompleteRoots.isEmpty && complete.dirty, "a complete scan replaces the relocated paths")
    expectEqual(complete.cache.files[oldPath], nil, "old physical path is removed")
    let newState = complete.cache.files.first { $0.key.hasSuffix("/relocated/a.jsonl") }?.value
    expectEqual(newState?.sourceRoot, link.path, "new path records the logical source")
    expectEqual(complete.cache.files.values.flatMap(\.rows).reduce(0) { $0 + $1.input }, 25_750_000,
                "a complete relocation still counts the request once")
}

private func legacyCacheAcrossSplitCodexRoots() throws {
    let fm = FileManager.default
    let home = fm.temporaryDirectory.appendingPathComponent("reverie-split-codex-\(UUID())")
    let oldActive = home.appendingPathComponent("old_act")
    let oldArchive = home.appendingPathComponent("old_arc")
    let newActive = home.appendingPathComponent("new_act")
    let active = home.appendingPathComponent(".codex/sessions")
    let archive = home.appendingPathComponent(".codex/archived_sessions")
    defer { try? fm.removeItem(at: home) }
    for directory in [oldActive, oldArchive, newActive, active.deletingLastPathComponent()] {
        try fm.createDirectory(at: directory, withIntermediateDirectories: true)
    }
    let now = Date()
    let timestamp = ISO8601DateFormatter().string(from: now)
    func writeSession(_ input: Int, to url: URL) throws {
        let context = #"{"type":"turn_context","payload":{"model":"gpt-5.6-luna"}}"#
        let usage = #"{"timestamp":"\#(timestamp)","payload":{"type":"token_count","info":{"last_token_usage":{"input_tokens":\#(input)}}}}"#
        try Data((context + "\n" + usage + "\n").utf8).write(to: url)
    }
    func totalInput(_ cache: CostStore.Cache) -> Int {
        cache.files.values.flatMap(\.rows).reduce(0) { $0 + $1.input }
    }
    let session = "s.jsonl"
    try writeSession(1_000_000, to: oldActive.appendingPathComponent(session))
    try writeSession(250_000, to: oldArchive.appendingPathComponent("a.jsonl"))
    try fm.createSymbolicLink(at: active, withDestinationURL: oldActive)
    try fm.createSymbolicLink(at: archive, withDestinationURL: oldArchive)
    let saved = CostStore.scan(from: .init(), home: home.path, now: now)
    expectTrue(saved.incompleteRoots.isEmpty, "both Codex roots were originally readable")
    expectEqual(saved.cache.files.count, 2, "original scan counts two sessions")
    expectEqual(totalInput(saved.cache), 1_250_000, "original Codex input total")
    var legacy = saved.cache
    for path in legacy.files.keys { legacy.files[path]?.sourceRoot = nil }
    legacy = try JSONDecoder().decode(CostStore.Cache.self, from: JSONEncoder().encode(legacy))
    expectTrue(legacy.files.values.allSatisfy { $0.sourceRoot == nil }, "old v3 cache does not store logical roots")

    try fm.copyItem(at: oldActive.appendingPathComponent(session), to: newActive.appendingPathComponent(session))
    try fm.removeItem(at: active)
    try fm.createSymbolicLink(at: active, withDestinationURL: newActive)
    try fm.removeItem(at: archive)
    try fm.createSymbolicLink(at: archive, withDestinationURL: home.appendingPathComponent("unmounted"))

    let partial = CostStore.scan(from: legacy, home: home.path, now: now)
    expectEqual(totalInput(partial.cache), 1_250_000, "readable relocated session must not double an unassigned old entry")
    expectEqual(partial.cache.files, legacy.files, "both original paths and all cached fields stay unchanged")
    expectEqual(partial.incompleteRoots, [active.path, archive.path], "the unavailable archive also defers the ambiguous active move")
    expectFalse(partial.dirty, "an ambiguous relocation does not overwrite the v3 cache")

    let alreadyIdentified = CostStore.scan(from: saved.cache, home: home.path, now: now)
    expectEqual(alreadyIdentified.incompleteRoots, [archive.path], "known ownership allows the active move independently")
    expectEqual(totalInput(alreadyIdentified.cache), 1_250_000, "known paths are not counted twice")
    expectTrue(alreadyIdentified.dirty && alreadyIdentified.cache.files.keys.contains { $0.hasSuffix("/new_act/s.jsonl") },
               "the active path is replaced when the old cache already identifies its root")

    try fm.removeItem(at: archive)
    try fm.createSymbolicLink(at: archive, withDestinationURL: oldArchive)
    let complete = CostStore.scan(from: partial.cache, home: home.path, now: now)
    expectTrue(complete.incompleteRoots.isEmpty && complete.dirty, "both readable roots allow the atomic migration")
    expectEqual(totalInput(complete.cache), 1_250_000, "completed relocation preserves the total")
    expectEqual(complete.cache.files.count, 2, "completed relocation keeps exactly two paths")
    let newSession = complete.cache.files.first { $0.key.hasSuffix("/new_act/s.jsonl") }
    let oldArchived = complete.cache.files.first { $0.key.hasSuffix("/old_arc/a.jsonl") }
    expectEqual(newSession?.value.sourceRoot, active.path, "new active path gains its logical root")
    expectEqual(oldArchived?.value.sourceRoot, archive.path, "old archived path gains its logical root")
}

private func unprojectableRecordDoesNotCommit() throws {
    let fm = FileManager.default
    let home = fm.temporaryDirectory.appendingPathComponent("reverie-bad-large-record-\(UUID())").resolvingSymlinksInPath()
    let folder = home.appendingPathComponent(".claude/projects")
    try fm.createDirectory(at: folder, withIntermediateDirectories: true)
    defer { try? fm.removeItem(at: home) }
    let url = folder.appendingPathComponent("damaged.jsonl")
    let now = Date()
    let timestamp = ISO8601DateFormatter().string(from: now)
    let original = claudeLine(id: 1, timestamp: timestamp)
    try original.write(to: url)
    let saved = CostStore.scan(from: .init(), home: home.path, now: now)
    let writer = try FileHandle(forWritingTo: url)
    try writer.seekToEnd()
    let corrupt = Data(repeating: 0x78, count: JSONLReader.chunkSize)
    for _ in 0..<5 { try writer.write(contentsOf: corrupt) }
    try writer.write(contentsOf: Data([0x0A]))
    try writer.write(contentsOf: claudeLine(id: 2, timestamp: timestamp))
    try writer.close()

    var diagnostics: [String] = []
    let incomplete = CostStore.scan(from: saved.cache, home: home.path, now: now, onDiagnostic: { diagnostics.append($0) })
    expectEqual(incomplete.incompleteRoots, [folder.path], "unprojectable large line marks its source incomplete")
    expectEqual(incomplete.cache.files, saved.cache.files, "unprojectable line preserves the old offset and charge")
    expectFalse(incomplete.dirty, "no bad offset gets committed, even if a later line would add a charge")
    expectEqual(diagnostics.count, 1, "oversized corruption reports a warning")
    expectTrue(diagnostics.first?.contains("byte \(original.count)") == true, "warning identifies the rejected byte offset")

    let cold = CostStore.scan(from: .init(), home: home.path, now: now, onDiagnostic: { _ in })
    expectEqual(cold.incompleteRoots, [folder.path], "a cold scan reports the same corruption")
    expectTrue(cold.cache.files.isEmpty && !cold.dirty, "a cold scan does not commit a partial charge")
}

private func concurrentJSONLChanges() throws {
    let fm = FileManager.default
    let home = fm.temporaryDirectory.appendingPathComponent("reverie-race-\(UUID())").resolvingSymlinksInPath()
    let root = home.appendingPathComponent(".claude/projects")
    try fm.createDirectory(at: root, withIntermediateDirectories: true)
    defer { try? fm.removeItem(at: home) }
    let url = root.appendingPathComponent("active.jsonl")
    let ts = ISO8601DateFormatter().string(from: Date())
    let first = claudeLine(id: 1, timestamp: ts)
    let second = claudeLine(id: 2, timestamp: ts, padding: String(repeating: "x", count: JSONLReader.chunkSize))
    let third = claudeLine(id: 3, timestamp: ts)
    try first.write(to: url)
    let initial = CostStore.scan(from: .init(), home: home.path)
    func append(_ bytes: Data) throws {
        let writer = try FileHandle(forWritingTo: url)
        defer { try? writer.close() }
        try writer.seekToEnd()
        try writer.write(contentsOf: bytes)
    }
    try append(second + third.prefix(10))
    let growing = CostStore.scan(from: initial.cache, home: home.path, beforeJSONLCommit: { _ in
        try! append(third.dropFirst(10))
    })
    expectTrue(growing.incompleteRoots.isEmpty, "a verified append does not invalidate the original snapshot")
    let frozen = growing.cache.files.values.first
    expectEqual(frozen?.parsed, first.count + second.count, "only complete lines advance the cursor")
    expectEqual(frozen?.size, first.count + second.count + 10, "retain original stamp so the next scan finds the tail")
    expectEqual(frozen?.rows.first?.requests, 2, "snapshot includes the second record, not the partial third")
    let resumed = CostStore.scan(from: growing.cache, home: home.path)
    expectEqual(resumed.cache.files, CostStore.scan(from: .init(), home: home.path).cache.files, "resumed digest and totals match cold scan")
    expectEqual(resumed.cache.files.values.first?.rows.first?.requests, 3, "next scan charges the completed tail once")
    let fourth = claudeLine(id: 4, timestamp: ts)
    try append(fourth)
    let conflict = CostStore.scan(from: resumed.cache, home: home.path, beforeJSONLCommit: { path in
        let writer = try! FileHandle(forWritingTo: path)
        try! writer.write(contentsOf: claudeLine(id: 1, timestamp: ts, tokens: 500_000))
        try! writer.close()
        try! append(claudeLine(id: 5, timestamp: ts))
    })
    expectEqual(conflict.incompleteRoots, [root.path], "a prefix edit plus growth is not an append")
    expectEqual(conflict.cache.files, resumed.cache.files, "changed prefix keeps old totals and offset")
    let recovered = CostStore.scan(from: conflict.cache, home: home.path)
    expectEqual(recovered.cache.files, CostStore.scan(from: .init(), home: home.path).cache.files, "rewrite recovers once stable")
    try append(claudeLine(id: 6, timestamp: ts))
    let truncated = CostStore.scan(from: recovered.cache, home: home.path, beforeJSONLCommit: { path in try! first.write(to: path) })
    expectEqual(truncated.incompleteRoots, [root.path], "truncation is not an append")
    expectEqual(truncated.cache.files, recovered.cache.files, "truncation cannot commit a stale total")
}

private func migrateLegacyFingerprint() throws {
    let fm = FileManager.default
    let home = fm.temporaryDirectory.appendingPathComponent("reverie-fnv-\(UUID())").resolvingSymlinksInPath()
    let root = home.appendingPathComponent(".claude/projects")
    try fm.createDirectory(at: root, withIntermediateDirectories: true)
    defer { try? fm.removeItem(at: home) }
    let url = root.appendingPathComponent("legacy.jsonl")
    let ts = ISO8601DateFormatter().string(from: Date())
    let first = claudeLine(id: 1, timestamp: ts)
    try first.write(to: url)
    var old = CostStore.scan(from: .init(), home: home.path).cache
    let key = old.files.keys.first!
    old.files[key]?.prefixSHA256 = nil
    old.files[key]?.prefixHash = first.reduce(UInt64(14695981039346656037)) { ($0 ^ UInt64($1)) &* 1099511628211 }
    let legacy = try JSONDecoder().decode(CostStore.Cache.self, from: JSONEncoder().encode(old))
    expectFalse(CostStore.scan(from: legacy, home: home.path).dirty, "unchanged legacy file needs no migration scan")
    let second = claudeLine(id: 2, timestamp: ts)
    let writer = try FileHandle(forWritingTo: url)
    try writer.seekToEnd()
    try writer.write(contentsOf: second)
    try writer.close()
    let migrated = CostStore.scan(from: legacy, home: home.path)
    let saved = try JSONDecoder().decode(CostStore.Cache.self, from: JSONEncoder().encode(migrated.cache))
    expectEqual(saved.files[key]?.prefixHash, nil, "no double fingerprint stored")
    expectEqual(saved.files[key]?.prefixSHA256?.count, 32, "new fingerprint round-trips")
    expectEqual(saved.files, CostStore.scan(from: .init(), home: home.path).cache.files, "legacy append matches fresh scan")
    let changed = claudeLine(id: 1, timestamp: ts, tokens: 500_000)
    let edit = try FileHandle(forWritingTo: url)
    try edit.write(contentsOf: changed)
    try edit.close()
    let rebuilt = CostStore.scan(from: legacy, home: home.path)
    expectEqual(rebuilt.cache.files[key]?.rows.first?.tokens, 750_000, "legacy prefix mismatch rebuilds the edited file")
}

import Foundation

/// 全量重扫的内存上限：读 128MB 的 jsonl，常驻内存最多涨 48MB。
/// 读块或解析的临时对象不及时回收时，内存会跟着读入量线性涨（读 128MB 就涨 128MB 以上），这里直接挂。
func runCostMemoryTests() {
    let dir = FileManager.default.temporaryDirectory.appendingPathComponent("reverie-mem-\(getpid())")
    try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
    defer { try? FileManager.default.removeItem(at: dir) }
    let url = dir.appendingPathComponent("big.jsonl")

    let ctx = #"{"timestamp":"2026-09-25T06:20:00Z","type":"turn_context","payload":{"model":"gpt-6-astra"}}"#
    let tc = #"{"timestamp":"2026-09-25T06:24:27.932Z","type":"event_msg","payload":{"type":"token_count","info":{"last_token_usage":{"input_tokens":300,"cached_input_tokens":100,"cache_write_input_tokens":0,"output_tokens":20,"total_tokens":320}}}}"#
    let filler = #"{"timestamp":"2026-09-25T06:24:28Z","type":"response_item","payload":{"type":"message","content":""# + String(repeating: "x", count: 3000) + #""}}"#
    var block = ctx + "\n"
    for i in 0..<300 { block += (i % 3 == 0 ? tc : filler) + "\n" }
    let blockData = Data(block.utf8)
    let repeats = (128 << 20) / blockData.count + 1
    FileManager.default.createFile(atPath: url.path, contents: nil)
    if let h = try? FileHandle(forWritingTo: url) {
        for _ in 0..<repeats { autoreleasepool { h.write(blockData) } }
        try? h.close()
    }
    let size = blockData.count * repeats

    let before = footprintMB()
    var peak = before
    var samples = 0
    var model: String?
    var events = 0
    let end = JSONLReader.read(url: url, from: 0) { lines in
        events += CostParse.codex(lines: lines, model: &model).count
        peak = max(peak, footprintMB())
        samples += 1
    }
    expectEqual(samples, (size + JSONLReader.chunkSize - 1) / JSONLReader.chunkSize, "sampled memory after every chunk")
    expectEqual(end, size, "reader consumed whole file")
    expectEqual(events, repeats * 100, "every token_count counted once")
    expectTrue(peak - before < 48, "full read of \(size >> 20)MB must stay under +48MB, grew \(Int(peak - before))MB — 读 jsonl 必须走 JSONLReader（每块一个 autoreleasepool）")
    print("CostMemoryTests passed (read \(size >> 20)MB, peak +\(Int(peak - before))MB)")
    try! verifyRepeatedLongLines(in: dir)
    try! verifyOversizedValidRecords(in: dir)
    try! verifyOversizedStructuredRecords(in: dir)
}

private func verifyOversizedValidRecords(in directory: URL) throws {
    let fm = FileManager.default
    let url = directory.appendingPathComponent("long-records.jsonl")
    fm.createFile(atPath: url.path, contents: nil)
    let file = try FileHandle(forWritingTo: url)
    func writeLongLine(_ prefix: String, suffix: String) throws {
        let block = Data(repeating: 0x78, count: JSONLReader.chunkSize)
        try file.write(contentsOf: Data(prefix.utf8))
        let offset = try file.offset()
        let beforeBoundary = block.count - Int(offset % UInt64(block.count)) - 1
        try file.write(contentsOf: block.prefix(beforeBoundary))
        // An escaped quote crosses the 4 MiB boundary; an escaped backslash follows it.
        try file.write(contentsOf: Data([0x5C, 0x22, 0x5C, 0x5C]))
        for _ in 0..<4 { try file.write(contentsOf: block) }
        try file.write(contentsOf: block.prefix(1 << 20))
        try file.write(contentsOf: Data(suffix.utf8))
        try file.write(contentsOf: Data([0x0A]))
    }
    try writeLongLine(#"{"timestamp":"2026-12-07T12:00:00Z","content":""#,
                      suffix: #"","requestId":"request","message":{"id":"message","model":"claude-opus-5-5","usage":{"input_tokens":1000000}}}"#)
    let ctx = #"{"type":"turn_context","payload":{"model":"gpt-5.6-luna"}}"# + "\n"
    try file.write(contentsOf: Data(ctx.utf8))
    try writeLongLine(#"{"timestamp":"2026-12-07T12:00:00Z","type":"event_msg","long_output":""#,
                      suffix: #"","payload":{"type":"token_count","info":{"last_token_usage":{"input_tokens":1000000}}}}"#)
    let size = Int(try file.offset())
    try file.close()

    let before = footprintMB()
    var peak = before
    var seen: [String] = [], model: String?
    var events: [CostEvent] = [], oversized: [Int] = []
    let end = JSONLReader.read(url: url, from: 0, onOversize: { oversized.append($0) }) { lines in
        events += CostParse.claude(lines: lines, seen: &seen)
        events += CostParse.codex(lines: lines, model: &model)
        peak = max(peak, footprintMB())
    }
    var unpriced: Set<String> = []
    let rows = CostParse.rows(events, unpriced: &unpriced)
    expectEqual(end, size, "both complete large records advance the raw byte position")
    expectEqual(oversized, [], "folding valid records does not discard them")
    expectEqual(rows.map(\.provider), [.claude, .codex], "both providers' records remain valid JSON")
    expectEqual(rows.map(\.input), [1_000_000, 1_000_000], "both huge records contribute every input token")
    expectEqual(rows.map(\.requests), [1, 1], "both huge requests are counted once")
    expectTrue(peak - before < 48, "large-line folding stays within the scan memory budget")
    print("CostMemoryTests passed (two oversized records, peak +\(Int(peak - before))MB, 1,000,000 input tokens each)")
}

private func verifyOversizedStructuredRecords(in directory: URL) throws {
    let fm = FileManager.default
    let now = Date()
    let timestamp = ISO8601DateFormatter().string(from: now)
    let claude = directory.appendingPathComponent(".claude/projects/structured.jsonl")
    let codex = directory.appendingPathComponent(".codex/sessions/structured.jsonl")
    let context = #"{"type":"turn_context","payload":{"model":"gpt-5.6-luna"}}"# + "\n"
    let claudeStart = #"{"timestamp":"\#(timestamp)","requestId":"structured","message":{"id":"msg","model":"claude-opus-5-5","usage":{"input_tokens":1000000},"extra":"#
    let codexStart = #"{"timestamp":"\#(timestamp)","type":"event_msg","payload":{"type":"token_count","extra":"#
    let codexEnd = #","info":{"last_token_usag\u0065":{"input_tokens":1000000}}}}"#
    let item = #"{"label":"short\"quoted","tags":["small","\u263a","🧱",{"again":["a","b",true,false,null,-3.14e+2]}]},"#
    let itemBytes = item.utf8.count
    let batch = Data(String(repeating: item, count: 4096).utf8)
    let escapedBeginning = #""cross"#
    let escapedEnd = #"\"chunk\\end","#.utf8

    for (url, prefix, suffix) in [(claude, claudeStart, "}}"), (codex, context + codexStart, codexEnd)] {
        try fm.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        fm.createFile(atPath: url.path, contents: nil)
        let file = try FileHandle(forWritingTo: url)
        defer { try? file.close() }
        try file.write(contentsOf: Data((prefix + #"{"groups":["#).utf8))

        func crossChunkInsideEscape() throws {
            let offset = Int(try file.offset())
            let chunk = JSONLReader.chunkSize
            let room = chunk - offset % chunk - escapedBeginning.utf8.count - 1
            let count = room >= 0 ? room : room + chunk
            for _ in 0..<(count / batch.count) { try file.write(contentsOf: batch) }
            let remaining = count % batch.count
            let items = remaining / itemBytes
            try file.write(contentsOf: batch.prefix(items * itemBytes))
            try file.write(contentsOf: Data(repeating: 0x20, count: remaining % itemBytes))
            try file.write(contentsOf: Data(escapedBeginning.utf8))
            expectEqual(Int(try file.offset()) % chunk, chunk - 1, "escape starts in the last byte of a chunk")
            try file.write(contentsOf: Data(escapedEnd))
        }

        try crossChunkInsideEscape()
        while Int(try file.offset()) < JSONLReader.maxLineSize + 4096 { try file.write(contentsOf: batch) }
        try crossChunkInsideEscape() // again after the reader has switched to streaming projection
        try file.write(contentsOf: Data((#"{}],"nested":{"unused":[{"more":["a","b"]}],"other":"short"}}"# + suffix + "\n").utf8))
        expectTrue(Int(try file.offset()) - (url == codex ? context.utf8.count : 0) > 17 << 20,
                   "each record exceeds 17 MiB without a single long string")
    }

    var maxGrowth = 0.0
    for url in [claude, codex] {
        let before = footprintMB()
        var peak = before
        var projected: [Data] = []
        var oversized: [Int] = []
        let end = JSONLReader.read(url: url, from: 0, onOversize: { oversized.append($0) }) { lines in
            projected.append(contentsOf: lines)
            peak = max(peak, footprintMB())
        }
        let size = try fm.attributesOfItem(atPath: url.path)[.size] as? Int
        expectEqual(end, size, "projection advances to the exact raw file end")
        expectEqual(oversized, [], "structured records are projectable")
        expectEqual(projected.count, url == codex ? 2 : 1, "all records survive projection")
        expectTrue((projected.last?.count ?? Int.max) < 512, "nested objects and arrays are not materialized")
        maxGrowth = max(maxGrowth, peak - before)
    }
    expectTrue(maxGrowth < 48, "structured projection stays within the scan memory budget")

    let scan = CostStore.scan(from: .init(), home: directory.path, now: now, onDiagnostic: { _ in })
    for url in [claude, codex] {
        let file = scan.cache.files.values.first { $0.sourceRoot == url.deletingLastPathComponent().path }
        expectEqual(file?.rows.map(\.input), [1_000_000], "full cost scan counts every input token in \(url.path)")
        expectEqual(file?.rows.map(\.requests), [1], "full scan counts the request exactly once")
        expectEqual(file?.parsed, file?.size, "the complete raw record offset is committed")
    }
    expectTrue(scan.incompleteRoots.isEmpty, "valid structured records do not mark either source incomplete")
    print("CostMemoryTests passed (two structured oversized records, peak +\(Int(maxGrowth))MB, 1,000,000 input tokens each)")
}

/// 本进程常驻内存（phys_footprint，MB）；查询失败直接让测试挂，不拿 0 充数。
private func footprintMB() -> Double {
    var info = task_vm_info_data_t()
    var count = mach_msg_type_number_t(MemoryLayout<task_vm_info_data_t>.size / MemoryLayout<integer_t>.size)
    let kr = withUnsafeMutablePointer(to: &info) {
        $0.withMemoryRebound(to: integer_t.self, capacity: Int(count)) { task_info(mach_task_self_, task_flavor_t(TASK_VM_INFO), $0, &count) }
    }
    if kr != KERN_SUCCESS {
        fputs("FAIL: task_info(TASK_VM_INFO) returned \(kr), cannot measure memory\n", stderr)
        exit(1)
    }
    return Double(info.phys_footprint) / 1_048_576
}

/// 大于一块但还不到投影阈值，行长略有不同。旧版每个文件约滞留一整行。
private func verifyRepeatedLongLines(in directory: URL) throws {
    let url = directory.appendingPathComponent("long-line.jsonl")
    let block = Data(repeating: 0x78, count: 1 << 20)
    let before = footprintMB()
    var peak = before
    for i in 1...12 {
        let padding = i * 7991
        try autoreleasepool {
            try Data("{\"content\":\"".utf8).write(to: url)
            let h = try FileHandle(forWritingTo: url)
            try h.seekToEnd()
            for _ in 0..<10 { try h.write(contentsOf: block) }
            try h.write(contentsOf: block.prefix(padding))
            try h.write(contentsOf: Data("\"}\n".utf8))
            let size = Int(try h.offset())
            try h.close()
            var lengths: [Int] = []
            let end = JSONLReader.read(url: url, from: 0) { lines in
                peak = max(peak, footprintMB())
                lengths.append(contentsOf: lines.map(\.count))
            }
            expectEqual(end, size, "long line consumes every raw byte")
            expectEqual(lengths, [size - 1], "long line below projection limit remains intact")
        }
    }
    expectTrue(peak - before < 48, "repeated long lines grew by \(Int(peak - before)) MB")
    print("CostMemoryTests passed (12 variable long lines, peak +\(Int(peak - before))MB)")
}

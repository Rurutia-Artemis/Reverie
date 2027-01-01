import Foundation

// 消费统计基准：把「来源 × 模型 × 天」汇总写到 tsv，用来比对改动前后、分两次扫与一次扫的结果是否一致。
//   bench <记录主目录> <out.tsv>                    空缓存一次扫完，打印用时
//   bench --two-step <记录主目录> <out.tsv> <对照表>  先扫一次；再按对照表（每行「被截短的文件\t完整文件」）把文件补全，增量扫第二次
//   bench --app <记录主目录> <out.tsv> <进度文件> [秒]  照 App 第一次统计的档位扫，边扫边存进度；给了秒数就在那时中断，再接着扫完
var args = Array(CommandLine.arguments.dropFirst())
let twoStep = args.first == "--two-step", app = args.first == "--app"
if twoStep || app { args.removeFirst() }
let home = args[0]
let out = args[1]
let t0 = Date()
let rows: [CostRow]
if twoStep {
    let pairs = (try! String(contentsOfFile: args[2], encoding: .utf8)).split(separator: "\n").map { $0.split(separator: "\t").map(String.init) }
    let (first, final) = CostStore.twoStepScanRows(home: home) {
        for p in pairs {
            try! FileManager.default.removeItem(atPath: p[0])
            try! FileManager.default.copyItem(atPath: p[1], toPath: p[0])
        }
    }
    // 第二次必须真的读到了补回的内容：请求数要比第一次多，否则对照无效。
    let n1 = first.reduce(0) { $0 + $1.requests }, n2 = final.reduce(0) { $0 + $1.requests }
    FileHandle.standardError.write(Data("first pass requests: \(n1), after increment: \(n2)\n".utf8))
    if n2 <= n1 { FileHandle.standardError.write(Data("FAIL: 增量那次没有多读到记录，截短的文件不在扫描范围里\n".utf8)); exit(1) }
    rows = final
} else if app {
    let progress = URL(fileURLWithPath: args[2]), stop = args.count > 3 ? Double(args[3]) : nil
    func round(until deadline: Double?) -> CostStore.ScanResult {
        let started = Date(), saved = CostStore.ScanProgress.load(at: progress), done = DispatchSemaphore(value: 0)
        var saves = 0, scan: CostStore.ScanResult!
        DispatchQueue(label: "bench", autoreleaseFrequency: .workItem).async(qos: CostStore.firstCountQoS, flags: .enforceQoS) {
            scan = CostStore.scan(from: .init(), home: home, progress: saved, saveProgress: { current in
                try! autoreleasepool { try current.save(at: progress) }
                saves += 1
            }, shouldStop: { deadline.map { Date().timeIntervalSince(started) > $0 } ?? false }, onDiagnostic: { _ in })
            done.signal()
        }
        done.wait()
        FileHandle.standardError.write(Data(String(format: "%@ in %.1f s, %d files from saved progress, saved %d times\n",
                                                   scan.finished ? "finished" : "stopped", Date().timeIntervalSince(started), saved.files.count, saves).utf8))
        return scan
    }
    var scan = round(until: stop)
    if !scan.finished { scan = round(until: nil) }
    if !scan.incompleteRoots.isEmpty { FileHandle.standardError.write(Data("FAIL: 有 \(scan.incompleteRoots.count) 个目录没读全\n".utf8)); exit(1) }
    rows = CostStore.accountRows(scan.cache, selection: [:])
} else {
    rows = CostStore.fullScanRows(home: home)
}
let secs = Date().timeIntervalSince(t0)
var agg: [String: CostRow] = [:]
for r in rows {
    let k = "\(r.provider.rawValue)\t\(r.model)\t\(r.day)"
    if var a = agg[k] {
        a.input += r.input; a.cacheWrite += r.cacheWrite; a.cacheRead += r.cacheRead; a.output += r.output
        a.usd += r.usd; a.requests += r.requests; agg[k] = a
    } else { agg[k] = r }
}
let lines = agg.keys.sorted().map { k -> String in
    let r = agg[k]!
    return "\(k)\t\(r.input)\t\(r.cacheWrite)\t\(r.cacheRead)\t\(r.output)\t\(r.requests)\t" + String(format: "%.6f", r.usd)
}
try! (lines.joined(separator: "\n") + "\n").write(toFile: out, atomically: true, encoding: .utf8)
FileHandle.standardError.write(Data(String(format: "%@: %.1f s, rows: %d\n", twoStep ? "two-step scan" : app ? "app scan" : "full scan", secs, lines.count).utf8))
// 内存上限：扫描过程中占用的最高内存。旧版漏了自动释放池，全量扫到 4 GB 把整机拖进换页；超过 400 MB 判失败。
var usage = rusage(); getrusage(RUSAGE_SELF, &usage)
let peakMB = Double(usage.ru_maxrss) / 1_048_576
FileHandle.standardError.write(Data(String(format: "peak memory: %.0f MB\n", peakMB).utf8))
if peakMB > 400 { FileHandle.standardError.write(Data("FAIL: 扫描最高占用超过 400 MB，查解析循环里有没有包 autoreleasepool、有没有整文件读进内存\n".utf8)); exit(1) }

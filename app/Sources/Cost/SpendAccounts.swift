import CryptoKit
import Foundation

enum SpendIdentity {
    static func digest(provider: CostProvider, value: String) -> String {
        let bytes = Data((provider.rawValue + ":" + value).utf8)
        return SHA256.hash(data: bytes).map { String(format: "%02x", $0) }.joined()
    }
}

struct SpendAccount: Identifiable, Equatable {
    let id: String
    let usd: Double
    let unpriced: Int
    let label: String
}

/// 用户明确指定的独立配置目录只代表一个分组，不访问登录文件。
struct SpendFolder: Codable, Equatable, Identifiable {
    let provider: CostProvider
    let path: String
    var id: String { SpendIdentity.digest(provider: provider, value: "folder:" + path) }
    var roots: [String] {
        guard path.hasPrefix("/"), path != "/", !path.utf8.contains(0),
              !(path as NSString).pathComponents.contains("..") else { return [] }
        switch provider {
        case .claude: return [path + "/projects"]
        case .codex: return [path + "/sessions", path + "/archived_sessions"]
        case .antigravity: return [path + "/conversations"]
        }
    }

    var isValid: Bool {
        roots.contains { root in
            var directory: ObjCBool = false
            return FileManager.default.fileExists(atPath: root, isDirectory: &directory)
                && directory.boolValue && FileManager.default.isReadableFile(atPath: root)
        }
    }

    static func orca(home: String) -> String { home + "/Library/Application Support/orca/agy-sessions" }

    private func overlaps(_ paths: [String]) -> Bool {
        func resolved(_ path: String) -> String {
            URL(fileURLWithPath: path, isDirectory: true).resolvingSymlinksInPath().standardizedFileURL.path + "/"
        }
        let others = paths.map(resolved)
        return roots.map(resolved).contains { a in others.contains { b in a.hasPrefix(b) || b.hasPrefix(a) } }
    }
    func overlaps(_ other: SpendFolder) -> Bool { overlaps(other.roots) }
    func overlapsDefaults(home: String) -> Bool {
        overlaps(CostStore.roots(home: home).map { $0.1 } + [AntigravityReader.root(home: home), Self.orca(home: home)])
    }
}

extension CostStore {
    struct SpendState: Codable, Equatable {
        var ledger: AgyLedger?
        var signature: String?
        var missing: [String: [Int: Int]] = [:]
        // 保留完整文件的 rows 供补价、增量与副本离线恢复；发布时优先用去重后明细。
        var credited: [CostRow]?
        var creditedMissing: [String: [Int: Int]]?
        var cuts: [String: CopyCut]?
        var retryCopies: Bool?
    }

    static func accountRows(_ cache: Cache, selection: [String: String]) -> [CostRow] {
        cache.files.keys.sorted().flatMap { path -> [CostRow] in
            guard let file = cache.files[path] else { return [] }
            let rows = file.spend.credited ?? file.rows
            guard !selection.isEmpty else { return rows }
            return rows.filter { row in
                guard let selected = selection[row.provider.rawValue] else { return true }
                return selected == (row.accountID ?? "unknown")
            }
        }
    }

    static func breakdown(_ cache: Cache, days: [Int]) -> [CostProvider: [SpendAccount]] {
        struct Amount { var usd = 0.0; var missing = 0 }
        var amounts = [CostProvider: [String: Amount]]()
        let range = Set(days)
        // 按路径排好再加：同一份缓存每次加出来的金额一分不差。
        for path in cache.files.keys.sorted() {
            guard let file = cache.files[path] else { continue }
            for row in file.spend.credited ?? file.rows where range.contains(row.day) {
                amounts[row.provider, default: [:]][row.accountID ?? "unknown", default: Amount()].usd += row.usd
            }
            let (provider, missing) = unpriced(file, at: path)
            for (id, dates) in missing {
                for (day, count) in dates where range.contains(day) {
                    amounts[provider, default: [:]][id, default: Amount()].missing += count
                }
            }
        }
        return amounts.mapValues { group in
            group.keys.sorted().map { id in
                let amount = group[id]!
                return SpendAccount(id: id, usd: amount.usd, unpriced: amount.missing, label: id.prefix(6).uppercased())
            }
        }
    }

    /// 一份文件里没有价格的请求：账号 → 哪一天 → 几条。
    private static func unpriced(_ file: FileState, at path: String) -> (CostProvider, [String: [Int: Int]]) {
        (path.hasSuffix(".db") ? .antigravity : file.sourceRoot?.hasSuffix("/projects") == true ? .claude : .codex,
         file.spend.creditedMissing ?? file.spend.missing)
    }

    /// 所选账号在这些天里没有价格的请求：哪一天有几条。
    static func unpriced(_ cache: Cache, days: [Int], selection: [String: String]) -> [CostProvider: [Int: Int]] {
        var out = [CostProvider: [Int: Int]]()
        let range = Set(days)
        for (path, file) in cache.files {
            let (provider, missing) = unpriced(file, at: path), chosen = selection[provider.rawValue]
            for (id, dates) in missing where chosen == nil || chosen == id {
                for (day, count) in dates where range.contains(day) { out[provider, default: [:]][day, default: 0] += count }
            }
        }
        return out
    }

    /// 先认领独立账号目录和 Orca 记录，再认领默认目录。不同配置根之间按请求 ID
    /// 去重，单库内用完整账本去重；同一根下的不同会话仍保留各自的局部编号空间。
    static func reconcileSpend(_ result: inout ScanResult, previousPrices: [String: Price]) {
        let files = result.cache.files
        let paths = files.keys.sorted()
        var claimed = Set<Data>()
        let groups = Dictionary(grouping: paths.filter { $0.hasSuffix(".db") }) { files[$0]?.sourceRoot ?? "" }
        let order = groups.keys.sorted { a, b in
            let suffix = "/.gemini/antigravity-cli/conversations"
            if a.hasSuffix(suffix) != b.hasSuffix(suffix) { return b.hasSuffix(suffix) }
            return a < b
        }
        for root in order {
            var newlyClaimed = Set<Data>()
            for path in groups[root] ?? [] {
                guard var file = files[path], let ledger = file.spend.ledger else { continue }
                let ids = ledger.requestHashes
                var duplicates = Set(ids.filter { claimed.contains($0) })
                newlyClaimed.formUnion(ids)
                var unpriced = Set<String>(), missing = [String: [Int: Int]]()
                let prices = file.pricedWith ?? previousPrices
                let credited = ledger.breakdown(claimed: &duplicates, unpriced: &unpriced, missing: &missing) {
                    Pricing.builtInTable[$0] ?? prices[$0]
                }
                let override = credited == file.rows ? nil : credited
                if file.spend.credited != override || file.spend.missing != missing {
                    file.spend.missing = missing
                    file.spend.credited = override
                    result.cache.files[path] = file
                    result.dirty = true
                }
            }
            claimed.formUnion(newlyClaimed)
        }
    }
}

extension CostStore {
    struct Root {
        let provider: CostProvider
        let logical: String
        var resolved: String?
        var folderID: String?
    }

    enum Directory: Equatable {
        case missing, unavailable
        case present(URL, device: Int32, inode: UInt64)

        static func check(_ url: URL) -> Self {
            var info = stat()
            if lstat(url.path, &info) != 0 {
                guard errno == ENOENT else { return .unavailable }
                // ENOENT 也可能来自悬空的上级链接。找到最近的实际父目录才确认缺失。
                let parent = url.deletingLastPathComponent()
                guard parent.path != url.path else { return .unavailable }
                return check(parent) == .unavailable ? .unavailable : .missing
            }
            guard fstatat(AT_FDCWD, url.path, &info, 0) == 0, info.st_mode & S_IFMT == S_IFDIR else {
                return .unavailable
            }
            return .present(url.resolvingSymlinksInPath(), device: info.st_dev, inode: UInt64(info.st_ino))
        }
    }

    struct SpendMapping {
        let available: Bool
        let signature: String?
        let resolve: (Date?) -> String?

        init(index: OrcaAccountIndex, root: Root, path: String) {
            if let id = root.folderID {
                available = true
                signature = id
                resolve = { _ in id }
            } else {
                available = index.available
                signature = index.signature(provider: root.provider, path: path, sourceRoot: root.logical)
                resolve = index.resolver(provider: root.provider, path: path, sourceRoot: root.logical)
            }
        }
    }

    /// 只允许 agy-sessions 本身为外盘链接；不跟随它下面的目录链接去找任意数据库。
    struct OrcaRoots {
        let parent: URL
        private let initial: Directory
        private let names: [String]?
        init(home: String) {
            parent = URL(fileURLWithPath: SpendFolder.orca(home: home), isDirectory: true)
            initial = Directory.check(parent)
            if case .present(let directory, _, _) = initial {
                names = try? FileManager.default.contentsOfDirectory(atPath: directory.path)
            } else { names = initial == .missing ? [] : nil }
        }

        func owns(_ logical: String) -> Bool { logical.hasPrefix(parent.path + "/") }
        var complete: Bool { names != nil && Directory.check(parent) == initial }

        func accepts(_ url: URL, logical: String) -> Bool {
            guard case .present(let directory, _, _) = initial else { return false }
            return url.path == directory.path + logical.dropFirst(parent.path.count)
        }

        func add(to roots: inout [Root]) {
            for name in (names ?? []).sorted() where name.count == 32 && name.allSatisfy(\.isHexDigit) {
                roots.append(Root(provider: .antigravity, logical: parent.path + "/" + name + "/conversations"))
            }
        }
    }
}

extension CostStore {
    /// 每个高优先级副本的完整行摘要对应一个已验证的共同前缀和剩余金额。
    /// 即使其中一份已离线，也能按仍存在的成员重新分配旧账，而非恢复已移除的主副本。
    struct CopyCut: Codable, Equatable {
        let bytes: Int
        let rows: [CostRow]
        let missing: [String: [Int: Int]]
    }

    private static func selectCut(_ cuts: [String: CopyCut], in file: inout FileState) {
        let cut = cuts.values.max { $0.bytes < $1.bytes }
        file.spend.cuts = cuts.isEmpty ? nil : cuts
        file.spend.credited = cut?.rows
        file.spend.creditedMissing = cut?.missing
    }

    private static func sharedBytes(_ file: FileState, url: URL, peer: FileState, other: URL) -> Int? {
        let limit = min(file.parsed, peer.parsed)
        if limit == 0 || (file.prefixSHA256 != nil && file.prefixSHA256 == peer.prefixSHA256) { return limit }
        // 比较与核验在同一次读取里完成：两边各自已解析区间的摘要都与自己的快照一致才有结果，否则回退重试。
        return JSONLReader.sharedPrefix(url, parsed: file.parsed, digest: file.prefixSHA256,
                                        other, parsed: peer.parsed, digest: peer.prefixSHA256)
    }

    static func reconcileCopies(_ result: inout ScanResult, original: [String: FileState],
                                roots: [Root], index: OrcaAccountIndex) {
        let files = result.cache.files
        guard result.dirty || files.values.contains(where: { $0.spend.retryCopies == true }) else { return }
        let paths = files.keys.filter { $0.hasSuffix(".jsonl") }
        let sources = Dictionary(roots.map { ($0.logical, $0) }, uniquingKeysWith: { first, _ in first })
        let groups = Dictionary(grouping: paths) { path in
            let provider = files[path]?.sourceRoot.flatMap { sources[$0]?.provider.rawValue } ?? ""
            return provider + ":" + (path.split(separator: "/").last ?? "")
        }
        func sorted(_ group: [String], in table: [String: FileState]) -> [String] {
            group.sorted { a, b in
                let known = table[a]?.spend.signature != nil
                return known == (table[b]?.spend.signature != nil) ? a < b : known
            }
        }
        for group in groups.values {
            guard group.count > 1 || files[group[0]]?.spend.cuts != nil || files[group[0]]?.spend.retryCopies == true else { continue }
            let ordered = sorted(group, in: files)
            var changes = [String: FileState]()
            var failed = false
            members: for (i, path) in ordered.enumerated() {
                guard var file = files[path], let source = file.sourceRoot, let root = sources[source] else { continue }
                let url = URL(fileURLWithPath: path)
                var cuts = [String: CopyCut]()
                for other in ordered.prefix(i) {
                    guard let peer = files[other], peer.sourceRoot != source else { continue }
                    let key = peer.prefixSHA256?.base64EncodedString() ?? other
                    if cuts[key] != nil { continue }
                    if peer.prefixSHA256 != nil, file == original[path], file.spend.retryCopies != true, let cut = file.spend.cuts?[key] {
                        cuts[key] = cut
                        continue
                    }
                    guard let n = sharedBytes(file, url: url, peer: peer, other: URL(fileURLWithPath: other)) else {
                        failed = true; break members
                    }
                    if n == 0 { continue }
                    if n == file.parsed { cuts[key] = CopyCut(bytes: n, rows: [], missing: [:]) }
                    else if let tail = copyTail(file, url: url, after: n, root: root, index: index) {
                        cuts[key] = CopyCut(bytes: n, rows: tail.rows, missing: tail.spend.missing)
                    } else { failed = true; break members }
                }
                file.spend.retryCopies = nil
                selectCut(cuts, in: &file)
                if file != files[path] { changes[path] = file }
            }
            if failed {
                // 旧边界不能与正在增长的新文件混用。回退到还在统计的成员的旧快照，
                // 只扣除仍有对应副本的部分。显式标记重试，原样重挂也会核对。
                var peers = Set<String>()
                for path in sorted(group, in: original) {
                    if let source = files[path]?.sourceRoot { result.incompleteRoots.insert(source) }
                    guard var prior = original[path] else { result.cache.files[path] = nil; continue }
                    let cuts = prior.spend.cuts?.filter { peers.contains($0.key) } ?? [:]
                    selectCut(cuts, in: &prior)
                    prior.spend.retryCopies = true
                    peers.insert(prior.prefixSHA256?.base64EncodedString() ?? path)
                    if files[path] != prior { result.cache.files[path] = prior; result.dirty = true }
                }
            } else if !changes.isEmpty {
                result.cache.files.merge(changes) { _, new in new }
                result.dirty = true
            }
        }
    }

    private static func copyTail(_ file: FileState, url: URL, after shared: Int, root: Root,
                                 index: OrcaAccountIndex) -> FileState? {
        let mapping = SpendMapping(index: index, root: root, path: url.path)
        guard mapping.available || file.spend.signature == nil else { return nil }
        var state = FileState(size: 0, mtime: 0, parsed: 0, rows: [])
        var unknown = Set<String>()
        let fingerprint = JSONLReader.Fingerprint()
        func read(_ end: Int) -> Bool {
            parse(url: url, provider: root.provider, through: end, into: &state, mapping: mapping,
                  fingerprint: fingerprint, unpriced: &unknown,
                  price: { Pricing.builtInTable[$0] ?? file.pricedWith?[$0] }, onDiagnostic: { _ in })
        }
        guard read(shared), state.parsed == shared else { return nil }
        // 留下 Claude 消息去重窗口和 Codex 的模型上下文，不重复计价。
        state.rows = []
        state.spend.missing = [:]
        guard read(file.parsed), fingerprint.digest == file.prefixSHA256 else { return nil }
        return state
    }
}

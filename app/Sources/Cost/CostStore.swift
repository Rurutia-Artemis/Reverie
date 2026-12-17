import Foundation
import Combine
import Darwin

/// 扫 ~/.claude/projects 与 ~/.codex/sessions、archived_sessions 下的会话记录，再加 Antigravity 的会话库（~/.gemini/antigravity-cli/conversations/*.db），按天、按模型汇总成美元。
/// 记录很大（一个月几个 GB），所以按文件做增量：缓存每个文件解析到的字节位置和汇总行，
/// 下次只读新追加的部分；缓存存在 ~/Library/Application Support/Reverie/cost-cache.json。
/// 只看最近 35 天改过的文件（够覆盖「本月」）。
final class CostStore: ObservableObject {
    @Published private(set) var summary: CostSummary?
    @Published private(set) var accounts: [CostProvider: [SpendAccount]] = [:]
    private var selection: [String: String] = [:]
    private var folders: [SpendFolder] = []

    func setSpendAccounts(_ value: [String: String], now: Date = Date()) {
        guard value != selection else { return }
        selection = value
        publish(now: now)
    }

    func setSpendFolders(_ value: [SpendFolder]) {
        guard folders != value else { return }
        folders = value
        scanGeneration &+= 1
        if inFlight { pendingForceRescan = true }
        else if cacheLoaded { rescan() }
    }

    private var alternateSummary: CostSummary?
    func summary(for period: CostPeriod) -> CostSummary? {
        guard let summary else { return nil }
        if summary.period == period { return summary }
        if let alternateSummary { return alternateSummary }
        let alternate = CostSummary.build(rows: Self.accountRows(cache, selection: selection), period: period, now: Date())
        alternateSummary = alternate
        return alternate
    }
    @Published private(set) var totals: CostTotals?
    @Published private(set) var scanning = false
    /// 后台扫描是否正在跑（含已有汇总时的增量扫描；scanning 只在没有汇总时为真）。
    var scanInFlight: Bool { inFlight }
    @Published private(set) var updatedAt: Date?
    private(set) var incompleteRoots: Set<String> = []
    private var hasScanned = false

    private(set) var period: CostPeriod = .week
    private var cache = Cache()
    private var timer: Timer?
    private var inFlight = false
    private var pendingRescan = false
    private var pendingForceRescan = false
    private var scanGeneration = 0
    private var lastScan: Date?
    private var loggedUnpriced: Set<String> = []
    private var catalogFetchedAt: Date?
    private var catalogAttemptAt: Date?
    private var catalogInFlight = false
    private var catalogProbedAt: [String: Date] = [:]
    private let queue = DispatchQueue(label: "reverie.cost", qos: .background, autoreleaseFrequency: .workItem)   // 后台优先级不和界面抢；每次扫描结束就还内存

    struct FileState: Codable, Equatable {
        var size: Int
        var mtime: Double
        var parsed: Int              // 已解析到的字节位置（只到最后一个换行）；Antigravity 是已处理的最大 idx + 1
        var rows: [CostRow]
        var seen: [String] = []      // Claude：最近的消息 key；Antigravity：request_id，跨块去重
        var seenTrimmed: Bool? = nil // 旧版 v3 没有此字段；冷文件恢复追加时先从历史补齐去重范围
        var inode: UInt64? = nil
        var prefixHash: UInt64? = nil   // 旧版 FNV，首次续写校验后迁移
        var prefixSHA256: Data? = nil
        var sourceRoot: String? = nil
        var model: String? = nil     // Codex：最近一次 turn_context 的模型
        var unpriced: [String] = []
        // 来源暂不可读时仍保留旧金额；保存实际用过的价，目录更新后下次能继续重算这份文件。
        var pricedWith: [String: Price]? = nil
        var usesModifiedDate: Bool? = nil
        var sqliteDateVersion: Int? = nil
        var spend = SpendState()

        mutating func trimSeen(before cutoff: Double) -> Bool {
            guard mtime < cutoff, seen.count > 8 else { return false }
            seen = Array(seen.suffix(8))
            seenTrimmed = true
            return true
        }
    }
    struct Cache: Codable {
        var version = 3
        var pricing = Pricing.version
        var timeZone: String? = CostParse.timeZone.identifier
        var files: [String: FileState] = [:]
        var dynamicPrices: [String: Price] = [:]
    }

    /// 会话记录目录。正式 App 永远扫用户主目录；只有测速脚本把冻结快照的目录作为参数传进来。
    static func roots(home: String) -> [(CostProvider, String)] { [
        (.claude, home + "/.claude/projects"),
        (.codex, home + "/.codex/sessions"),
        (.codex, home + "/.codex/archived_sessions"),   // 归档后的会话挪到这里，不扫会漏掉
    ] }
    static let cachePath = NSHomeDirectory() + "/Library/Application Support/Reverie/cost-cache.json"
    static let lookbackDays = 35

    func start(period: CostPeriod) {
        self.period = period
        queue.async { [weak self] in
            guard let self else { return }
            let catalog = PricingCatalog.load()
            let loaded = Self.loadCache()
            DispatchQueue.main.async {
                guard self.timer != nil else { return }
                // 本地目录丢失时，消费缓存仍知道上次用的是哪些官方价格。
                Pricing.setDynamicTable(catalog?.prices ?? loaded.dynamicPrices)
                self.catalogFetchedAt = catalog?.fetchedAt
                self.cache = loaded
                self.cacheLoaded = true
                self.publish()
                self.rescan()
                self.syncCatalogIfNeeded()
            }
        }
        timer = Timer.scheduledTimer(withTimeInterval: 600, repeats: true) { [weak self] _ in
            self?.rescan()
            self?.syncCatalogIfNeeded()
        }
        // 跨本地零点（含每月一日）立即用已有缓存重算「今天 / 本月」；系统时区变化时标为统计中并按新时区重建。
        publishedDay = CostParse.dayKey(Date())
        publishedTimeZone = CostParse.timeZone.identifier
        dayTimer = Timer.scheduledTimer(withTimeInterval: 30, repeats: true) { [weak self] _ in
            self?.refreshForClockTick()
        }
    }

    func stop() { timer?.invalidate(); timer = nil; dayTimer?.invalidate(); dayTimer = nil }

    private var dayTimer: Timer?
    private var cacheLoaded = false
    private var publishedDay = 0
    private var publishedTimeZone = CostParse.timeZone.identifier

    /// 系统时区变更：递增代次丢弃在途旧结果，复位扫描完成标记并显示「正在统计」（不发布假 $0），强制按新时区从空缓存重扫。
    func handleTimeZoneChange(to tz: String, now: Date = Date()) {
        guard tz != publishedTimeZone else { return }
        publishedTimeZone = tz
        publishedDay = CostParse.dayKey(now)
        scanGeneration &+= 1
        var fresh = Cache()
        fresh.timeZone = tz
        cache = fresh
        hasScanned = false
        summary = nil
        alternateSummary = nil
        totals = nil
        accounts = [:]
        scanning = true
        if inFlight {
            pendingForceRescan = true
        } else if cacheLoaded {
            rescan()
        }
    }

    /// 供跨日定时器与单元测试复用：跨日或时区变化时按当前状态决定是否发布。
    func refreshForClockTick(now: Date = Date()) {
        let tz = CostParse.timeZone.identifier
        if tz != publishedTimeZone {
            handleTimeZoneChange(to: tz, now: now)
            return
        }
        if CostParse.dayKey(now) != publishedDay { publish(now: now) }
    }

    /// 供测试或测试夹具核验时区切换与在途扫描代次丢弃行为。
    func applyScanResult(_ result: ScanResult, generation: Int, expectedTimeZone: String, now: Date = Date()) -> Bool {
        let valid = generation == scanGeneration && CostParse.timeZone.identifier == expectedTimeZone
        inFlight = false
        guard valid else {
            scanning = summary == nil
            if CostParse.timeZone.identifier != publishedTimeZone {
                handleTimeZoneChange(to: CostParse.timeZone.identifier)
            } else if pendingForceRescan {
                pendingForceRescan = false
                if cacheLoaded { rescan() }
            }
            return false
        }
        cache = result.cache
        scanning = false
        hasScanned = true
        if result.incompleteRoots.isEmpty { updatedAt = now }
        let newlyUnavailable = result.incompleteRoots.subtracting(incompleteRoots)
        incompleteRoots = result.incompleteRoots
        let newUnpriced = result.unpriced.subtracting(loggedUnpriced)
        if !newUnpriced.isEmpty || !newlyUnavailable.isEmpty {
            queue.async {
                for model in newUnpriced { Self.log("no price for model \(model); skipped") }
                for root in newlyUnavailable {
                    Self.log("cost scan incomplete: \(URL(fileURLWithPath: root).lastPathComponent); kept existing totals")
                }
            }
        }
        loggedUnpriced.formUnion(result.unpriced)
        if result.dirty || summary == nil || publishedDay != CostParse.dayKey(now) || !newUnpriced.isEmpty {
            publish(now: now)
        }
        if pendingForceRescan {
            pendingForceRescan = false
            rescan()
        } else if pendingRescan {
            pendingRescan = false
            if Self.needsBackfill(result.cache, using: Pricing.dynamicSnapshot()) { rescan() }
        }
        syncCatalogIfNeeded(unpriced: result.unpriced)
        return true
    }

    func setPeriod(_ p: CostPeriod) {
        guard p != period else { return }
        period = p
        publish()
    }

    /// 翻到消费页时离上次扫描超过 2 分钟就再扫一次。
    func rescanIfOld() {
        if let t = lastScan, Date().timeIntervalSince(t) < 120 { return }
        rescan()
    }

    func rescan() {
        // 缓存还没读进来时不扫：拿空缓存扫等于把一个多月的记录全部重算（本机约 12 分钟）。读完缓存会自己扫一次。
        guard cacheLoaded, !inFlight else { return }
        inFlight = true
        scanning = summary == nil
        lastScan = Date()
        let snapshot = cache, folders = self.folders
        let prices = Pricing.dynamicSnapshot()
        let generation = scanGeneration
        let expectedTZ = publishedTimeZone
        queue.async { [weak self] in
            let result = Self.scan(from: snapshot, folders: folders, dynamicPrices: prices)
            DispatchQueue.main.async {
                guard let self else { return }
                let applied = self.applyScanResult(result, generation: generation, expectedTimeZone: expectedTZ)
                if applied && result.dirty {
                    let toSave = result.cache
                    self.queue.async { Self.saveCache(toSave) }
                }
            }
        }
    }

    private func syncCatalogIfNeeded(unpriced: Set<String> = []) {
        guard timer != nil else { return }
        let now = Date()
        catalogProbedAt = catalogProbedAt.filter { now.timeIntervalSince($0.value) < 900 }
        let candidates = unpriced.filter {
            !$0.isEmpty && !$0.hasPrefix("chatgpt-web/") && !$0.hasPrefix("<")
                && catalogProbedAt[$0] == nil && Pricing.price(for: $0) == nil
        }
        let stale = catalogFetchedAt.map { now.timeIntervalSince($0) >= 6 * 3600 } ?? true
        let retryDue = catalogAttemptAt.map { now.timeIntervalSince($0) >= 600 } ?? true
        guard !candidates.isEmpty || (stale && retryDue) else { return }
        for model in candidates { catalogProbedAt[model] = now }
        guard !catalogInFlight else { return }
        catalogInFlight = true
        catalogAttemptAt = now
        PricingCatalog.fetch { [weak self] catalog in
            DispatchQueue.main.async { [weak self] in
                guard let self else { return }
                self.catalogInFlight = false
                guard self.timer != nil, let catalog else { return }
                self.catalogFetchedAt = catalog.fetchedAt
                self.queue.async {
                    do { try catalog.save() }
                    catch { Self.log("could not save the models.dev price catalog") }
                }
                let previous = Pricing.dynamicSnapshot()
                Pricing.setDynamicTable(catalog.prices)
                guard previous != catalog.prices else { return }
                if self.inFlight { self.pendingRescan = true }
                else if Self.needsBackfill(self.cache, using: catalog.prices) { self.rescan() }
            }
        }
    }

    private func publish(now: Date = Date()) {
        publishedDay = CostParse.dayKey(now)
        guard !cache.files.isEmpty || summary != nil || (hasScanned && incompleteRoots.isEmpty) else { return }
        let publication = Self.publication(cache, period: period, now: now, selection: selection)
        accounts = Self.breakdown(cache, days: publication.summary.days)
        alternateSummary = nil
        summary = publication.summary
        totals = publication.totals
    }

    static func publication(_ cache: Cache, period: CostPeriod, now: Date, selection: [String: String] = [:]) -> (summary: CostSummary, totals: CostTotals) {
        let rows = accountRows(cache, selection: selection)
        return (CostSummary.build(rows: rows, period: period, now: now), CostTotals.build(rows: rows, now: now))
    }

    // MARK: 扫描（后台队列）

    /// 基准用（scripts/cost-bench.sh）：空缓存全量扫一遍，返回所有汇总行。不读不写缓存文件。
    /// 基准用：空缓存一次扫完。按文件路径排好再摊开，金额相加的顺序每次一样。
    static func fullScanRows(home: String, readBirthDate: (URL) throws -> Date? = AntigravityReader.birthDate(of:)) -> [CostRow] {
        rows(of: scan(from: Cache(), home: home, readBirthDate: readBirthDate).cache)
    }
    /// 基准用：先扫一次，`between` 里把记录补全，再在第一次的缓存上增量扫一次。返回两次的结果：第二次应与一次扫完相同、且和第一次不同。
    static func twoStepScanRows(home: String, between: () -> Void) -> (first: [CostRow], final: [CostRow]) {
        let first = scan(from: Cache(), home: home).cache
        between()
        return (rows(of: first), rows(of: scan(from: first, home: home).cache))
    }
    private static func rows(of cache: Cache) -> [CostRow] { accountRows(cache, selection: [:]) }

    struct ScanResult {
        var cache: Cache
        var unpriced: Set<String> = []
        var dirty: Bool
        var incompleteRoots: Set<String> = []
    }

    private struct PendingRootScan {
        let index: Int
        let directory: URL
        let complete: Bool
        let changes: [String: FileState]
        let observed: Set<String>
    }

    private struct FileStamp: Equatable {
        let size: Int
        let modified: Double
        let inode: UInt64

        init?(_ url: URL) {
            var info = stat()
            guard fstatat(AT_FDCWD, url.path, &info, 0) == 0,
                  info.st_mode & S_IFMT == S_IFREG else { return nil }
            size = Int(info.st_size)
            modified = Double(info.st_mtimespec.tv_sec) + Double(info.st_mtimespec.tv_nsec) / 1e9
            inode = UInt64(info.st_ino)
        }
    }

    private struct ScanPricing {
        let current: [String: Price]
        let previous: [String: Price]

        func price(_ model: String) -> Price? { Pricing.builtInTable[model] ?? current[model] }

        func needsBackfill(_ file: FileState) -> Bool {
            if file.unpriced.contains(where: { price($0) != nil }) { return true }
            let used = file.pricedWith ?? previous
            return file.rows.contains { Pricing.builtInTable[$0.model] == nil && used[$0.model] != current[$0.model] }
        }

        func finish(_ file: inout FileState, unpriced: Set<String>) {
            file.unpriced = unpriced.sorted()
            var used: [String: Price] = [:]
            for row in file.rows where Pricing.builtInTable[row.model] == nil {
                used[row.model] = current[row.model]
            }
            file.pricedWith = used.isEmpty ? nil : used
        }
    }

    private static func needsBackfill(_ cache: Cache, using dynamicPrices: [String: Price]) -> Bool {
        let pricing = ScanPricing(current: dynamicPrices, previous: cache.dynamicPrices)
        return cache.files.values.contains(where: pricing.needsBackfill)
    }

    static func scan(from old: Cache, home: String = NSHomeDirectory(), now: Date = Date(),
                     folders: [SpendFolder] = [], dynamicPrices: [String: Price] = Pricing.dynamicSnapshot(),
                     readBirthDate: (URL) throws -> Date? = AntigravityReader.birthDate(of:),
                     beforeJSONLCommit: (URL) -> Void = { _ in },
                     onDiagnostic: (String) -> Void = CostStore.log) -> ScanResult {
        let currentTZ = CostParse.timeZone.identifier
        let reset = !cacheCompatible(old, currentTimeZone: currentTZ)
        var initialCache = reset ? Cache() : old
        initialCache.timeZone = currentTZ
        var result = ScanResult(cache: initialCache, dirty: reset)
        let original = result.cache.files
        let pricing = ScanPricing(current: dynamicPrices, previous: result.cache.dynamicPrices)
        let cutoff = now.addingTimeInterval(-Double(lookbackDays) * 86_400).timeIntervalSince1970
        let coldBefore = now.timeIntervalSince1970 - 86_400
        var roots = roots(home: home).map { Root(provider: $0.0, logical: $0.1) }
        roots.append(Root(provider: .antigravity, logical: AntigravityReader.root(home: home)))
        let orca = OrcaRoots(home: home)
        orca.add(to: &roots)
        var included = [SpendFolder]()
        for folder in folders where !folder.overlapsDefaults(home: home) && !included.contains(where: folder.overlaps) {
            let id = folder.id
            roots += folder.roots.map { Root(provider: folder.provider, logical: $0, folderID: id) }
            included.append(folder)
        }
        let accounts = OrcaAccountIndex(home: home)
        var pendingScans: [PendingRootScan] = []

        // 先读完所有来源，活动和归档目录共同决定哪些旧路径仍须保留。
        for index in roots.indices {
            let root = roots[index]
            let logical = URL(fileURLWithPath: root.logical, isDirectory: true)
            let initial = Directory.check(logical)
            guard case .present(let directory, _, _) = initial else {
                if initial == .unavailable { result.incompleteRoots.insert(root.logical) }
                continue
            }
            if orca.owns(root.logical), !orca.accepts(directory, logical: root.logical) {
                result.incompleteRoots.insert(root.logical)
                continue
            }
            roots[index].resolved = directory.path
            var complete = true
            let sqlite = root.provider == .antigravity
            let options: FileManager.DirectoryEnumerationOptions = sqlite
                ? [.skipsHiddenFiles, .skipsSubdirectoryDescendants] : [.skipsHiddenFiles]
            guard let entries = FileManager.default.enumerator(at: directory, includingPropertiesForKeys: nil,
                                                                options: options, errorHandler: { _, _ in
                complete = false
                return true
            }) else {
                result.incompleteRoots.insert(root.logical)
                continue
            }
            var changes: [String: FileState] = [:]
            var observed: Set<String> = []
            var more = true
            while more {
                autoreleasepool {
                    guard let url = entries.nextObject() as? URL else { more = false; return }
                    guard url.pathExtension == (sqlite ? "db" : "jsonl") else { return }
                    if root.folderID != nil || orca.owns(root.logical) {
                        var entry = stat()
                        guard lstat(url.path, &entry) == 0 else { complete = false; return }
                        if entry.st_mode & S_IFMT == S_IFLNK { return }
                    }
                    let path = url.path
                    let jsonStamp = sqlite ? nil : FileStamp(url)
                    let stamp = sqlite
                        ? AntigravityReader.stamp(of: url).map { (size: $0.size, modified: $0.mtime.timeIntervalSince1970, inode: $0.inode) }
                        : jsonStamp.map { (size: $0.size, modified: $0.modified, inode: $0.inode) }
                    guard let stamp else {
                        complete = false
                        return
                    }
                    guard stamp.modified >= cutoff else { return }
                    observed.insert(path)
                    let previous = original[path]
                    // 先判计价变化，再允许两个扫描入口按文件属性直接复用旧结果。
                    let needsCounts = !sqlite && previous?.unpriced.isEmpty == false && previous?.spend.missing.isEmpty == true
                    let reprice = needsCounts || (previous.map(pricing.needsBackfill) ?? false)
                    let info = SpendMapping(index: accounts, root: root, path: path)
                    let remap = info.available && previous?.spend.signature != info.signature
                    let next: FileState?
                    if let jsonStamp {
                        // 已按轮次拆过的日志在索引离线时不能用空映射重放，保留至下轮。
                        if !info.available, let prior = previous, prior.spend.signature != nil,
                           reprice || prior.size != stamp.size || prior.mtime != stamp.modified || prior.inode != stamp.inode {
                            complete = false
                            return
                        }
                        next = scanJSONL(url, provider: root.provider, previous: reprice || remap ? nil : previous, stamp: jsonStamp, mapping: info,
                                         pricing: pricing, beforeCommit: beforeJSONLCommit, onDiagnostic: onDiagnostic)
                    } else {
                        next = scanDatabase(url, previous: previous, size: stamp.size, modified: stamp.modified,
                                            inode: stamp.inode, reprice: reprice, pricing: pricing, readBirthDate: readBirthDate)
                    }
                    guard var next else { complete = false; return }
                    if sqlite && info.available && (remap || next.spend.ledger != previous?.spend.ledger) {
                        next.spend.ledger?.assign(info.resolve)
                    } else if sqlite && !info.available, previous?.inode == stamp.inode,
                              let ledger = previous?.spend.ledger, next.spend.ledger != ledger {
                        next.spend.ledger?.restoreAssignments(from: ledger)
                    }
                    if info.available { next.spend.signature = info.signature }
                    else if next.parsed != previous?.parsed { next.spend.signature = nil }
                    next.sourceRoot = root.logical
                    _ = next.trimSeen(before: coldBefore)
                    if next != previous { changes[path] = next }
                }
            }
            // 外盘在遍历中被拔掉或链接切换了目标时，不提交该轮读到的部分内容。
            guard Directory.check(logical) == initial else {
                result.incompleteRoots.insert(root.logical)
                continue
            }
            if !complete { result.incompleteRoots.insert(root.logical) }
            pendingScans.append(PendingRootScan(index: index, directory: directory, complete: complete,
                                               changes: changes, observed: observed))
        }

        // 只按实际读取失败判断归属，不能让处置顺序改变其他目录的结论。
        if !orca.complete {
            result.incompleteRoots.insert(orca.parent.path)
            pendingScans.removeAll { orca.owns(roots[$0.index].logical) }
            for state in original.values {
                if let source = state.sourceRoot, orca.owns(source) { result.incompleteRoots.insert(source) }
            }
        }
        let unavailable = result.incompleteRoots
        var live: Set<String> = []
        for pending in pendingScans {
            let root = roots[pending.index]
            let directoryPrefix = pending.directory.path + "/"
            if !unavailable.isEmpty, !pending.complete || pending.observed.contains(where: { original[$0] == nil }),
               original.contains(where: { path, state in
                   guard !path.hasPrefix(directoryPrefix) else { return false }
                   let candidates = possibleRoots(for: path, state: state, roots: roots)
                   return candidates.contains { $0.logical == root.logical }
                       && candidates.contains { unavailable.contains($0.logical) }
               }) {
                // 新路径可能是必须保留的旧路径搬过来的；等归属可确定再一起替换。
                result.incompleteRoots.insert(root.logical)
                continue
            }
            live.formUnion(pending.observed)
            if !pending.changes.isEmpty {
                result.cache.files.merge(pending.changes) { _, new in new }
                result.dirty = true
            }
        }
        for (path, state) in result.cache.files where !live.contains(path) {
            if belongsToUnavailableRoot(path, state: state, roots: roots, incomplete: result.incompleteRoots) { continue }
            result.cache.files[path] = nil     // 完整扫完后缺失或过期，才剔除旧记录。
            result.dirty = true
        }
        reconcileSpend(&result, previousPrices: pricing.previous)
        reconcileCopies(&result, original: original, roots: roots, index: accounts)
        var usedPrices: [String: Price] = [:]
        for file in result.cache.files.values {
            result.unpriced.formUnion(file.unpriced)
            let used = file.pricedWith ?? pricing.previous
            for row in file.rows where Pricing.builtInTable[row.model] == nil {
                guard let price = used[row.model] else { continue }
                // 有来源暂时不可读时，新旧价格可能并存；全局快照优先留已实际采用的新价。
                if usedPrices[row.model] == nil || price == dynamicPrices[row.model] {
                    usedPrices[row.model] = price
                }
            }
        }
        if usedPrices != result.cache.dynamicPrices {
            result.cache.dynamicPrices = usedPrices
            result.dirty = true
        }
        if result.cache.files.isEmpty, !result.incompleteRoots.isEmpty, reset || old.files.isEmpty {
            result.dirty = false              // 没有可信的首次结果，不能写空缓存冒充扫描完成。
        }
        return result
    }

    private static func belongsToUnavailableRoot(_ path: String, state: FileState, roots: [Root], incomplete: Set<String>) -> Bool {
        if let root = state.sourceRoot { return incomplete.contains(root) }
        return !incomplete.isEmpty && possibleRoots(for: path, state: state, roots: roots).contains { incomplete.contains($0.logical) }
    }

    private static func possibleRoots(for path: String, state: FileState, roots: [Root]) -> [Root] {
        if let source = state.sourceRoot { return roots.filter { $0.logical == source } }
        // 旧版缓存只有真实文件路径。挂载点未知时，保守保留可能属于无法读取来源的旧行。
        let matched = roots.filter { root in
            path.hasPrefix(root.logical + "/") || (root.resolved.map { path.hasPrefix($0 + "/") } ?? false)
        }
        if !matched.isEmpty { return matched }
        let provider = state.rows.first?.provider
        return roots.filter { root in
            provider.map { $0 == root.provider } ?? (path.hasSuffix(".db") == (root.provider == .antigravity))
        }
    }

    private static func scanJSONL(_ url: URL, provider: CostProvider, previous: FileState?, stamp: FileStamp, mapping: SpendMapping,
                                  pricing: ScanPricing, beforeCommit: (URL) -> Void, onDiagnostic: (String) -> Void) -> FileState? {
        var state = previous ?? FileState(size: 0, mtime: 0, parsed: 0, rows: [])
        let size = stamp.size, modified = stamp.modified
        let replaced = state.inode.map { $0 != stamp.inode } ?? false
        let changed = previous?.size != size || previous?.mtime != modified || replaced
        guard changed else {
            // 旧缓存可从本轮 stat 补文件编号，但未变化的文件不读内容。
            state.inode = stamp.inode
            return state
        }

        var fingerprint = JSONLReader.Fingerprint()
        let rewritten = replaced || (previous != nil && size <= state.size) || size < state.parsed
        if rewritten {
            state = FileState(size: 0, mtime: 0, parsed: 0, rows: [])
        } else if state.parsed > 0 {
            guard let prefix = JSONLReader.Fingerprint.prefix(url: url, through: state.parsed, legacy: state.prefixHash) else {
                return nil
            }
            if state.prefixSHA256.map({ $0 == prefix.hash.digest }) ?? prefix.matchesLegacy {
                fingerprint = prefix.hash
            } else {
                state = FileState(size: 0, mtime: 0, parsed: 0, rows: [])
            }
        }
        var unpriced = Set(state.unpriced)
        if size > state.parsed {
            guard parse(url: url, provider: provider, through: size, into: &state, mapping: mapping, fingerprint: fingerprint,
                        unpriced: &unpriced, price: pricing.price, onDiagnostic: onDiagnostic) else { return nil }
        }
        let digest = fingerprint.digest
        beforeCommit(url)
        guard let current = FileStamp(url) else { return nil }
        if current != stamp {
            // 活跃会话可能边读边写。只接受同一文件增长且完整行原文未变的快照。
            // 保留扫描开始时的长度和时间，让下一轮从最后一个完整换行补读。
            guard current.inode == stamp.inode, current.size > size,
                  let verified = JSONLReader.Fingerprint.prefix(url: url, through: state.parsed),
                  verified.hash.digest == digest, FileStamp(url) == current else { return nil }
        }
        state.size = size
        state.mtime = modified
        state.inode = stamp.inode
        state.prefixHash = nil
        state.prefixSHA256 = digest
        pricing.finish(&state, unpriced: unpriced)
        return state
    }

    /// 同一个数据库读事务成批读后，只在成功结束时提交该文件的新总额。
    private static func scanDatabase(_ url: URL, previous: FileState?, size: Int, modified: Double,
                                     inode: UInt64, reprice: Bool, pricing: ScanPricing,
                                     readBirthDate: (URL) throws -> Date?) -> FileState? {
        let dateVersion = 2
        let prior = previous?.inode.map { $0 != inode } == true ? nil : previous
        var state = prior ?? FileState(size: 0, mtime: 0, parsed: 0, rows: [])
        // 只迁移旧版 SQLite 日期逻辑的文件，不重扫 JSONL。
        let rebuildDates = prior.map { $0.sqliteDateVersion != dateVersion } ?? false
        let modifiedDate = Date(timeIntervalSince1970: modified)
        let changedDay = prior.map {
            $0.usesModifiedDate == true && CostParse.dayKey(Date(timeIntervalSince1970: $0.mtime)) != CostParse.dayKey(modifiedDate)
        } ?? false
        let rebuild = reprice || rebuildDates || changedDay || state.spend.ledger == nil
        guard rebuild || prior?.size != size || prior?.mtime != modified else {
            state.inode = inode
            return state
        }
        var unpriced = Set(state.unpriced)
        var usesModifiedDate = state.usesModifiedDate == true
        let after = state.parsed - 1
        let read = AntigravityReader.read(url: url, after: after, restoreSeen: state.seenTrimmed == true,
                                          fallback: modifiedDate, reprice: rebuild, readBirthDate: readBirthDate, prepare: { mode in
            switch mode {
            case .reset, .reprice:
                state = FileState(size: 0, mtime: 0, parsed: 0, rows: [])
                unpriced.removeAll()
                usesModifiedDate = false
            case .restore: state.seen = []; state.seenTrimmed = nil
            case .append: break
            }
        }, consume: { batch, historical in
            let events = CostParse.antigravity(records: batch, seen: &state.seen) {
                if !historical { usesModifiedDate = true }
            }
            if !historical {
                if state.spend.ledger == nil { state.spend.ledger = AgyLedger() }
                state.spend.ledger?.append(events)
                merge(CostParse.rows(events, unpriced: &unpriced, price: pricing.price), into: &state.rows)
            }
        })
        guard let read else { return nil }
        if state.spend.ledger == nil { state.spend.ledger = AgyLedger() }
        if let last = read.lastRead { state.parsed = last + 1 }
        state.size = size
        state.mtime = modified
        state.inode = inode
        state.usesModifiedDate = usesModifiedDate ? true : nil
        state.sqliteDateVersion = dateVersion
        pricing.finish(&state, unpriced: unpriced)
        return state
    }

    static func parse(url: URL, provider: CostProvider, through size: Int, into state: inout FileState, mapping: SpendMapping,
                              fingerprint: JSONLReader.Fingerprint, unpriced: inout Set<String>, price: (String) -> Price?, onDiagnostic: (String) -> Void) -> Bool {
        var rejectedOffset: Int?
        func unprojectable(_ offset: Int) { rejectedOffset = rejectedOffset ?? offset }
        defer {
            if let offset = rejectedOffset {
                onDiagnostic("cost JSONL record at byte \(offset) could not be projected; keeping the previous file totals")
            }
        }
        if state.seenTrimmed == true {
            // 只恢复原来的去重名单：算过的行不再进计价和汇总。
            var seen: [String] = []
            let restored = JSONLReader.read(url: url, from: 0, upTo: state.parsed, onOversize: unprojectable) { lines in
                _ = CostParse.claude(lines: lines, seen: &seen)
            }
            guard rejectedOffset == nil, restored == state.parsed else { return false }
            state.seen = seen
            state.seenTrimmed = nil
        }
        let end = JSONLReader.read(url: url, from: state.parsed, upTo: size, fingerprint: fingerprint, onOversize: unprojectable) { lines in
            let events: [CostEvent]
            switch provider {
            case .claude: events = CostParse.claude(lines: lines, seen: &state.seen)
            case .codex: events = CostParse.codex(lines: lines, model: &state.model)
            case .antigravity: events = []   // 走 scanAntigravity，不读 jsonl
            }
            let groups = Dictionary(grouping: events) { mapping.resolve($0.date) }
            for (id, group) in groups {
                var rows = CostParse.rows(group, unpriced: &unpriced, price: price)
                for i in rows.indices { rows[i].accountID = id }
                merge(rows, into: &state.rows)
                if !unpriced.isEmpty {
                    for e in group where unpriced.contains(e.model) {
                        state.spend.missing[id ?? "unknown", default: [:]][CostParse.dayKey(e.date), default: 0] += 1
                    }
                }
            }
        }
        guard rejectedOffset == nil, let end else { return false }
        state.parsed = end
        return true
    }

    private static func merge(_ rows: [CostRow], into target: inout [CostRow]) {
        for r in rows {
            if let i = target.firstIndex(where: { $0.day == r.day && $0.provider == r.provider && $0.model == r.model && $0.accountID == r.accountID }) {
                target[i].input += r.input; target[i].cacheWrite += r.cacheWrite; target[i].cacheRead += r.cacheRead
                target[i].output += r.output; target[i].usd += r.usd; target[i].requests += r.requests
            } else {
                target.append(r)
            }
        }
    }

    // MARK: 缓存文件

    static func cacheCompatible(_ c: Cache, currentTimeZone: String = CostParse.timeZone.identifier) -> Bool {
        // 旧版缓存未记录时区，按当时固定使用的 Asia/Tokyo 解释：东京用户升级免全量重扫，其他时区自动重建。
        let cachedTZ = c.timeZone ?? "Asia/Tokyo"
        return c.pricing == Pricing.version && c.version == Cache().version && cachedTZ == currentTimeZone
    }

    private static func loadCache() -> Cache {
        guard let data = FileManager.default.contents(atPath: cachePath),
              let c = try? JSONDecoder().decode(Cache.self, from: data) else { return Cache() }
        // 价格表、缓存格式或时区换过的旧缓存一律不用：先显示「正在统计」，不拿旧口径算出的数先顶上。
        return cacheCompatible(c) ? c : Cache()
    }

    private static func saveCache(_ c: Cache) {
        let dir = (cachePath as NSString).deletingLastPathComponent
        try? FileManager.default.createDirectory(atPath: dir, withIntermediateDirectories: true)
        if let data = try? JSONEncoder().encode(c) { try? data.write(to: URL(fileURLWithPath: cachePath), options: .atomic) }
    }

    private static func log(_ e: String) {
        try? ReverieLog.append(e, to: ReverieLog.file("cost"))
    }
}

extension CostStore.FileState {
    init(from decoder: Decoder) throws {
        let values = try decoder.container(keyedBy: CodingKeys.self)
        self.init(size: try values.decode(Int.self, forKey: .size),
                  mtime: try values.decode(Double.self, forKey: .mtime),
                  parsed: try values.decode(Int.self, forKey: .parsed),
                  rows: try values.decode([CostRow].self, forKey: .rows),
                  seen: try values.decodeIfPresent([String].self, forKey: .seen) ?? [],
                  seenTrimmed: try values.decodeIfPresent(Bool.self, forKey: .seenTrimmed),
                  inode: try values.decodeIfPresent(UInt64.self, forKey: .inode),
                  prefixHash: try values.decodeIfPresent(UInt64.self, forKey: .prefixHash),
                  prefixSHA256: try values.decodeIfPresent(Data.self, forKey: .prefixSHA256),
                  sourceRoot: try values.decodeIfPresent(String.self, forKey: .sourceRoot),
                  model: try values.decodeIfPresent(String.self, forKey: .model),
                  unpriced: try values.decodeIfPresent([String].self, forKey: .unpriced) ?? [],
                  pricedWith: try values.decodeIfPresent([String: Price].self, forKey: .pricedWith),
                  usesModifiedDate: try values.decodeIfPresent(Bool.self, forKey: .usesModifiedDate),
                  sqliteDateVersion: try values.decodeIfPresent(Int.self, forKey: .sqliteDateVersion),
                  spend: try values.decodeIfPresent(CostStore.SpendState.self, forKey: .spend) ?? .init())
    }
}

extension CostStore.Cache {
    init(from decoder: Decoder) throws {
        let values = try decoder.container(keyedBy: CodingKeys.self)
        self.init(version: try values.decode(Int.self, forKey: .version),
                  pricing: try values.decode(String.self, forKey: .pricing),
                  timeZone: try values.decodeIfPresent(String.self, forKey: .timeZone),
                  files: try values.decode([String: CostStore.FileState].self, forKey: .files),
                  dynamicPrices: try values.decodeIfPresent([String: Price].self, forKey: .dynamicPrices) ?? [:])
    }
}


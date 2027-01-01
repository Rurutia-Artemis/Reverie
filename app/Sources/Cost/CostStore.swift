import Foundation
import Combine
import Darwin

/// 扫 ~/.claude/projects 与 ~/.codex/sessions、archived_sessions 下的会话记录，再加 Antigravity 的会话库（~/.gemini/antigravity-cli/conversations/*.db），按天、按模型汇总成美元。
/// 记录很大（一个月几个 GB），所以按文件做增量：缓存每个文件解析到的字节位置和汇总行，
/// 下次只读新追加的部分；缓存存在 ~/Library/Application Support/Reverie/cost-cache.json。
/// 只看最近 35 天改过的文件（够覆盖「本月」）。
///
/// 界面、设置页和手机只能经 `result(at:)` 拿到金额，而它只给整轮数完的结果；没有就是「正在统计」。
/// 各处不再自己判断数没数完。
final class CostStore: ObservableObject {
    /// 最近一次数完的结果。平时后台重扫不动它，数完才整份换掉；文件夹、时区、日期变了就清空。
    @Published private var result: SpendResult?
    /// 后台扫描是否正在跑。只用来停用「重新扫描」按钮和记日志，不表示金额没数完。
    @Published private(set) var scanInFlight = false
    /// 上一轮没读到的目录。
    private(set) var incompleteRoots: Set<String> = []

    /// 这一刻能显示的结果；nil 就是「正在统计」。跨零点或换时区后、重新数完前一律是 nil，不把昨天的数标成今天。
    func result(at now: Date) -> SpendResult? {
        guard let result, result.timeZone == CostParse.timeZone.identifier, result.totals.current(at: now) != nil else { return nil }
        return result
    }

    /// 只有测试传，两样一起换掉：后台扫描（参数是这一轮的代次）和写日志。这样既不读本机记录，也不写真实的 cost.log。
    struct StandIn {
        let launch: (Int) -> Void
        let log: (String) -> Void
    }
    private let standIn: StandIn?
    init(standIn: StandIn? = nil) { self.standIn = standIn }

    private var selection: [String: String] = [:]
    private var folders: [SpendFolder] = []
    /// `result` 出自哪一轮扫描；换账号只拿它重算，不碰正在更新的 `cache`。
    private var finished: FinishedScan?

    private struct FinishedScan {
        let cache: Cache
        let unread: Set<CostProvider>
        let at: Date
    }

    /// 换账号：数完的那轮记着全部账号，直接重算；还没数完就接着「正在统计」。
    func setSpendAccounts(_ value: [String: String]) {
        guard value != selection else { return }
        selection = value
        publish()
    }

    func setSpendFolders(_ value: [SpendFolder]) {
        guard folders != value else { return }
        folders = value
        invalidate()
    }

    private func publish() {
        result = finished.map { SpendResult(cache: $0.cache, unread: $0.unread, selection: selection, at: $0.at) }
    }

    /// 手上的结果不再算数：回到「正在统计」，叫停旧的一轮，按现在的文件夹、时区和日期重新数。
    private func invalidate() {
        generation.bump()
        finished = nil
        publish()
        scanInFlight = false
        rescan()
    }

    /// 哪个线程都能加、都能读的计数。
    final class Counter: @unchecked Sendable {
        private let lock = NSLock()
        private var current = 0
        var value: Int { lock.withLock { current } }
        func bump() { lock.withLock { current += 1 } }
    }
    /// 每作废一次加一。扫描在后台线程核对它，过期的一轮读完手上的文件就停。
    private let generation = Counter()
    private var cache = Cache()
    private var cacheLoaded = false
    private var publishedTimeZone = CostParse.timeZone.identifier
    private var timer: Timer?
    private var dayTimer: Timer?
    private var pendingRescan = false
    private var lastScan: Date?
    private var loggedUnpriced: Set<String> = []
    private var catalogFetchedAt: Date?
    private var catalogAttemptAt: Date?
    private var catalogInFlight = false
    private var catalogProbedAt: [String: Date] = [:]
    /// 屏上还没有金额时全速数；有了就用后台档慢慢来，不和前台抢处理器和磁盘。
    static let firstCountQoS = DispatchQoS.userInitiated
    /// 队列本身不定优先级，由每次扫描自己定（见 `rescan`）；每次扫描结束就还内存。
    private let queue = DispatchQueue(label: "reverie.cost", autoreleaseFrequency: .workItem)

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
        // 4：12-17 版本的共同前缀去重状态（cuts/retryCopies）有漏洞，升级时全量重扫重建。
        var version = 4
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
    private static let progressURL = URL(fileURLWithPath: cachePath).deletingLastPathComponent().appendingPathComponent("cost-progress.json")
    static let lookbackDays = 35

    func start() {
        queue.async { [weak self] in
            guard let self else { return }
            let catalog = PricingCatalog.load()
            let loaded = Self.loadCache()
            DispatchQueue.main.async {
                guard self.timer != nil else { return }
                // 本地目录丢失时，消费缓存仍知道上次用的是哪些官方价格。
                Pricing.setDynamicTable(catalog?.prices ?? loaded.dynamicPrices)
                self.catalogFetchedAt = catalog?.fetchedAt
                self.restoreCache(loaded)
                self.rescan()
                self.syncCatalogIfNeeded()
            }
        }
        timer = Timer.scheduledTimer(withTimeInterval: 600, repeats: true) { [weak self] _ in
            self?.rescan()
            self?.syncCatalogIfNeeded()
        }
        dayTimer = Timer.scheduledTimer(withTimeInterval: 30, repeats: true) { [weak self] _ in
            self?.refreshForClockTick()
        }
    }

    func stop() {
        timer?.invalidate(); timer = nil
        dayTimer?.invalidate(); dayTimer = nil
        generation.bump()
    }

    /// 磁盘上的缓存只用来少读文件：它可能是几天前的，等这次启动真的数完一轮才有结果。
    func restoreCache(_ loaded: Cache) {
        cache = loaded
        cacheLoaded = true
    }

    /// 系统换了时区：旧缓存按旧时区归日，作废后从空缓存重数。
    func handleTimeZoneChange(to tz: String) {
        guard tz != publishedTimeZone else { return }
        publishedTimeZone = tz
        cache = Cache()
        cache.timeZone = tz
        invalidate()
    }

    /// 每 30 秒核对一次时区和日期；变了就回到「正在统计」重新数。
    func refreshForClockTick(now: Date = Date()) {
        let tz = CostParse.timeZone.identifier
        if tz != publishedTimeZone { handleTimeZoneChange(to: tz) }
        else if let finished, CostParse.dayKey(finished.at) != CostParse.dayKey(now) { invalidate() }
    }

    /// 一轮扫描回来。只有整轮扫完、从头到尾都按现在的文件夹、时区和日期数的才算数。返回它的缓存收下没有。
    @discardableResult
    func applyScanResult(_ scan: ScanResult, generation started: Int, expectedTimeZone: String, now: Date = Date()) -> Bool {
        refreshForClockTick(now: now)
        // 旧的一轮：结果已经作废，新的一轮另外在跑，不碰它的状态。
        guard started == generation.value else { return false }
        scanInFlight = false
        guard scan.finished, expectedTimeZone == publishedTimeZone, scan.cache.timeZone == publishedTimeZone else {
            // 代次没变、时区却对不上：扫的时候时区变过又变了回来。这轮不能用，接着重数。
            rescan()
            return false
        }
        cache = scan.cache
        logProblems(scan)
        incompleteRoots = scan.incompleteRoots
        guard scan.day == CostParse.dayKey(now) else {
            // 数到一半过了零点：零点前读过的文件可能漏了后来的记录，接着补一轮再显示。
            rescan()
            return true
        }
        // 这轮有没读到的，就不拿它换掉同一天已经读全的结果；手上没有读全的才用它，并照实注明。
        if scan.unread.isEmpty || finished.map({ !$0.unread.isEmpty }) ?? true {
            finished = FinishedScan(cache: scan.cache, unread: scan.unread, at: now)
            publish()
        }
        if pendingRescan {
            pendingRescan = false
            if Self.needsBackfill(scan.cache, using: Pricing.dynamicSnapshot()) { rescan() }
        }
        syncCatalogIfNeeded(unpriced: scan.unpriced)
        return true
    }

    private func logProblems(_ scan: ScanResult) {
        let models = scan.unpriced.subtracting(loggedUnpriced), roots = scan.incompleteRoots.subtracting(incompleteRoots)
        loggedUnpriced.formUnion(models)
        guard !models.isEmpty || !roots.isEmpty else { return }
        let write = standIn?.log ?? Self.log
        queue.async(qos: .utility) {
            for model in models { write("no price for model \(model); skipped") }
            for root in roots {
                write("cost scan incomplete: \(URL(fileURLWithPath: root).lastPathComponent); kept existing totals")
            }
        }
    }

    /// 翻到消费页时离上次扫描超过 2 分钟就再扫一次。
    func rescanIfOld() {
        if let t = lastScan, Date().timeIntervalSince(t) < 120 { return }
        rescan()
    }

    func rescan() {
        // 缓存还没读进来时不扫：拿空缓存扫等于把一个多月的记录全部重算。读完缓存会自己扫一次。
        guard cacheLoaded, !scanInFlight else { return }
        scanInFlight = true
        lastScan = Date()
        let snapshot = cache, folders = self.folders, prices = Pricing.dynamicSnapshot()
        let generation = self.generation, started = generation.value, timeZone = publishedTimeZone
        if let standIn { standIn.launch(started); return }
        let qos = finished == nil ? Self.firstCountQoS : .background
        queue.async(qos: qos, flags: .enforceQoS) { [weak self] in
            let scan = Self.scan(from: snapshot, folders: folders, dynamicPrices: prices,
                                 progress: ScanProgress.load(at: Self.progressURL),
                                 saveProgress: { progress in
                do { try autoreleasepool { try progress.save(at: Self.progressURL) } }
                catch { Self.log("could not save cost scan progress") }
            }, shouldStop: { generation.value != started })
            DispatchQueue.main.async {
                guard let self, self.timer != nil else { return }
                guard self.applyScanResult(scan, generation: started, expectedTimeZone: timeZone) else { return }
                self.queue.async(qos: .utility) {
                    // 缓存写好了才删进度；有目录没读到时留着，它那部分还没并进缓存。
                    if (!scan.dirty || Self.saveCache(scan.cache)) && scan.incompleteRoots.isEmpty {
                        try? FileManager.default.removeItem(at: Self.progressURL)
                    }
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
                if self.scanInFlight { self.pendingRescan = true }
                else if Self.needsBackfill(self.cache, using: catalog.prices) { self.rescan() }
            }
        }
    }

    // MARK: 扫描（后台队列）

    /// 基准用（scripts/cost-bench.sh）：空缓存一次扫完，返回所有汇总行，不读不写缓存文件。按文件路径排好再摊开，金额相加的顺序每次一样。
    static func fullScanRows(home: String, readBirthDate: (URL) throws -> Date? = AntigravityReader.birthDate(of:)) -> [CostRow] {
        rows(of: scan(from: Cache(), home: home, readBirthDate: readBirthDate, onDiagnostic: { _ in }).cache)
    }
    /// 基准用：先扫一次，`between` 里把记录补全，再在第一次的缓存上增量扫一次。返回两次的结果：第二次应与一次扫完相同、且和第一次不同。
    static func twoStepScanRows(home: String, between: () -> Void) -> (first: [CostRow], final: [CostRow]) {
        let first = scan(from: Cache(), home: home, onDiagnostic: { _ in }).cache
        between()
        return (rows(of: first), rows(of: scan(from: first, home: home, onDiagnostic: { _ in }).cache))
    }
    private static func rows(of cache: Cache) -> [CostRow] { accountRows(cache, selection: [:]) }

    struct ScanResult {
        var cache: Cache
        var unpriced: Set<String> = []
        var dirty: Bool
        var incompleteRoots: Set<String> = []
        /// 没读全的是哪几家。
        var unread: Set<CostProvider> = []
        /// 按哪一天（当前时区 yyyymmdd）开始数的。
        var day = 0
        /// 中途叫停的不算数完，里面的金额只是一部分。
        var finished = true
    }

    /// 已经读完、整轮还没数完的文件。退出再开时接着数，不从头来；接着数仍要重新列目录、核对每个文件没变。
    /// 里面只有一部分金额，只交还给 `scan`，不给界面。
    struct ScanProgress: Codable {
        struct Entry: Codable, Equatable {
            let state: FileState
            let mappingAvailable: Bool
        }

        var version = Cache().version
        var pricing = Pricing.version
        var timeZone = CostParse.zone.identifier
        var files: [String: Entry] = [:]

        static func load(at url: URL) -> Self {
            guard let data = try? Data(contentsOf: url), let saved = try? JSONDecoder().decode(Self.self, from: data) else { return Self() }
            return saved
        }

        func save(at url: URL) throws {
            try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
            try JSONEncoder().encode(self).write(to: url, options: .atomic)
        }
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
                     progress: ScanProgress = ScanProgress(), progressInterval: TimeInterval = 15,
                     saveProgress: ((ScanProgress) -> Void)? = nil, shouldStop: () -> Bool = { false },
                     onDiagnostic: (String) -> Void = CostStore.log) -> ScanResult {
        // 整轮只用这一个时区；跟随系统的那个会中途变，换成此刻的固定值。
        let zone = CostParse.timeZone == .autoupdatingCurrent ? TimeZone.current : CostParse.timeZone
        return CostParse.$fixedZone.withValue(zone) {
            scanInZone(from: old, home: home, now: now, folders: folders, dynamicPrices: dynamicPrices, readBirthDate: readBirthDate,
                       beforeJSONLCommit: beforeJSONLCommit, saved: progress, progressInterval: progressInterval,
                       saveProgress: saveProgress, shouldStop: shouldStop, onDiagnostic: onDiagnostic)
        }
    }

    private static func scanInZone(from old: Cache, home: String, now: Date, folders: [SpendFolder], dynamicPrices: [String: Price],
                                   readBirthDate: (URL) throws -> Date?, beforeJSONLCommit: (URL) -> Void,
                                   saved: ScanProgress, progressInterval: TimeInterval, saveProgress: ((ScanProgress) -> Void)?,
                                   shouldStop: () -> Bool, onDiagnostic: (String) -> Void) -> ScanResult {
        let currentTZ = CostParse.zone.identifier
        let reset = !cacheCompatible(old, currentTimeZone: currentTZ)
        var initialCache = reset ? Cache() : old
        initialCache.timeZone = currentTZ
        var result = ScanResult(cache: initialCache, dirty: reset, day: CostParse.dayKey(now))
        var progress = ScanProgress()
        let resumable = saved.version == progress.version && saved.pricing == progress.pricing && saved.timeZone == currentTZ
        if resumable { progress.files = saved.files }
        var savedAt = ProcessInfo.processInfo.systemUptime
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
                    if shouldStop() { result.finished = false; more = false; return }
                    guard let url = entries.nextObject() as? URL else { more = false; return }
                    guard url.pathExtension == (sqlite ? "db" : "jsonl") else { return }
                    if root.folderID != nil || orca.owns(root.logical) {
                        var entry = stat()
                        guard lstat(url.path, &entry) == 0 else { complete = false; return }
                        if entry.st_mode & S_IFMT == S_IFLNK { return }
                    }
                    // 系统给的路径要先转成 Swift 自己的存法，不然上万个路径每排一次序要一秒。
                    var path = url.path
                    path.makeContiguousUTF8()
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
                    let upToDate = previous.map { $0.size == stamp.size && $0.mtime == stamp.modified && $0.inode == stamp.inode } ?? false
                    let next: FileState?
                    if !upToDate || reprice || remap, let entry = progress.files[path],
                       entry.state.size == stamp.size, entry.state.mtime == stamp.modified, entry.state.inode == stamp.inode,
                       entry.state.sourceRoot == root.logical, entry.state.spend.signature == info.signature,
                       entry.mappingAvailable == info.available, info.available || previous?.spend.signature == nil,
                       !pricing.needsBackfill(entry.state) {
                        next = entry.state      // 上次退出前已经读完这一版，不重读
                    } else if let jsonStamp {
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
                    guard next != previous else { return }
                    changes[path] = next
                    guard let saveProgress else { return }
                    progress.files[path] = .init(state: next, mappingAvailable: info.available)
                    let uptime = ProcessInfo.processInfo.systemUptime
                    if uptime - savedAt >= progressInterval {
                        saveProgress(progress)
                        savedAt = ProcessInfo.processInfo.systemUptime
                    }
                }
            }
            if !result.finished {
                saveProgress?(progress)
                return result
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
        result.unread = Set(result.incompleteRoots.compactMap { path in
            path == orca.parent.path ? .antigravity : roots.first { $0.logical == path }?.provider
        })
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

    private static func saveCache(_ c: Cache) -> Bool {
        do {
            let url = URL(fileURLWithPath: cachePath)
            try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
            try JSONEncoder().encode(c).write(to: url, options: .atomic)
            return true
        } catch {
            log("could not save cost cache")
            return false
        }
    }

    /// 往真实的 cost.log 写过几次。测试只看它，不去读主人的日志。
    static let logWrites = Counter()
    private static func log(_ e: String) {
        logWrites.bump()
        try? ReverieLog.append(e, to: ReverieLog.file("cost"))
    }
}

/// 一轮数完后的全部消费数字：两种周期、各家、各模型、每天、各账号都出自同一份缓存，做好后不再改。
/// 只有本文件能造，造它的只有 `CostStore.publish()`；没数完的金额没有别的出口。
struct SpendResult: Equatable {
    struct Period: Equatable {
        let summary: CostSummary
        /// 全部账号的明细，不受当前所选账号影响。
        let accounts: [CostProvider: [SpendAccount]]
        /// 所选账号每天的金额，连同漏算的东西；与 `summary.days` 一一对应。
        let days: [CostProvider: [Spend]]
    }
    private let week: Period
    private let month: Period
    let totals: CostTotals
    /// 全部账号、全部记录里一条能统计的也没有时为假。
    let hasRecords: Bool
    /// 有记录没读到的来源，它们的金额偏低。
    let unread: Set<CostProvider>
    let timeZone: String
    let finishedAt: Date

    func period(_ p: CostPeriod) -> Period { p == .week ? week : month }

    fileprivate init(cache: CostStore.Cache, unread: Set<CostProvider>, selection: [String: String], at now: Date) {
        let rows = CostStore.accountRows(cache, selection: selection), unpriced = CostStore.unpriced(cache, selection: selection)
        func build(_ period: CostPeriod) -> Period {
            let summary = CostSummary.build(rows: rows, period: period, now: now)
            let days = summary.providers.map { p in
                (p.provider, zip(summary.days, p.daily).map { day, usd in
                    Spend(usd: usd, unpriced: unpriced[p.provider]?[day] ?? 0, unread: unread.contains(p.provider))
                })
            }
            return Period(summary: summary, accounts: CostStore.breakdown(cache, days: summary.days, unread: unread),
                          days: Dictionary(uniqueKeysWithValues: days))
        }
        week = build(.week)
        month = build(.month)
        totals = CostTotals.build(rows: rows, unpriced: unpriced.values.reduce(into: [:]) { $0.merge($1, uniquingKeysWith: +) },
                                  unread: !unread.isEmpty, now: now)
        hasRecords = cache.files.values.contains { !$0.rows.isEmpty || !$0.spend.missing.isEmpty }
        self.unread = unread
        timeZone = cache.timeZone ?? ""
        finishedAt = now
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


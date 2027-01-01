import SwiftUI
import AppKit

/// 并发刷新本机命令行和已启用的联网来源；翻到额度页时离上次超过 1 分钟也马上取一次。
/// 某个来源这次没取到时保留它上一次的数据，只记下原因；超过 3 个周期（至少 15 分钟）没更新，页面标过期。
final class QuotaStore: ObservableObject {
    @Published private(set) var snapshot: QuotaSnapshot?

    /// 取到新项时回调，由设置并入「见过的项」。
    var onItemsSeen: (([QuotaItem]) -> Void)?
    /// 设置里手填的档位标签（例如「Max 20x」），非空时盖过自动取到的。
    var planOverrides: [QuotaProvider: String] = [:]
    var extraPlanLabels: [String: String] = [:]

    /// 用户点了「现在再试」，还在等结果。
    @Published private(set) var retrying = false

    private(set) var interval: TimeInterval = 300
    var staleAfter: TimeInterval { max(900, interval * 3) }

    private var timer: Timer?
    private var refreshState = QuotaRefreshState()
    private var language = Lang.current
    private var lastAttempt: [QuotaProvider: Date] = [:]
    private var lastLogged: [QuotaProvider: QuotaProblem?] = [:]
    private var enabledExtras: [QuotaProvider] = []
    private let queue = DispatchQueue(label: "reverie.quota", qos: .utility, attributes: .concurrent)
    private let keys: ProviderKeys

    init(keys: ProviderKeys = ProviderKeys(), snapshot: QuotaSnapshot? = nil) {
        self.keys = keys
        self.snapshot = snapshot
    }

    func setExtraProviders(_ ids: [String]) {
        let selected = Set(ids)
        let next = ExtraProviderCatalog.all.map(\.id).filter { selected.contains($0.rawValue) }
        guard enabledExtras != next else { return }
        let removed = Set(enabledExtras).subtracting(next)
        let added = Set(next).subtracting(enabledExtras)
        enabledExtras = next
        for provider in removed {
            refreshState.invalidate(provider)
            lastAttempt[provider] = nil
            lastLogged[provider] = nil
        }
        if !removed.isEmpty { snapshot = snapshot?.excluding(removed) }
        if timer != nil { refresh(added) }
    }

    func extraCredential(for provider: QuotaProvider) throws -> ProviderCredential? {
        try keys.credential(for: provider)
    }

    func saveExtraCredential(_ credential: ProviderCredential, for provider: QuotaProvider) throws {
        try keys.update(credential, for: provider)
        credentialChanged(provider)
    }

    func clearExtraCredential(for provider: QuotaProvider) throws {
        try keys.remove(for: provider)
        credentialChanged(provider)
    }

    private func credentialChanged(_ provider: QuotaProvider) {
        guard enabledExtras.contains(provider) else { return }
        refreshState.invalidate(provider)
        snapshot = snapshot?.excluding([provider])
        refresh([provider])
    }

    func languageChanged(_ next: Lang) {
        language = next
        refresh(activeProviders, replayIfBusy: true)
    }

    func start() {
        refresh()
        scheduleTimer()
    }

    func setInterval(minutes: Int) {
        let next = TimeInterval(max(1, minutes) * 60)
        guard next != interval else { return }
        interval = next
        if timer != nil { scheduleTimer() }
    }

    private func scheduleTimer() {
        timer?.invalidate()
        timer = Timer.scheduledTimer(withTimeInterval: interval, repeats: true) { [weak self] _ in self?.refresh() }
    }

    /// 刚打开登录窗口：之后几分钟里多取几次，登录完成后尽快显示。
    func refreshSoon() {
        for delay in [20.0, 45, 90, 180] {
            DispatchQueue.main.asyncAfter(deadline: .now() + delay) { [weak self] in
                // 用户可能在第一次尝试之后才完成登录。
                self?.refreshNow()
            }
        }
    }

    func stop() {
        timer?.invalidate(); timer = nil
    }

    private var activeProviders: [QuotaProvider] { QuotaProvider.cliProviders + enabledExtras }

    func refreshIfOld() {
        let now = Date()
        refresh(activeProviders.filter { lastAttempt[$0].map { now.timeIntervalSince($0) >= 60 } ?? true })
    }

    func refresh() { refresh(activeProviders) }

    func refreshNow() {
        UsageProbe.invalidateTierCaches()
        retrying = true
        refresh(activeProviders, replayIfBusy: true)
    }

    private func refresh<S: Sequence>(_ providers: S, replayIfBusy: Bool = false) where S.Element == QuotaProvider {
        for provider in providers { refresh(provider, language: language, replayIfBusy: replayIfBusy) }
    }

    private func refresh(_ provider: QuotaProvider, language: Lang, replayIfBusy: Bool = false) {
        guard let ticket = refreshState.begin(provider, language: language, replayIfBusy: replayIfBusy) else { return }
        lastAttempt[provider] = Date()
        let keys = keys
        queue.async { [weak self] in
            let result = Lang.$parsing.withValue(language) { Self.fetch(provider, keys: keys) }
            let now = Date()
            DispatchQueue.main.async {
                guard let self else { return }
                let outcome = self.refreshState.finish(provider, ticket: ticket)
                guard outcome.accepted else { return }
                if let replay = outcome.replay { self.refresh(provider, language: replay) }
                else {
                    self.merge(provider, result, at: now)
                    if self.retrying, self.refreshState.inFlight.isEmpty { self.retrying = false }
                }
            }
        }
    }

    private static func fetch(_ provider: QuotaProvider, keys: ProviderKeys) -> QuotaFetchResult {
        switch provider {
        case .claude: return UsageProbe.claude()
        case .codex: return UsageProbe.codex()
        case .antigravity:
            let usage = UsageProbe.antigravity()
            if case .items(let items, nil) = usage {
                return UsageProbe.antigravityTier().applying(to: items)
            }
            return usage
        default:
            do {
                return ExtraProviderFetcher().fetch(provider, credential: try keys.credential(for: provider))
            } catch {
                return .problem(.extraCredential(.keychain))
            }
        }
    }

    private func merge(_ provider: QuotaProvider, _ result: QuotaFetchResult, at now: Date) {
        let base = snapshot ?? QuotaSnapshot(items: [], generatedAt: nil, updatedAt: [:])
        var next = base.merging(provider, result, at: now)
        // 默认顺序不取决于命令行完成先后；同一来源保留服务返回的窗口顺序。
        let order = QuotaProvider.cliProviders + enabledExtras
        let items = Dictionary(grouping: next.items, by: \.provider)
        next.items = order.flatMap { items[$0] ?? [] }
        snapshot = next
        logChange(next.problems[provider], for: provider)
        switch result {
        case .items(let fresh, _), .itemsWithoutPlan(let fresh):
            if !fresh.isEmpty { onItemsSeen?(fresh) }
        case .problem: break
        }
    }

    // MARK: 界面数据

    /// 账号页「档位铭牌」选了「不显示」时存的值。
    static let hiddenPlan = "-"

    /// 账号页手选的铭牌盖过自动识别；空着用自动；「不显示」去掉铭牌。
    static func apply(_ label: String, for p: QuotaProvider, to plans: inout [String: String], hidden: inout Set<String>) {
        let text = label.trimmingCharacters(in: .whitespaces)
        let name = providerName(p)
        if text == hiddenPlan { plans[name] = nil; hidden.insert(name) } else if !text.isEmpty { plans[name] = text }
    }

    static func providerName(_ p: QuotaProvider) -> String {
        p == .claude ? "Claude" : p.displayName
    }
    /// 显示项 id 的前缀就是来源（claude. / codex. / antigravity.）。
    static func provider(ofItem id: String) -> QuotaProvider {
        QuotaProvider(rawValue: id.split(separator: ".").first.map(String.init) ?? "") ?? .codex
    }

    func vm(selected: [String], titles: [String: String], showUsed: Bool, now: Date) -> QuotaVM {
        var vm = QuotaVM()
        vm.now = now
        vm.showUsed = showUsed
        guard let snap = snapshot else {
            vm.status = .unavailable(L("正在读取额度…", "Reading limits…"))
            vm.notice = .reading
            return vm
        }
        let active = selected.filter { id in
            let provider = Self.provider(ofItem: id)
            return QuotaProvider.cliProviders.contains(provider) || enabledExtras.contains(provider)
        }
        let perProvider = Dictionary(grouping: active, by: QuotaSelection.provider)
        let capped = active.filter { id in
            let p = id.split(separator: ".").first.map(String.init) ?? ""
            return (perProvider[p]?.firstIndex(of: id) ?? 0) < 4
        }
        let has = Set(snap.items.map(\.provider))
        vm.missing = Set(QuotaProvider.cliProviders.filter { snap.problems[$0] == .cliMissing && !has.contains($0) })
        for id in capped where !vm.order.contains(Self.providerName(Self.provider(ofItem: id))) {
            let p = Self.provider(ofItem: id), name = Self.providerName(p)
            guard !vm.missing.contains(p) else { continue }
            vm.order.append(name)
            guard !has.contains(p), QuotaProvider.cliProviders.contains(p) else { continue }
            switch snap.problems[p] {
            case .notLoggedIn?: vm.cardNotices[name] = .signedOut(p)
            case .failed?: vm.cardNotices[name] = failedNotice
            default: break
            }
        }
        // 上限按真正显示出来的卡数算：来源没有的项（例如 Codex 现在没有 5 小时）不占名额。
        vm.cards = QuotaSelection.slots(selected: capped, items: snap.items).compactMap { slot in
            let provider = Self.provider(ofItem: slot.id)
            if vm.missing.contains(provider) || vm.cardNotices[Self.providerName(provider)] != nil { return nil }
            guard let item = slot.item else {
                // 来源已经回答过、只是没有这一项（例如 Codex Pro 没有 5 小时窗口）就不占位；还没取到过才留空卡位。
                if snap.updatedAt[provider] != nil { return nil }
                return QuotaCard(id: slot.id, provider: Self.providerName(provider), title: titles[slot.id] ?? Self.fallbackTitle(slot.id), value: .missing)
            }
            let value: QuotaCard.Value
            switch item.value {
            case .percent(let used, let w, let r): value = .percent(used: used, windowMinutes: w, resetsAt: r)
            case .balance(let a, let u): value = .balance(amount: a, unit: u)
            }
            return QuotaCard(id: item.id, provider: Self.providerName(item.provider), title: item.title, value: value)
        }
        if snap.items.isEmpty {
            let asked = QuotaProvider.cliProviders + enabledExtras
            let text = asked.compactMap { p in snap.problems[p].map { Self.fullText($0, p) } }.joined(separator: "\n")
            if !text.isEmpty { vm.status = .unavailable(text); vm.cards = [] }
            let failed = asked.contains { if case .failed? = snap.problems[$0] { true } else { false } }
            if vm.cardNotices.values.contains(where: { $0.title == Copy.u1_t }) {
                // 装了没登录的各有一张卡，不用整页的话。
            } else if asked.contains(where: { snap.problems[$0] == nil && snap.updatedAt[$0] == nil }) {
                vm.notice = .reading
            } else if vm.missing.count == QuotaProvider.cliProviders.count, enabledExtras.isEmpty {
                vm.notice = .notInstalled
            } else if failed {
                vm.notice = failedNotice
            } else if let extra = enabledExtras.compactMap({ p in snap.problems[p].map { Self.fullText($0, p) } }).first {
                vm.notice = .failed(why: extra)
            } else {
                vm.notice = .unselected
            }
            if vm.notice != nil { vm.cardNotices = [:] }
        } else if vm.cards.isEmpty, vm.cardNotices.isEmpty {
            vm.notice = .unselected
        }
        for p in QuotaProvider.allCases where vm.cards.contains(where: { $0.provider == Self.providerName(p) }) {
            let stale = snap.isStale(p, now: now, after: staleAfter)
            if stale, snap.updatedAt[p] != nil {
                vm.stale[Self.providerName(p)] = snap.minutesSinceUpdate(p, now: now) ?? -1
            }
            // 要用户动手的问题一直提示；偶尔一次没取到，等数据过期了再提示。
            if let problem = snap.problems[p], problem.needsUser || stale {
                vm.problems[Self.providerName(p)] = Self.shortText(problem)
            }
        }
        for (p, plan) in snap.plans { vm.plans[Self.providerName(p)] = plan }
        for (p, plan) in planOverrides { Self.apply(plan, for: p, to: &vm.plans, hidden: &vm.hiddenPlans) }
        for p in enabledExtras {
            if let plan = extraPlanLabels[p.rawValue] { Self.apply(plan, for: p, to: &vm.plans, hidden: &vm.hiddenPlans) }
        }
        if let g = snap.generatedAt { vm.updatedMinutes = QuotaNumbers.minutes(now.timeIntervalSince(g)) }
        return vm
    }

    /// 点了「现在再试」就先换成「正在读取」，有结果再换回来。
    private var failedNotice: NoticeSpec { retrying ? .reading : .failed(why: Copy.u3_w(minutes: Int(interval / 60))) }

    /// 引导和账号页说的同一套话：已连上、还没登录、没装。
    enum Connection: Equatable { case reading, connected, signedOut, missing, failed }
    func connection(_ p: QuotaProvider) -> Connection {
        guard let snap = snapshot else { return .reading }
        switch snap.problems[p] {
        case .cliMissing?: return .missing
        case .notLoggedIn?: return .signedOut
        case .extraCredential?, .failed?: return .failed
        case nil: return snap.updatedAt[p] == nil ? .reading : .connected
        }
    }

    /// 设置窗口里的一行状态。
    func statusText(_ p: QuotaProvider, now: Date = Date()) -> String {
        guard let snap = snapshot else { return refreshState.inFlight.contains(p) ? L("正在读取…", "Reading…") : L("还没读取", "Not read yet") }
        if let problem = snap.problems[p] {
            switch problem {
            case .cliMissing: return Copy.s3_no
            case .notLoggedIn: return Copy.s3_out
            case .extraCredential(let reason): return reason.message
            case .failed(let m): return L("最近一次没取到（\(m)）", "Last read failed (\(m))")
            }
        }
        guard let t = snap.updatedAt[p] else { return L("还没读取", "Not read yet") }
        let ago = TimeText.ago(QuotaNumbers.minutes(now.timeIntervalSince(t)) ?? -1)
        return Copy.s3_ok + L(" · " + ago + "更新", " · updated " + ago)
    }

    func needsLogin(_ p: QuotaProvider) -> Bool { snapshot?.problems[p] == .notLoggedIn }

    static func shortText(_ p: QuotaProblem) -> String {
        switch p {
        case .cliMissing: return L("没装", "Not installed")
        case .notLoggedIn: return Copy.u1_t
        case .extraCredential(let reason): return reason.message
        case .failed: return L("最近没取到数据", "No recent data")
        }
    }

    static func fullText(_ p: QuotaProblem, _ provider: QuotaProvider) -> String {
        let cli = provider.cli
        let name = provider.displayName
        switch p {
        case .cliMissing: return L("没有找到 \(name) 命令行（\(cli)）", "\(name) command line not found (\(cli))")
        case .notLoggedIn: return L("\(name) 命令行没有登录，在终端运行 ", "\(name) is not signed in. Run in Terminal: ") + (provider.cli + (provider.loginArgs.isEmpty ? "" : " " + provider.loginArgs))
        case .extraCredential(let reason): return "\(name) · \(reason.message)"
        case .failed: return L("\(name) 额度暂时没取到，稍后自动重试", "Couldn't read \(name) limits; retrying soon")
        }
    }

    /// 来源的问题有变化时写一行到 ~/Library/Logs/Reverie/quota.log（原文，方便排查）。
    private func logChange(_ problem: QuotaProblem?, for provider: QuotaProvider) {
        if let last = lastLogged[provider], last == problem { return }
        lastLogged[provider] = .some(problem)
        let text: String
        switch problem {
        case nil: text = "ok"
        case .cliMissing?: text = "cli missing"
        case .notLoggedIn?: text = "not logged in"
        case .extraCredential(let reason)?: text = "credential: " + reason.rawValue
        case .failed(let message)?: text = "failed: " + message
        }
        Self.log("\(provider.rawValue) \(text)")
    }

    private static func log(_ e: String) {
        try? ReverieLog.append(e, to: ReverieLog.file("quota"))
    }

    static func fallbackTitle(_ id: String) -> String {
        if id.hasSuffix(".fiveHour") { return L("5 小时", "5 hours") }
        if id.hasSuffix(".weekly") { return L("每周", "Weekly") }
        if id == "codex.codeReview" { return L("代码审查", "Code review") }
        if id == "codex.credits" { return "Credits" }
        if id.hasPrefix("claude.row.claude-weekly-scoped-") {
            let name = String(id.dropFirst("claude.row.claude-weekly-scoped-".count))
            return name.prefix(1).uppercased() + name.dropFirst() + L(" 每周", " weekly")
        }
        return String(id.split(separator: ".").last ?? "")
    }
}

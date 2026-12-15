import Foundation
import Darwin

func runQuotaSnapshotTests() {
    testRealCodexRateLimits()
    testCodexExtraLimitsAndCredits()
    testCodexResetCredits()
    testCodexMissingBuckets()
    testClaudeUsage()
    testClaudeMaxTier()
    testProxyEnvironmentWhitelist()
    testClaudeNotLoggedIn()
    testAntigravityUsage()
    testAntigravityStatusLine()
    try! testAntigravityPseudoTerminal()
    testAntigravityPlanSetting()
    testAntigravityTierTransitions()
    testMergeKeepsLastGoodData()
    testStalenessAndFutureTimestamps()
    testPace()
    testQuotaSelection()
    testAutoSelectNewProvider()
    testQuotaLayout()
    print("QuotaSnapshotTests passed")
}

private func testClaudeMaxTier() {
    let max = QuotaParse.claude(json(#"{"subscription_type":"max","rate_limits_available":true,"rate_limits":{}}"#))
    guard case .items(let items, "Max") = max else { return fail("Claude usage returns Max without a multiplier") }
    for multiplier in ["5x", "20x"] {
        let payload = Data(#"{"claudeAiOauth":{"rateLimitTier":"default_claude_max_\#(multiplier)","otherField":"ignored-fixture"}}"#.utf8)
        expectEqual(UsageProbe.parseClaudeTier(payload), multiplier, "only the keychain tier suffix is returned")
        expectEqual(UsageProbe.applyingClaudeTier(max, fetch: { UsageProbe.parseClaudeTier(payload) }),
                    .items(items, plan: "Max " + multiplier),
                    "Max without a CLI multiplier is enriched with the real Max tier")
    }
    expectEqual(UsageProbe.applyingClaudeTier(max, fetch: { nil }), max, "unavailable keychain data preserves Max")
    for label in ["Pro", "Max 5x"] {
        let reported = QuotaFetchResult.items(items, plan: label)
        expectEqual(UsageProbe.applyingClaudeTier(reported, fetch: {
            fail("keychain must not be queried for a known multiplier or a non-Max plan")
            return nil
        }), reported, "the CLI tier is sufficient")
    }
}

private func testRealCodexRateLimits() {
    // 2026-09-25 从 `codex app-server` 取到的真实回复（账号 id 已抹掉）：Pro 只有每周窗口。
    let fixture = URL(fileURLWithPath: #filePath)
        .deletingLastPathComponent()
        .appendingPathComponent("Fixtures/codex-ratelimits-2026-09-25.json")
    let result = try! JSONSerialization.jsonObject(with: Data(contentsOf: fixture)) as! [String: Any]
    guard case .items(let items, let plan) = QuotaParse.codex(result) else { return fail("real Codex fixture should parse") }

    expectEqual(items.map(\.id), ["codex.weekly", "codex.resets"], "main bucket weekly window only; duplicate limit id is skipped; no credits; the one free reset shows as 重置")
    expectEqual(plan, "Pro", "planType pro shows as Pro")
    expectEqual(items[0].title, "每周", "weekly title")
    expectEqual(items[0].value, .percent(usedPercent: 37, windowMinutes: 10080, resetsAt: Date(timeIntervalSince1970: 1_790_611_835)),
                "epoch-second resetsAt should parse")
}

private func testCodexResetCredits() {
    func items(_ count: Int) -> [String] {
        let r = #"{"rateLimits":{"limitId":"codex","primary":{"usedPercent":10,"windowDurationMins":10080}},"rateLimitResetCredits":{"availableCount":\#(count),"credits":[]}}"#
        guard case .items(let items, _) = QuotaParse.codex(try! JSONSerialization.jsonObject(with: Data(r.utf8)) as! [String: Any]) else { return [] }
        return items.map(\.id)
    }
    expectEqual(items(0), ["codex.weekly"], "no reset credits: no 重置 item")
    expectEqual(items(2), ["codex.weekly", "codex.resets"], "reset credits available: 重置 item shows")
}

private func testCodexExtraLimitsAndCredits() {
    let result = json("""
    {"rateLimits":{"limitId":"codex","primary":{"usedPercent":-5,"windowDurationMins":300,"resetsAt":1790000000},
                   "secondary":{"usedPercent":140,"windowDurationMins":10080,"resetsAt":1790500000},
                   "credits":{"hasCredits":true,"unlimited":false,"balance":"12.5"}},
     "rateLimitsByLimitId":{
        "codex":{"limitId":"codex","primary":{"usedPercent":99,"windowDurationMins":300}},
        "codex_spark":{"limitId":"codex_spark","limitName":"GPT-6 Spark","primary":{"usedPercent":20,"windowDurationMins":10080,"resetsAt":1790500000}}}}
    """)
    guard case .items(let items, _) = QuotaParse.codex(result) else { return fail("extra limits should parse") }
    expectEqual(items.map(\.id), ["codex.fiveHour", "codex.weekly", "codex.row.codex-spark-10080", "codex.credits"], "item order")
    expectEqual(items[0].remainingPercent, 100, "negative usage clamps to zero")
    expectEqual(items[1].remainingPercent, 0, "usage above 100 clamps")
    expectEqual(items[2].title, "GPT-6 Spark 每周", "named extra limit gets window label")
    expectEqual(items[3].value, .balance(amount: 12.5, unit: "余额"), "string balance parses when hasCredits")
    expectEqual(items[3].title, "Credits", "credits are called Credits")
}

private func testCodexMissingBuckets() {
    expectEqual(QuotaParse.codex([:]), .problem(.failed("rateLimits 缺失")), "missing rateLimits is a failure")
    guard case .items(let items, _) = QuotaParse.codex(json(#"{"rateLimits":{"limitId":"codex","primary":null,"secondary":null}}"#)) else {
        return fail("empty windows still parse")
    }
    expectTrue(items.isEmpty, "null windows produce no items")
}

private func testClaudeUsage() {
    // 形状按 Claude Code 2.1.263 get_usage 的回复：utilization 是 0–100，resets_at 是 ISO 8601。
    let response = json("""
    {"subscription_type":"max","rate_limits_available":true,"behaviors":null,
     "rate_limits":{"five_hour":{"utilization":14,"resets_at":"2026-09-25T17:00:00.123Z"},
                    "seven_day":{"utilization":44.5,"resets_at":"2026-09-27T03:59:00Z"},
                    "seven_day_opus":null,"seven_day_sonnet":{"utilization":null,"resets_at":null},
                    "model_scoped":[{"display_name":"Fable","utilization":42,"resets_at":"2026-09-27T03:59:00Z"},
                                    {"display_name":"  ","utilization":1,"resets_at":null}],
                    "extra_usage":null}}
    """)
    guard case .items(let items, let plan) = QuotaParse.claude(response) else { return fail("Claude usage should parse") }
    expectEqual(items.map(\.id), ["claude.fiveHour", "claude.weekly", "claude.row.claude-weekly-scoped-fable"],
                "five-hour, weekly and the Fable row keep the ids users already selected; null and blank rows are skipped")
    expectEqual(items.map(\.title), ["5 小时", "每周", "Fable 每周"], "titles")
    expectEqual(plan, "Max", "subscription_type max shows as Max")
    expectEqual(items[0].value, .percent(usedPercent: 14, windowMinutes: 300, resetsAt: isoFractional("2026-09-25T17:00:00.123Z")),
                "fractional ISO timestamps parse")
    expectEqual(items[2].value, .percent(usedPercent: 42, windowMinutes: 10080, resetsAt: iso("2026-09-27T03:59:00Z")), "Fable weekly")
}

private func testClaudeNotLoggedIn() {
    // 命令行没登录时 Claude Code 照样回 success，只是 rate_limits_available 为 false。
    let response = json(#"{"subscription_type":null,"rate_limits_available":false,"rate_limits":null,"behaviors":null}"#)
    expectEqual(QuotaParse.claude(response), .problem(.notLoggedIn), "unavailable limits mean not logged in")
    expectEqual(QuotaParse.claude([:]), .problem(.notLoggedIn), "empty response is treated the same")
    expectEqual(QuotaParse.planName("max", tier: "default_claude_max_20x"), "Max 20x", "Max 20x keeps its official multiplier name")
    expectEqual(QuotaParse.planName("max", tier: "default_claude_max_5x"), "Max 5x", "tier multiplier appended")
    // 账号页的档位选择：空着用自动识别，手选的盖过自动，「不显示」去掉铭牌。
    var plans = ["Claude": "Max 5x", "Antigravity": "Pro"]
    var hidden = Set<String>()
    QuotaStore.apply("", for: .claude, to: &plans, hidden: &hidden)
    QuotaStore.apply("Ultra", for: .antigravity, to: &plans, hidden: &hidden)
    QuotaStore.apply(QuotaStore.hiddenPlan, for: .codex, to: &plans, hidden: &hidden)
    expectEqual(plans, ["Claude": "Max 5x", "Antigravity": "Ultra"], "auto keeps the detected plan and a manual pick overrides it")
    QuotaStore.apply(QuotaStore.hiddenPlan, for: .claude, to: &plans, hidden: &hidden)
    expectEqual(plans["Claude"], nil, "hidden removes the badge")
    var vm = QuotaVM()
    vm.plans = plans; vm.hiddenPlans = hidden
    expectEqual(vm.badge("Claude", legacy: "Max"), nil, "hidden also wins over a widget's old badge text")
    expectEqual(vm.badge("Antigravity", legacy: nil), "Ultra", "a visible provider shows its plan")
    expectEqual(vm.badge("Antigravity", legacy: "Old"), "Old", "a widget's old badge text still comes first when not hidden")
    expectEqual(QuotaParse.planName("max", tier: "default_claude_max"), "Max", "no multiplier in tier")
    expectEqual(QuotaParse.planName("pro", tier: nil), "Pro", "codex plan")
    expectEqual(QuotaParse.tierSuffix("default_claude_max_5x"), "5x", "5x")
}

private func testMergeKeepsLastGoodData() {
    let t0 = Date(timeIntervalSince1970: 2_000_000_000)
    let week = QuotaItem(id: "claude.weekly", provider: .claude, title: "每周", value: .percent(usedPercent: 40, windowMinutes: 10080, resetsAt: nil))
    let codex = QuotaItem(id: "codex.weekly", provider: .codex, title: "每周", value: .percent(usedPercent: 10, windowMinutes: 10080, resetsAt: nil))
    var snap = QuotaSnapshot(items: [], generatedAt: nil, updatedAt: [:])
    snap = snap.merging(.claude, .items([week], plan: "Max"), at: t0).merging(.codex, .items([codex], plan: nil), at: t0)
    expectEqual(snap.items.map(\.id), ["claude.weekly", "codex.weekly"], "both providers merge")
    expectEqual(snap.generatedAt, t0, "generatedAt follows the latest success")
    expectEqual(snap.plans[.claude], "Max", "plan recorded")

    let t1 = t0.addingTimeInterval(300)
    let later = snap.merging(.claude, .problem(.failed("timeout")), at: t1)
    expectEqual(later.items, snap.items, "a failed fetch keeps the previous data")
    expectEqual(later.updatedAt[.claude], t0, "a failed fetch does not bump updatedAt")
    expectEqual(later.problems[.claude], .failed("timeout"), "the failure is recorded")

    let week2 = QuotaItem(id: "claude.weekly", provider: .claude, title: "每周", value: .percent(usedPercent: 41, windowMinutes: 10080, resetsAt: nil))
    let recovered = later.merging(.claude, .items([week2], plan: nil), at: t1)
    expectEqual(recovered.items.map(\.value), [codex.value, week2.value], "a success replaces only that provider's items")
    expectEqual(recovered.problems[.claude], nil, "a success clears the problem")
    expectEqual(recovered.plans[.claude], "Max", "a success without plan keeps the old plan")
    expectFalse(recovered.isStale(.claude, now: t1.addingTimeInterval(899), after: 900), "fresh within 15 minutes")
    expectTrue(recovered.isStale(.codex, now: t1.addingTimeInterval(700), after: 900), "Codex last updated at t0 is stale after 15 minutes")
    expectTrue(QuotaProblem.notLoggedIn.needsUser && !QuotaProblem.failed("x").needsUser, "only login and install problems need the user")
}

private func testStalenessAndFutureTimestamps() {
    let now = Date(timeIntervalSince1970: 2_000_000_000)
    let current = QuotaSnapshot(items: [], generatedAt: now, updatedAt: [.codex: now.addingTimeInterval(-600)])
    expectFalse(current.isStale(.codex, now: now), "exactly ten minutes old should not yet be stale")
    expectEqual(current.minutesSinceUpdate(.codex, now: now), 10, "minutesSinceUpdate should use fixed dates")

    let future = QuotaSnapshot(items: [], generatedAt: now, updatedAt: [.codex: now.addingTimeInterval(61)])
    expectTrue(future.isStale(.codex, now: now), "timestamps more than a minute in the future should be stale")
    expectEqual(future.minutesSinceUpdate(.codex, now: now), 0, "future timestamps should not report negative minutes")
}

private func testPace() {
    let now = Date(timeIntervalSince1970: 2_000_000_000)
    let boundary = QuotaItem(
        id: "boundary",
        provider: .claude,
        title: "Boundary",
        value: .percent(usedPercent: 55, windowMinutes: 100, resetsAt: now.addingTimeInterval(50 * 60))
    )
    expectEqual(boundary.pace(now: now), QuotaPace(expectedRemainingPercent: 50, isFast: false), "exactly five points should not be fast")

    let fast = QuotaItem(
        id: "fast",
        provider: .claude,
        title: "Fast",
        value: .percent(usedPercent: 55.1, windowMinutes: 100, resetsAt: now.addingTimeInterval(50 * 60))
    )
    expectEqual(fast.pace(now: now), QuotaPace(expectedRemainingPercent: 50, isFast: true), "5.1 points should be fast")

    let noWindow = QuotaItem(
        id: "no-window",
        provider: .codex,
        title: "No window",
        value: .percent(usedPercent: 50, windowMinutes: nil, resetsAt: now)
    )
    expectEqual(noWindow.pace(now: now), nil, "pace should require both window length and reset time")
    let balance = QuotaItem(id: "balance", provider: .codex, title: "Credits", value: .balance(amount: 1, unit: "credits"))
    expectEqual(balance.remainingPercent, nil, "balances should not have a remaining percentage")
}

private func testQuotaSelection() {
    let first = QuotaItem(id: "new-a", provider: .claude, title: "A", value: .percent(usedPercent: 1, windowMinutes: nil, resetsAt: nil))
    let second = QuotaItem(id: "new-b", provider: .codex, title: "B", value: .balance(amount: 2, unit: "credits"))
    expectEqual(
        QuotaSelection.mergeSeen(["old", "new-b"], with: [first, second]),
        ["old", "new-b", "new-a"],
        "mergeSeen should preserve old order and append only new ids"
    )

    let six = ["claude.1", "claude.2", "codex.1", "codex.2", "antigravity.1", "antigravity.2"]
    expectEqual(QuotaSelection.toggling("codex.credits", in: six), six + ["codex.credits"], "a seventh selection is fine (no total cap)")
    expectEqual(QuotaSelection.toggling("codex.1", in: six), ["claude.1", "claude.2", "codex.2", "antigravity.1", "antigravity.2"], "selected items are removable")
    expectEqual(QuotaSelection.toggling("new", in: ["old"]), ["old", "new"], "new selections should append in checked order")

    let slots = QuotaSelection.slots(selected: ["new-b", "missing", "new-a"], items: [first, second])
    expectEqual(slots.map(\.id), ["new-b", "missing", "new-a"], "slots should preserve selection order")
    expectEqual(slots[0].item, second, "slots should carry matching data")
    expectEqual(slots[1].item, nil, "slots should retain missing selections as nil")
    expectEqual(slots[2].item, first, "later matching slots should retain data")
}

private func json(_ value: String) -> [String: Any] {
    try! JSONSerialization.jsonObject(with: Data(value.utf8)) as! [String: Any]
}

private func fail(_ message: String) {
    expectTrue(false, message)
}

private func iso(_ value: String) -> Date? {
    ISO8601DateFormatter().date(from: value)
}

private func isoFractional(_ value: String) -> Date? {
    let formatter = ISO8601DateFormatter()
    formatter.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
    return formatter.date(from: value)
}

private func testAntigravityUsage() {
    // 2026-12-07 从 `agy usage --json` 取到的真实输出：Gemini 组 5 小时与每周，另有一组没用过的 Claude/GPT（重置时间 1970）。
    let fixture = URL(fileURLWithPath: #filePath).deletingLastPathComponent().appendingPathComponent("Fixtures/agy-usage-2026-12-07.json")
    let result = try! JSONSerialization.jsonObject(with: Data(contentsOf: fixture)) as! [String: Any]
    guard case .items(let items, let plan) = QuotaParse.antigravity(result) else { return fail("real agy fixture should parse") }
    expectEqual(items.map(\.id), ["antigravity.fiveHour", "antigravity.weekly"], "only the Gemini group, 5h first")
    expectEqual(items.map(\.title), ["5 小时", "每周"], "titles")
    expectEqual(plan, nil, "agy does not report a plan")
    var top = result
    var command = top["command"] as! [String: Any]
    var payload = command["data"] as! [String: Any]
    payload["user_tier"] = ["name": " ", "tier_display_name": "Google AI Pro", "id": "g1-free-tier"]
    command["data"] = payload
    top["command"] = command
    expectEqual(QuotaParse.antigravity(top), .items(items, plan: "Pro"), "nested tier dictionary")
    top["plan_tier"] = ["id": "g1-ultra-tier"]
    expectEqual(QuotaParse.antigravity(top), .items(items, plan: "Ultra"), "top-level tier takes precedence")
    top["plan_tier"] = "Google AI Free"
    expectEqual(QuotaParse.antigravity(top), .items(items, plan: "Free"), "top-level string tier")
    guard case .percent(let used, let w, let r) = items[1].value else { return fail("weekly is a percent") }
    expectTrue(abs(used - 21.06) < 0.1, "used = 1 - remaining_fraction")
    expectEqual(w, 10080, "weekly window")
    expectEqual(r, QuotaParse.date("2026-12-13T03:20:53Z"), "reset time parsed")

    let epoch = json(#"{"status":"SUCCESS","command":{"data":{"groups":[{"name":"Gemini Models","buckets":[{"id":"gemini-5h","window":"5h","remaining_fraction":1,"reset_time":"1970-01-01T00:00:00Z"}]}]}}}"#)
    guard case .items(let e, _) = QuotaParse.antigravity(epoch), case .percent(let u0, _, let r0) = e[0].value else { return fail("epoch reset parses") }
    expectEqual(u0, 0, "full remaining = 0 used")
    expectEqual(r0, nil, "1970 reset time means unknown")

    expectEqual(QuotaParse.antigravity(json(#"{"status":"ERROR"}"#)), .problem(.failed("agy usage 返回 ERROR")), "non-success is a failure")
    expectEqual(QuotaParse.antigravity(json(#"{"status":"SUCCESS","command":{"data":{"groups":[{"name":"Claude and GPT models","buckets":[]}]}}}"#)),
                .problem(.failed("agy usage 没有 Gemini 组")), "no Gemini group is a failure")
}

private func testAntigravityStatusLine() {
    for (input, plan) in [(" Google AI Ultra ", "Ultra"), ("g1-ultra-tier", "Ultra"), ("Google AI Pro", "Pro"),
                          ("Google AI Free", "Free"), ("Google ONE AI ULTRA", "Ultra"), ("g1-business-tier", "Business"),
                          ("Enterprise Team", "Enterprise"), ("Google AI Plus", "Plus"), ("Google AI EDU", "Edu"),
                          ("product", "Product")] {
        expectEqual(QuotaParse.antigravityPlan(input), plan, "clean and match whole tier words")
    }
    expectEqual(QuotaParse.antigravityPlan(nil), nil, "no tier")
    expectEqual(QuotaParse.antigravityPlan(" \n"), nil, "blank tier")
    expectEqual(QuotaParse.antigravityPlan("very-long-unknown-unrelated-label"), nil, "long unknown tier")

    let loaded = UsageProbe.parseAntigravityStatusLine(Data(#"{"plan_tier":" Google AI Ultra ","agent_state":"idle","quota":{}}"#.utf8))
    expectEqual(loaded.planTier, "Google AI Ultra", "raw tier only")
    expectTrue(loaded.quotaLoadedIdle, "idle sees loaded quota")
    let authenticating = UsageProbe.parseAntigravityStatusLine(Data(#"{"agent_state":"authenticating"}"#.utf8))
    expectTrue(authenticating.authenticating, "authentication exits without interaction")
    expectEqual(authenticating.planTier, nil, "no tier before authentication")
    let idle = UsageProbe.parseAntigravityStatusLine(Data(#"{"agent_state":"idle","quota":[]}"#.utf8))
    expectTrue(idle.quotaLoadedIdle, "idle with quota and no tier starts the grace period")
    expectEqual(idle.planTier, nil, "idle may omit tier")
    let nullQuota = UsageProbe.parseAntigravityStatusLine(Data(#"{"agent_state":"idle","quota":null,"plan_tier":" "}"#.utf8))
    expectFalse(nullQuota.quotaLoadedIdle, "null quota is not loaded")
    expectEqual(nullQuota.planTier, nil, "blank status-line tier")
    let malformed = UsageProbe.parseAntigravityStatusLine(Data("not JSON".utf8))
    expectEqual(malformed.planTier, nil, "malformed JSON has no tier")
    expectFalse(malformed.authenticating || malformed.quotaLoadedIdle, "malformed JSON has no known state")
}

private func testAntigravityPlanSetting() {
    let backend = MemoryBackend()
    let settings = SettingsStore(backend: backend)
    expectEqual(settings.antigravityPlanLabel, "", "new settings default to automatic tier")
    let now = Date()
    let snapshot = QuotaSnapshot(items: [], generatedAt: now, updatedAt: [.antigravity: now], plans: [.antigravity: "Ultra"])
    let store = QuotaStore(snapshot: snapshot)
    func plan() -> String? {
        store.planOverrides[.antigravity] = settings.antigravityPlanLabel
        return store.vm(selected: [], titles: [:], showUsed: false, now: now).plans["Antigravity"]
    }
    expectEqual(plan(), "Ultra", "automatic uses the snapshot tier")
    settings.antigravityPlanLabel = "Pro"
    expectEqual(plan(), "Pro", "manual Pro overrides automatic Ultra")
    expectEqual(SettingsStore(backend: backend).antigravityPlanLabel, "Pro", "saved manual labels survive restart")
    settings.antigravityPlanLabel = "Ultra"
    expectEqual(plan(), "Ultra", "manual Ultra is supported")
}

private func testAntigravityTierTransitions() {
    let now = Date()
    let old = QuotaSnapshot(items: [], generatedAt: now, updatedAt: [.antigravity: now], plans: [.antigravity: "Ultra"])
    let next = now.addingTimeInterval(60)
    let fresh = QuotaItem(id: "antigravity.weekly", provider: .antigravity, title: "Weekly",
                          value: .percent(usedPercent: 20, windowMinutes: 10080, resetsAt: nil))
    let unknown = old.merging(.antigravity, AntigravityTierResult.unknown.applying(to: [fresh]), at: next)
    expectEqual(unknown.plans[.antigravity], "Ultra", "transient probe failure preserves the last confirmed tier")
    let none = old.merging(.antigravity, AntigravityTierResult.none.applying(to: [fresh]), at: next)
    expectEqual(none.plans[.antigravity], nil, "confirmed absence clears old Ultra")
    expectEqual(none.items, [fresh], "fresh quota still appears when there is no badge")
    expectEqual(none.updatedAt[.antigravity], next, "absence of a plan does not mark fresh quota stale")
}

private func testAntigravityPseudoTerminal() throws {
    let fm = FileManager.default
    let parent = fm.temporaryDirectory.resolvingSymlinksInPath().appendingPathComponent("reverie tier & \(UUID())")
    try fm.createDirectory(at: parent, withIntermediateDirectories: true)
    defer { try? fm.removeItem(at: parent) }
    let cli = parent.appendingPathComponent("fake-agy")
    try #"""
    #!/bin/sh
    set -eu
    for fd in 0 1 2; do test -t "$fd"; done
    test "$1" = "--settings"
    test "$TERM" = "xterm-256color" && test "$AGY_CLI_OSC94" = "off"
    : > "$REVERIE_AGY_SL_TMP"
    test "$REVERIE_AGY_SL_TMP" -ef ./sl.tmp
    test "$(/usr/bin/stat -f %Lp .)" = "700"
    /bin/stty raw -echo
    printf '\033[6'
    /bin/sleep 0.15
    printf 'n'
    reply="$(/bin/dd bs=1 count=6 2>/dev/null)"
    test "$reply" = "$(printf '\033[1;1R')"
    printf '%s' '{"plan_tier":"Google AI Ultra","agent_state":"idle"}' > "$REVERIE_AGY_SL_TMP"
    /bin/mv "$REVERIE_AGY_SL_TMP" "$REVERIE_AGY_SL_OUT"
    """#.write(to: cli, atomically: true, encoding: .utf8)
    try fm.setAttributes([.posixPermissions: 0o700], ofItemAtPath: cli.path)
    expectEqual(UsageProbe.probeAntigravityTier(cli, under: parent, timeout: 3), .tier("Google AI Ultra"),
                "headless PTY replies to split cursor query")
    expectEqual(try fm.contentsOfDirectory(atPath: parent.path), ["fake-agy"], "the disposable PTY directory is removed")

    func probeScript(_ script: String) throws {
        try script.write(to: cli, atomically: true, encoding: .utf8)
        try fm.setAttributes([.posixPermissions: 0o700], ofItemAtPath: cli.path)
    }
    try probeScript(#"""
    #!/bin/sh
    printf '%s' '{"agent_state":"idle","quota":{}}' > "$REVERIE_AGY_SL_TMP"
    /bin/mv "$REVERIE_AGY_SL_TMP" "$REVERIE_AGY_SL_OUT"
    exec /bin/sleep 30
    """#)
    let noTierBudget = 3.2
    let start = DispatchTime.now()
    expectEqual(UsageProbe.probeAntigravityTier(cli, under: parent, timeout: noTierBudget), .none, "idle loaded quota confirms no badge")
    expectTrue(DispatchTime.now() >= start + noTierBudget, "no badge is not confirmed before the probe deadline")
    expectEqual(UsageProbe.probeAntigravityTier(cli, under: parent, timeout: 2.9), .unknown,
                "a short probe cannot confirm tier absence even with loaded quota")

    try probeScript(#"""
    #!/bin/sh
    printf '%s' '{"agent_state":"idle","quota":{}}' > "$REVERIE_AGY_SL_TMP"
    /bin/mv "$REVERIE_AGY_SL_TMP" "$REVERIE_AGY_SL_OUT"
    /bin/sleep 4.2
    printf '%s' '{"agent_state":"idle","quota":{},"plan_tier":"Google AI Ultra"}' > "$REVERIE_AGY_SL_TMP"
    /bin/mv "$REVERIE_AGY_SL_TMP" "$REVERIE_AGY_SL_OUT"
    """#)
    expectEqual(UsageProbe.probeAntigravityTier(cli, under: parent, timeout: 5.5), .tier("Google AI Ultra"),
                "loaded quota must not preempt a slow status-line tier")

    try probeScript(#"""
    #!/bin/sh
    trap '' HUP TERM
    /bin/sleep 30 &
    printf '%s %s\n' "$$" "$!" > ../pids
    wait
    """#)
    expectEqual(UsageProbe.probeAntigravityTier(cli, under: parent, timeout: 0.4), .unknown, "timeout cannot confirm tier absence")
    let pids = try String(contentsOf: parent.appendingPathComponent("pids"), encoding: .utf8)
        .split(whereSeparator: { $0.isWhitespace }).compactMap { pid_t($0) }
    expectEqual(pids.count, 2, "probe started a session leader and a TERM-resistant descendant")
    let deadline = DispatchTime.now() + 1
    func alive(_ pid: pid_t) -> Bool { kill(pid, 0) == 0 || errno != ESRCH }
    while pids.contains(where: alive), DispatchTime.now() < deadline {
        Thread.sleep(forTimeInterval: 0.02)
    }
    expectFalse(pids.contains(where: alive), "timeout kills both the leader and background sleep")
    expectEqual(Set(try fm.contentsOfDirectory(atPath: parent.path)), ["fake-agy", "pids"], "timeout removes temporary probe files")
}

private func testAutoSelectNewProvider() {
    let ag = [QuotaItem(id: "antigravity.fiveHour", provider: .antigravity, title: "5 小时", value: .percent(usedPercent: 10, windowMinutes: 300, resetsAt: nil)),
              QuotaItem(id: "antigravity.weekly", provider: .antigravity, title: "每周", value: .percent(usedPercent: 20, windowMinutes: 10080, resetsAt: nil))]
    let sel = ["claude.weekly", "codex.weekly"]
    expectEqual(QuotaSelection.autoSelectingNewProviders(sel, seen: sel, items: ag), sel + ["antigravity.fiveHour", "antigravity.weekly"], "new provider items get selected")
    expectEqual(QuotaSelection.autoSelectingNewProviders(sel, seen: sel + ["antigravity.fiveHour", "antigravity.weekly"], items: ag), sel, "already seen items are not re-added")
    let many = ["claude.a", "claude.b", "claude.c", "codex.a", "codex.b", "codex.c"]
    expectEqual(QuotaSelection.autoSelectingNewProviders(many, seen: many, items: ag).count, 8, "no total cap: a 7th and 8th item are fine")
    let fourClaude = ["claude.a", "claude.b", "claude.c", "claude.d"]
    expectEqual(QuotaSelection.toggling("claude.e", in: fourClaude), nil, "a 5th item from the same source is refused")
    expectEqual(QuotaSelection.toggling("codex.credits", in: fourClaude + ["codex.a", "codex.b", "antigravity.a"]), fourClaude + ["codex.a", "codex.b", "antigravity.a", "codex.credits"], "other sources can still add past 6")
    expectEqual(QuotaSelection.autoSelectingNewProviders(["antigravity.weekly"], seen: ["antigravity.weekly"], items: ag), ["antigravity.weekly"], "provider already has a selection: leave it alone")
}

private func testQuotaLayout() {
    // 定稿：Claude 两项、Codex 一项、Antigravity 两项 → 720 / 520 / 720，间距 16，正好铺满 1992。
    expectEqual(QuotaLayout.widths(itemCounts: [2, 1, 2], available: 1992, gap: 16), [720, 520, 720], "approved widths")
    expectEqual(QuotaLayout.widths(itemCounts: [2, 2, 2], available: 1992, gap: 16), [653, 653, 654], "equal cards, remainder to the last")
    expectEqual(QuotaLayout.widths(itemCounts: [3], available: 1992, gap: 16), [1152], "single card stops at 1.6x basis")
    expectEqual(QuotaLayout.widths(itemCounts: [1], available: 1992, gap: 16), [832], "single one-item card stops at 1.6x basis")
    expectEqual(QuotaLayout.leadingInset(widths: [832], available: 1992, gap: 16), 580, "short row is centred")
    expectEqual(QuotaLayout.leadingInset(widths: [720, 520, 720], available: 1992, gap: 16), 0, "full row has no inset")
    let two = QuotaLayout.widths(itemCounts: [2, 1], available: 1992, gap: 16)
    expectEqual(two.reduce(0, +) + 16, 1992, "two cards fill the row exactly")
    expectEqual(QuotaLayout.widths(itemCounts: [], available: 1992, gap: 16), [], "no cards")
}

private func testProxyEnvironmentWhitelist() {
    let host = [
        "HTTPS_PROXY": "http://127.0.0.1:7890",
        "no_proxy": "localhost,127.0.0.1",
        "HTTP_PROXY": "",
        "ANTHROPIC_API_KEY": "sk-ant-secret",
        "OPENAI_API_KEY": "sk-proj-secret",
        "GITHUB_TOKEN": "ghp_secret",
    ]
    let filtered = Executables.proxyEnvironment(from: host)
    expectEqual(filtered, ["HTTPS_PROXY": "http://127.0.0.1:7890", "no_proxy": "localhost,127.0.0.1"],
                "only non-empty proxy variables pass through")
    let env = Executables.environment(for: URL(fileURLWithPath: "/usr/bin/true"), hostEnv: host)
    expectEqual(env["HTTPS_PROXY"], "http://127.0.0.1:7890", "proxy variable reaches child env")
    expectEqual(env["ANTHROPIC_API_KEY"], nil, "secrets are never copied to child env")
    expectEqual(env["GITHUB_TOKEN"], nil, "tokens are never copied to child env")
}

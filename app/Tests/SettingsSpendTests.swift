import Foundation

func runSettingsSpendTests() {
    let backend = MemoryBackend()
    let settings = SettingsStore(backend: backend)
    let a = String(repeating: "a", count: 64), b = String(repeating: "b", count: 64)
    expectTrue(settings.spendAccounts.isEmpty, "all providers start combined")
    settings.setSpendAccount(a, for: .antigravity)
    settings.setSpendAccount(b, for: .claude)
    settings.setSpendAccount("unknown", for: .codex)
    settings.setSpendAccount(a.uppercased(), for: .antigravity)
    settings.setSpendAccount("not-an-id", for: .claude)
    settings.setSpendAlias("Work", for: a)
    settings.setSpendAlias("No", for: "unknown")
    settings.setSpendAlias("test@example.invalid", for: b)
    settings.spendFolders = [SpendFolder(provider: .codex, path: "/fixture/account-b")]
    let restored = SettingsStore(backend: backend)
    expectEqual(restored.spendAccounts, ["antigravity": a, "claude": b, "codex": "unknown"],
                "only anonymous ids and unassigned persist")
    expectEqual(restored.spendAliases, [a: "Work"], "aliases are local to recognized ids")
    expectEqual(restored.spendFolders, settings.spendFolders, "separate profile folders round trip")
    restored.setSpendAccount(nil, for: .claude)
    restored.costPeriod = .month
    expectEqual(restored.spendAccounts, ["antigravity": a, "codex": "unknown"],
                "reset one provider independently without dropping inactive accounts")

    let rows = [
        SpendAccount(id: a, spend: Spend(usd: 1.25), label: "A1"),
        SpendAccount(id: b, spend: Spend(usd: 2.50), label: "B2"),
        SpendAccount(id: "unknown", spend: Spend(usd: 0.50, unpriced: 3), label: "")
    ]
    Lang.$parsing.withValue(.en) {
        let options = SpendAccountOptions(accounts: rows, selected: a, aliases: restored.spendAliases)
        expectEqual(options.choices, ["", a, b, "unknown"], "combined, individual and unassigned filters")
        expectEqual(options.labels[""], "All accounts · $4.25", "combined counts unassigned exactly once")
        expectEqual(options.labels[a], "Work · $1.25", "no split of unassigned usage")
        expectEqual(options.labels[b], "B2 · $2.50", "fallback to anonymous label")
        expectTrue(options.detail.contains("3 unpriced"), "warn about records excluded from cost")
        let stale = SpendAccountOptions(accounts: [rows[1]], selected: a, aliases: restored.spendAliases)
        expectEqual(stale.labels[a], "Work · No records this period", "missing selection never shows another total")
        expectTrue(stale.choices.contains(a), "stale filter remains visible")
    }
    Lang.$parsing.withValue(.zh) {
        let options = SpendAccountOptions(accounts: rows, selected: "unknown", aliases: [:])
        expectEqual(options.labels["unknown"], "未识别 · $0.50", "localized unassigned usage")
        expectTrue(options.detail.contains("3 条缺价未计"), "localized missing prices")
    }
    restored.setSpendAlias("", for: a)
    expectTrue(restored.spendAliases.isEmpty, "clearing an alias restores the original label")
    backend.set(["antigravity": "raw", "other": a, "codex": b], forKey: "spendAccounts")
    expectEqual(SettingsStore(backend: backend).spendAccounts, ["codex": b], "discard invalid saved filters")
}

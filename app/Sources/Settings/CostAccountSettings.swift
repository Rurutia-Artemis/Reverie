import SwiftUI

/// 账号明细始终来自未筛选的同一周期。空字符串只用于菜单，保存时删掉该家的键。
/// `accounts` 为 nil 是还没数完：只写「正在统计」，不列账号和金额。
struct SpendAccountOptions {
    let choices: [String]
    let labels: [String: String]
    let detail: String

    init(accounts: [SpendAccount]?, selected: String, aliases: [String: String], unread: Bool = false) {
        var ids = [""]
        var names = [String: String]()
        var usd = 0.0, unpriced = 0
        var known = 0
        let unknown = L("未识别", "Unassigned")
        let counting = accounts == nil, accounts = accounts ?? []
        for account in accounts {
            ids.append(account.id)
            usd += account.usd
            unpriced += account.unpriced
            if account.id != "unknown" { known += 1 }
            let name = account.id == "unknown" ? unknown : aliases[account.id] ?? account.label
            names[account.id] = name + " · " + Self.amount(account.usd, unpriced: account.unpriced)
        }
        let unreadText = L("部分记录未读取", "Some records unavailable")
        let empty = counting ? L("正在统计", "Calculating") : unread ? unreadText : L("本期无记录", "No records this period")
        let total = accounts.isEmpty ? empty : unread && usd == 0 ? "—" : Self.amount(usd, unpriced: unpriced)
        names[""] = L("全部合并", "All accounts") + " · " + total
        var parts: [String] = []
        if known > 0 { parts.append(L("\(known) 个账号", known == 1 ? "1 account" : "\(known) accounts")) }
        if let unassigned = names["unknown"] { parts.append(unassigned) }
        if unpriced > 0 { parts.append(L("\(unpriced) 条缺价未计", "\(unpriced) unpriced")) }
        if unread && !parts.isEmpty { parts.append(unreadText) }
        detail = parts.isEmpty ? empty : parts.joined(separator: " · ")
        if names[selected] == nil {
            ids.append(selected)
            let name = selected == "unknown" ? unknown : aliases[selected] ?? selected.prefix(6).uppercased()
            names[selected] = name + " · " + empty
        }
        choices = ids
        labels = names
    }

    static func amount(_ usd: Double, unpriced: Int) -> String {
        if unpriced > 0 && usd == 0 { return "—" }
        if usd > 0 && usd < 0.01 { return "<$0.01" }
        return String(format: "$%.2f", usd)
    }
}

struct CostAccountSettings: View {
    @ObservedObject var settings: SettingsStore
    let result: SpendResult?
    let snapshot: Bool

    var body: some View {
        SettingsSection(title: L("消费账号", "Spend accounts"),
                        meta: L("按 API 价格估算 · 未识别记录计入合计，不分摊到账号", "API estimates · Totals include unassigned usage without splitting it."),
                        trailing: { SpendFolders(settings: settings, snapshot: snapshot) }) {
            SettingsGroup {
                ForEach(CostProvider.allCases, id: \.self) { provider in
                    if provider != CostProvider.allCases.first { SettingsHairline(leading: 62) }
                    let counted = snapshot ? Self.sample(provider) : result.map { $0.period(settings.costPeriod).accounts[provider] ?? [] }
                    let selection = Binding<String>(
                        get: { settings.spendAccounts[provider.rawValue] ?? "" },
                        set: { settings.setSpendAccount($0.isEmpty ? nil : $0, for: provider) })
                    let options = SpendAccountOptions(accounts: counted, selected: selection.wrappedValue, aliases: settings.spendAliases,
                                                      unread: !snapshot && result?.unread.contains(provider) == true)
                    SettingsItem(title: provider.displayName, detail: options.detail, leading: {
                        if let brand = QuotaProvider(rawValue: provider.rawValue) { SettingsBrand.tile(brand) }
                    }) {
                        let identified = (counted ?? []).filter { $0.id != "unknown" }
                        if !identified.isEmpty {
                            SpendAliases(settings: settings, provider: provider, accounts: identified)
                        }
                        SettingsChoice(title: provider.displayName + L(" 消费账号", " spend account"),
                                       choices: options.choices, value: selection) { options.labels[$0] ?? "" }
                            .disabled(options.choices.count == 1)
                            .monospacedDigit()
                    }
                }
            }
        }
    }

    private static func sample(_ provider: CostProvider) -> [SpendAccount] {
        func row(_ digit: String, _ usd: Double) -> SpendAccount {
            SpendAccount(id: String(repeating: digit, count: 64), usd: usd, unpriced: 0, label: "A" + digit)
        }
        switch provider {
        case .claude: return [row("1", 12.30), row("2", 38.01)]
        case .codex: return [SpendAccount(id: "unknown", usd: 29.04, unpriced: 0, label: "")]
        case .antigravity:
            return [row("3", 125.50), row("4", 70.26), SpendAccount(id: "unknown", usd: 3.94, unpriced: 2, label: "")]
        }
    }
}

private struct SpendAliases: View {
    @ObservedObject var settings: SettingsStore
    let provider: CostProvider
    let accounts: [SpendAccount]
    @SwiftUI.State private var open = false
    @Environment(\.settingsTheme) private var theme

    var body: some View {
        let title = provider.displayName + L(" 账号别名", " account aliases")
        SettingsIconButton(symbol: "pencil", title: title) { open.toggle() }
            .popover(isPresented: $open, arrowEdge: .bottom) {
                VStack(alignment: .leading, spacing: 12) {
                    Text(title).font(settingsFont(17, 640))
                    Text(L("仅存本机 · 最多 16 字 · 留空恢复默认", "Local only · 16 characters · Clear to reset"))
                        .font(settingsFont(13)).foregroundStyle(theme.text2)
                    ScrollView {
                        VStack(spacing: 10) {
                            ForEach(accounts) { account in
                                HStack(spacing: 12) {
                                    VStack(alignment: .leading, spacing: 3) {
                                        Text(account.label).font(settingsFont(15, 560))
                                        Text(SpendAccountOptions.amount(account.usd, unpriced: account.unpriced))
                                            .font(settingsFont(13)).monospacedDigit().foregroundStyle(theme.text2)
                                    }
                                    .lineLimit(1).frame(width: 140, alignment: .leading)
                                    SettingsField(title: account.label, value: Binding(
                                        get: { settings.spendAliases[account.id] ?? "" },
                                        set: { settings.setSpendAlias($0, for: account.id) }),
                                        placeholder: L("本机别名", "Local alias"))
                                }
                            }
                        }
                    }
                    .frame(height: min(300, CGFloat(accounts.count) * 50))
                }
                .frame(width: 360, alignment: .leading)
                .padding(20).foregroundStyle(theme.text).background(theme.panelTop)
                .environment(\.settingsTheme, theme)
            }
    }
}

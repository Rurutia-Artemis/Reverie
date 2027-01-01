import SwiftUI

struct SettingsAccounts: View {
    @ObservedObject var settings: SettingsStore
    @ObservedObject var quota: QuotaStore
    var snapshot = false
    @Environment(\.settingsTheme) private var theme
    @SwiftUI.State private var loginFailed: QuotaProvider?
    @SwiftUI.State private var selectedProvider: QuotaProvider
    @SwiftUI.State private var configured: Set<QuotaProvider> = []
    @SwiftUI.State private var search = ""

    init(settings: SettingsStore, quota: QuotaStore, snapshot: Bool, initialProvider: QuotaProvider) {
        self.settings = settings
        self.quota = quota
        self.snapshot = snapshot
        _selectedProvider = SwiftUI.State(initialValue: initialProvider)
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 24) {
            SettingsSection(title: L("本机 AI 工具", "AI tools on this Mac"), meta: L("自动读取", "Read automatically"), trailing: {
                Text(L("刷新", "Refresh")).font(settingsFont(13, 560)).foregroundStyle(theme.text2).fixedSize()
                SettingsSegments(choices: [2, 5, 10, 15], value: $settings.quotaRefreshMinutes) { L("\($0) 分", "\($0) min") }
                    .accessibilityLabel(L("刷新间隔", "Refresh interval"))
                SettingsIconButton(symbol: "arrow.clockwise", title: L("立即刷新", "Refresh now")) { quota.refreshNow() }
            }) {
                SettingsGroup {
                    local(.claude, "Claude Code", label: $settings.claudePlanLabel)
                    SettingsHairline(leading: 62)
                    local(.codex, "Codex", label: $settings.codexPlanLabel)
                    SettingsHairline(leading: 62)
                    local(.antigravity, "Antigravity", label: $settings.antigravityPlanLabel)
                }
            }
            SettingsSection(title: L("扩展额度接口", "More usage APIs"),
                            meta: L("\(ExtraProviderCatalog.all.count) 家 · 已启用 \(settings.enabledExtraProviders.count)",
                                    "\(ExtraProviderCatalog.all.count) · \(settings.enabledExtraProviders.count) on")) {
                SettingsGroup {
                    HStack(alignment: .top, spacing: 0) {
                        providerList
                            .frame(width: 248)
                        Rectangle().fill(theme.hairline).frame(width: 1).accessibilityHidden(true)
                        if let service = ExtraProviderCatalog.entries[selectedProvider] {
                            ProviderEditor(settings: settings, quota: quota, service: service,
                                           snapshot: snapshot, configured: isReady(service.id),
                                           credentialsChanged: readConfigured)
                                .id(service.id)
                                .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
                        }
                    }
                    .frame(height: 340)
                }
            }
        }
        .onAppear { if !snapshot { readConfigured() } }
    }

    private func local(_ provider: QuotaProvider, _ name: String, label: Binding<String>) -> some View {
        // 离屏出图没有实时数据时按「两家连上、一家没登录」画。
        let state = snapshot && quota.snapshot == nil ? (provider == .antigravity ? .signedOut : .connected) : quota.connection(provider)
        let missing = state == .missing || loginFailed == provider
        var status = SettingsStatus(missing ? .missing : state)
        if !snapshot, state == .connected || state == .failed { status = SettingsStatus(text: quota.statusText(provider), tone: status.tone) }
        let detected = snapshot ? ["claude": "Ultra", "codex": "Pro"][provider.rawValue]
            : quota.snapshot?.plans[provider]
        let auto = L("自动", "Auto") + " · " + (detected ?? L("未识别", "not detected"))
        // 各家常见档位；之前手填过、不在列表里的文字也留着可选。
        let presets: [String] = switch provider {
        case .claude: ["Pro", "Max 5x", "Max 20x", "Ultra"]
        case .codex: ["Plus", "Pro", "Pro 20x", "Business"]
        default: ["Free", "Pro", "Ultra"]
        }
        let current = label.wrappedValue
        let custom = current.isEmpty || current == QuotaStore.hiddenPlan || presets.contains(current) ? [] : [current]
        return SettingsItem(title: name, status: status, minHeight: 64,
                            leading: { SettingsBrand.tile(provider).saturation(missing ? 0 : 1).opacity(missing ? 0.5 : 1) }) {
            if !missing {
            SettingsChoice(title: L("档位铭牌", "Plan badge"), choices: [""] + presets + custom + [QuotaStore.hiddenPlan], value: label) {
                $0.isEmpty ? auto : $0 == QuotaStore.hiddenPlan ? L("不显示", "Hidden") : $0
            }
            .help(L("自动识别不对或没认出来时，直接选你的档位", "Pick your plan if auto-detection is wrong or missing"))
            Button(state == .signedOut ? Copy.s3_go : L("重新登录", "Sign in again")) {
                if LoginLauncher.open(provider) {
                    if loginFailed == provider { loginFailed = nil }
                    quota.refreshSoon()
                } else {
                    loginFailed = provider
                }
            }
            .buttonStyle(SettingsButtonStyle(tone: state == .signedOut ? .primary : .ghost))
            }
        }
    }

    private var providerList: some View {
        let query = search.trimmingCharacters(in: .whitespaces).lowercased()
        let matches = ExtraProviderCatalog.all.filter {
            query.isEmpty || $0.id.settingsName.lowercased().contains(query) || $0.id.rawValue.contains(query)
        }
        let on = matches.filter { settings.enabledExtraProviders.contains($0.id.rawValue) }
        let off = matches.filter { !settings.enabledExtraProviders.contains($0.id.rawValue) }
        return VStack(alignment: .leading, spacing: 4) {
            SettingsField(title: L("搜索服务", "Search"), value: $search, snapshot: snapshot, leadingSymbol: "magnifyingglass")
            SettingsScroll(snapshot: snapshot) {
                VStack(alignment: .leading, spacing: 2) {
                    if !on.isEmpty { listHeader(L("已启用", "On")) }
                    ForEach(on) { providerItem($0) }
                    if !off.isEmpty { listHeader(L("未启用", "Off")) }
                    ForEach(off) { providerItem($0) }
                    if on.isEmpty && off.isEmpty {
                        Text(L("没有匹配的服务", "No match")).font(settingsFont(13)).foregroundStyle(theme.text2)
                            .padding(12)
                    }
                }
                .padding(.bottom, 8)
            }
        }
        .padding(12)
    }

    private func listHeader(_ title: String) -> some View {
        Text(title).font(settingsFont(13, 560)).foregroundStyle(theme.text3)
            .padding(.horizontal, 12).padding(.top, 10).padding(.bottom, 4)
    }

    private func providerItem(_ service: ExtraProvider) -> some View {
        let selected = service.id == selectedProvider
        let enabled = settings.enabledExtraProviders.contains(service.id.rawValue)
        let failed = enabled && !snapshot && quota.snapshot?.problems[service.id] != nil
        return Button { selectedProvider = service.id } label: {
            HStack(spacing: 10) {
                SettingsTile(mark: String(service.id.settingsName.prefix(1)).uppercased(), size: 24)
                Text(service.id.settingsName).font(settingsFont(14, selected ? 640 : 560)).lineLimit(1)
                    .foregroundStyle(selected ? theme.accentText : theme.text)
                Spacer(minLength: 4)
                if failed || isReady(service.id) {
                    Circle().fill(failed ? theme.accent : theme.ok).frame(width: 7, height: 7)
                }
            }
            .padding(.horizontal, 12).frame(height: 40)
            .background(Capsule().fill(selected ? theme.selectionFill : .clear))
            .contentShape(Capsule())
        }
        .buttonStyle(.plain)
        .help(service.id.settingsName)
        .accessibilityAddTraits(selected ? .isSelected : [])
    }

    private func isReady(_ provider: QuotaProvider) -> Bool {
        guard settings.enabledExtraProviders.contains(provider.rawValue) else { return false }
        if snapshot { return [.deepseek, .kimi].contains(provider) }
        return configured.contains(provider) && quota.snapshot?.problems[provider] == nil
    }

    private func readConfigured() {
        configured = Set(ExtraProviderCatalog.all.compactMap { service in
            guard settings.enabledExtraProviders.contains(service.id.rawValue),
                  let credential = try? quota.extraCredential(for: service.id) else { return nil }
            let key = ProviderCredential.headerValue(credential.apiKey) != nil
            let web = ProviderCredential.headerValue(credential.manualCookie) != nil
            let ready: Bool
            switch service.input {
            case .key: ready = key
            case .regionalKey: ready = key || (service.acceptsWeb && web)
            case .web, .regionalWeb: ready = web
            case .urlAndKey: ready = key && ExtraProviderFetcher.sub2apiBase(credential.baseURL) != nil
            case .accessKeyPair: ready = key && ProviderCredential.headerValue(credential.accessKeyID) != nil
            }
            return ready ? service.id : nil
        })
    }
}

private struct ProviderEditor: View {
    @ObservedObject var settings: SettingsStore
    @ObservedObject var quota: QuotaStore
    let service: ExtraProvider
    let snapshot: Bool
    let configured: Bool
    let credentialsChanged: () -> Void
    @Environment(\.settingsTheme) private var theme
    @SwiftUI.State private var apiKey = ""
    @SwiftUI.State private var webCookie = ""
    @SwiftUI.State private var region = "auto"
    @SwiftUI.State private var baseURL = ""
    @SwiftUI.State private var accessID = ""
    @SwiftUI.State private var keySaved = false
    @SwiftUI.State private var cookieSaved = false
    @SwiftUI.State private var accessIDSaved = false
    @SwiftUI.State private var hasSavedCredential = false
    @SwiftUI.State private var failure: Failure?

    private enum Failure {
        case read, save, saveURL, clear

        var title: String {
            switch self {
            case .read: L("读取钥匙串失败。", "Could not read Keychain.")
            case .save: L("凭证未能保存。", "Could not save the credential.")
            case .saveURL: L("请填写新网址对应的密钥。", "Enter the key for the new URL.")
            case .clear: L("凭证未能清除。", "Could not clear the credential.")
            }
        }
    }

    private var provider: QuotaProvider { service.id }

    var body: some View {
        let enabled = settings.enabledExtraProviders.contains(provider.rawValue)
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 12) {
                SettingsTile(mark: String(provider.settingsName.prefix(1)).uppercased())
                VStack(alignment: .leading, spacing: 3) {
                    Text(provider.settingsName).font(settingsFont(17, 640)).lineLimit(1)
                    if enabled {
                        let text = snapshot ? L("余额 ¥128.5 · 2 分钟前", "Balance ¥128.5 · 2 min ago") : quota.statusText(provider)
                        SettingsStatusLabel(status: SettingsStatus(text: text, tone: configured ? .ok : .warn))
                    } else {
                        Text(L("未启用", "Off")).font(settingsFont(13)).foregroundStyle(theme.text2)
                    }
                }
                Spacer(minLength: 8)
                SettingsSwitch(title: L("启用 \(provider.settingsName)", "Enable \(provider.settingsName)"),
                               isOn: Binding(get: { enabled }, set: setEnabled))
            }
            .padding(.horizontal, 20).frame(minHeight: 76)
            SettingsHairline()
            SettingsScroll(snapshot: snapshot) {
                VStack(spacing: 0) {
                    if service.hasRegion {
                        SettingsItem(title: L("站点", "Region")) {
                            SettingsSegments(choices: ["auto", "cn", "global"], value: $region) {
                                switch $0 {
                                case "cn": L("国内", "China")
                                case "global": L("国际", "Global")
                                default: L("自动", "Auto")
                                }
                            }
                        }
                        SettingsHairline()
                    }
                    if service.input == .urlAndKey {
                        fieldRow(L("服务网址", "Base URL")) {
                            SettingsField(title: L("服务网址", "Base URL"), value: $baseURL, snapshot: snapshot, placeholder: "https://")
                        }
                    }
                    if service.input == .accessKeyPair {
                        secret(L("AccessKey ID", "AccessKey ID"), value: $accessID, saved: accessIDSaved)
                        secret(L("AccessKey Secret", "Secret Access Key"), value: $apiKey, saved: keySaved)
                    } else if service.input != .web && service.input != .regionalWeb {
                        secret(provider == .chatbox ? L("许可证密钥", "License key") : L("接口密钥", "API key"),
                               value: $apiKey, saved: keySaved || snapshot)
                    }
                    if service.acceptsWeb || service.input == .web || service.input == .regionalWeb {
                        secret(L("网页 Cookie", "Web cookie"), value: $webCookie, saved: cookieSaved)
                    }
                    fieldRow(L("档位铭牌", "Plan badge"), last: true) {
                        SettingsField(title: L("档位铭牌", "Plan badge"), value: Binding(
                            get: { settings.extraPlanLabels[provider.rawValue] ?? "" },
                            set: { settings.extraPlanLabels[provider.rawValue] = $0.isEmpty ? nil : $0 }),
                                      snapshot: snapshot, placeholder: L("不显示", "Hidden"))
                    }
                }
            }
            HStack(spacing: 8) {
                Button(L("清除凭证", "Clear credentials"), action: clear)
                    .buttonStyle(SettingsButtonStyle(tone: .danger))
                    .disabled(!hasSavedCredential && !snapshot)
                if let failure {
                    Text(failure.title).font(settingsFont(13)).foregroundStyle(theme.accentText).lineLimit(1)
                }
                Spacer(minLength: 8)
                Button(L("保存并刷新", "Save & refresh"), action: save)
                    .buttonStyle(SettingsButtonStyle(tone: .primary))
                    .disabled(!canSave && !snapshot)
            }
            .padding(.horizontal, 20).padding(.vertical, 14)
            .overlay(alignment: .top) { Rectangle().fill(theme.hairline).frame(height: 1) }
        }
        .onAppear { if !snapshot { loadSaved() } }
    }

    private func fieldRow<Field: View>(_ title: String, last: Bool = false, @ViewBuilder field: () -> Field) -> some View {
        VStack(spacing: 0) {
            SettingsItem(title: title) { field().frame(width: 260) }
            if !last { SettingsHairline() }
        }
    }

    private func secret(_ title: String, value: Binding<String>, saved: Bool) -> some View {
        fieldRow(title) {
            SettingsField(title: title, value: value, secure: true, snapshot: snapshot,
                          placeholder: saved ? L("已保存 · 输入新值替换", "Saved · type to replace") : L("粘贴到这里", "Paste here"))
        }
    }

    private var canSave: Bool {
        guard [apiKey, webCookie, accessID, baseURL].allSatisfy({
            $0.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty || ProviderCredential.headerValue($0) != nil
        }) else { return false }
        let key = keySaved || ProviderCredential.headerValue(apiKey) != nil
        let cookie = cookieSaved || ProviderCredential.headerValue(webCookie) != nil
        switch service.input {
        case .key: return key
        case .regionalKey: return key || (service.acceptsWeb && cookie)
        case .urlAndKey: return key && ExtraProviderFetcher.sub2apiBase(baseURL) != nil
        case .web, .regionalWeb: return cookie
        case .accessKeyPair: return key && (accessIDSaved || ProviderCredential.headerValue(accessID) != nil)
        }
    }

    private func save() {
        let input = ProviderCredential(apiKey: apiKey, region: region, baseURL: baseURL,
                                       manualCookie: webCookie, accessKeyID: accessID)
        do {
            try quota.saveExtraCredential(input, for: provider)
            loadSaved()
            setEnabled(true)
        } catch ExtraAPIError.credential(.missing) where service.input == .urlAndKey {
            failure = .saveURL
        } catch {
            failure = .save
        }
    }

    private func loadSaved() {
        apiKey = ""; webCookie = ""; accessID = ""
        do {
            let saved = try quota.extraCredential(for: provider)
            keySaved = ProviderCredential.headerValue(saved?.apiKey) != nil
            cookieSaved = ProviderCredential.headerValue(saved?.manualCookie) != nil
            accessIDSaved = ProviderCredential.headerValue(saved?.accessKeyID) != nil
            hasSavedCredential = saved != nil
            region = saved?.region ?? "auto"
            baseURL = saved?.baseURL ?? ""
            failure = nil
        } catch {
            keySaved = false; cookieSaved = false; accessIDSaved = false
            hasSavedCredential = false
            region = "auto"; baseURL = ""
            failure = .read
        }
    }

    private func clear() {
        do {
            try quota.clearExtraCredential(for: provider)
            loadSaved()
            credentialsChanged()
        } catch {
            failure = .clear
        }
    }

    private func setEnabled(_ enabled: Bool) {
        settings.setExtraProviderEnabled(enabled, for: provider)
        credentialsChanged()
    }
}

extension QuotaProvider {
    var settingsName: String {
        switch self {
        case .zai: L("智谱 GLM", "Z.ai GLM")
        case .alibaba: L("阿里云百炼", "Alibaba Model Studio")
        case .doubao: L("火山方舟", "Volcano Ark")
        case .mimo: L("小米 MiMo", "Xiaomi MiMo")
        case .siliconflow: L("硅基流动", "SiliconFlow")
        case .stepfun: L("阶跃星辰", "StepFun")
        case .longcat: "LongCat"
        case .traecn: L("Trae 中国版", "Trae CN")
        case .workbuddy: "WorkBuddy"
        default: QuotaStore.providerName(self)
        }
    }
}

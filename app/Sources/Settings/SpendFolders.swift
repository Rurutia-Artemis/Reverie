import AppKit
import SwiftUI

/// 添加其他账号的本地配置目录；默认目录始终由消费读取器管理。
struct SpendFolders: View {
    @ObservedObject var settings: SettingsStore
    var snapshot: Bool
    @Environment(\.settingsTheme) private var theme
    @SwiftUI.State private var managing = false
    @SwiftUI.State private var provider: CostProvider = .antigravity
    @SwiftUI.State private var warning: String?

    var body: some View {
        Button(L("账号目录", "Folders")) {
            guard !snapshot else { return }
            warning = nil
            managing = true
        }
        .buttonStyle(SettingsButtonStyle())
        .sheet(isPresented: $managing) { manager }
    }

    private var manager: some View {
        let folders = settings.spendFolders.filter { $0.provider == provider }
        return VStack(alignment: .leading, spacing: 12) {
            Text(L("其他账号的配置目录", "Additional account folders")).font(settingsFont(17, 640))
            HStack {
                SettingsSegments(choices: CostProvider.allCases, value: $provider, label: \.displayName)
                    .onChange(of: provider) { _, _ in warning = nil }
                Spacer()
                Button(L("添加目录…", "Add folder…"), action: chooseFolder)
                    .buttonStyle(SettingsButtonStyle())
            }
            Text(hint).font(settingsFont(13)).foregroundStyle(theme.text2)
            if let warning { SettingsStatusLabel(status: SettingsStatus(text: warning, tone: .warn)) }
            SettingsGroup {
                if folders.isEmpty {
                    SettingsItem(title: L("仅统计默认目录", "Default folders only")) {}
                } else {
                    ScrollView {
                        VStack(spacing: 0) {
                            ForEach(folders) { folder in
                                if folder.id != folders.first?.id { SettingsHairline(leading: 62) }
                                folderRow(folder)
                            }
                        }
                    }
                    .id(provider)
                    .frame(height: CGFloat(min(4, folders.count) * 53 - 1))
                }
            }
            HStack {
                Text(L("移除仅停止统计，不会删除文件。", "Removing a folder never deletes its files."))
                    .font(settingsFont(13)).foregroundStyle(theme.text2)
                Spacer()
                Button(L("完成", "Done")) { managing = false }
                    .buttonStyle(SettingsButtonStyle(tone: .primary))
                    .keyboardShortcut(.defaultAction)
            }
        }
        .padding(20).frame(width: 500)
        .foregroundStyle(theme.text)
        .background(theme.background)
        .environment(\.settingsTheme, theme)
    }

    private func folderRow(_ folder: SpendFolder) -> some View {
        let shortName = URL(fileURLWithPath: folder.path, isDirectory: true).lastPathComponent
        let name = "\(folder.id.prefix(6).uppercased()) · \(shortName)"
        return SettingsItem(title: name, leading: { SettingsTile(mark: "", symbol: "folder") }) {
            Button(L("移除", "Remove")) {
                if settings.spendAccounts[folder.provider.rawValue] == folder.id {
                    settings.setSpendAccount(nil, for: folder.provider)
                }
                settings.spendFolders.removeAll { $0.id == folder.id }
                warning = nil
            }
            .buttonStyle(SettingsButtonStyle(tone: .danger))
            .fixedSize()
            .accessibilityLabel(L("移除 \(name)", "Remove \(name)"))
        }
    }

    private var hint: String {
        let child: String = switch provider {
        case .claude: "projects"
        case .codex: L("sessions 或 archived_sessions", "sessions or archived_sessions")
        case .antigravity: "conversations"
        }
        return L("请选择包含 \(child) 的配置目录。", "Choose the configuration folder containing \(child).")
    }

    private func chooseFolder() {
        guard !snapshot, let window = NSApp.keyWindow else { return }
        let panel = NSOpenPanel()
        panel.canChooseDirectories = true
        panel.canChooseFiles = false
        panel.allowsMultipleSelection = false
        panel.canCreateDirectories = false
        panel.showsHiddenFiles = true
        panel.message = "\(provider.displayName) · \(hint)"
        panel.prompt = L("添加", "Add")
        panel.beginSheetModal(for: window) { result in
            guard result == .OK, let url = panel.url else { return }
            let folder = SpendFolder(provider: provider, path: url.path)
            if !folder.isValid {
                warning = L("无法读取 \(provider.displayName) 记录，请检查目录。", "Could not read \(provider.displayName) data. Check the folder.")
            } else if folder.overlapsDefaults(home: NSHomeDirectory()) ||
                        settings.spendFolders.contains(where: { folder.overlaps($0) }) {
                warning = L("与已统计的目录重叠，未重复添加。", "Not added: this folder overlaps one already counted.")
            } else {
                settings.spendFolders.append(folder)
                warning = nil
            }
        }
    }
}

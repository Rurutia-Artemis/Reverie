// reverie:logic 纯逻辑，单元测试会编进来，不许依赖 SwiftUI / AppKit。
import Foundation

struct SourceApp: Hashable, Identifiable {
    let bundleID: String
    let name: String

    var id: String { bundleID }
}

enum SourceFilterLogic {
    static func mediaPayload(from message: [String: Any]) -> [String: Any] {
        if let payload = message["payload"] as? [String: Any] {
            return payload
        }
        return message
    }

    static func bundleIdentifier(from payload: [String: Any]) -> String {
        let media = mediaPayload(from: payload)
        let parent = trimmed(media["parentApplicationBundleIdentifier"])
        if !parent.isEmpty { return parent }
        return trimmed(media["bundleIdentifier"])
    }

    static func allows(sourceBundleID: String, selectedBundleID: String) -> Bool {
        let selected = selectedBundleID.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !selected.isEmpty else { return true }
        return sourceBundleID == selected
    }

    static func resolvedSelection(storedBundleID: String?, hasExplicitSelection: Bool, defaultBundleID: String) -> String {
        let stored = storedBundleID?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        if !stored.isEmpty || hasExplicitSelection { return stored }
        return defaultBundleID
    }

    static func shouldMerge(payload: [String: Any], currentSourceBundleID: String, selectedBundleID: String) -> Bool {
        let selected = selectedBundleID.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !selected.isEmpty else { return true }

        let media = mediaPayload(from: payload)
        let incomingSource = bundleIdentifier(from: media)
        if !incomingSource.isEmpty {
            return incomingSource == selected
        }

        return false
    }

    private static func trimmed(_ value: Any?) -> String {
        (value as? String)?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
    }
}

extension SourceFilterLogic {
    static let appleMusicBundleID = "com.apple.Music"
    static let spotifyBundleID = "com.spotify.client"
    static let qqMusicBundleID = "com.tencent.QQMusicMac"

    static func defaultAllowedSources(netease: String, appleMusic: String = appleMusicBundleID) -> [String] {
        [netease, appleMusic, spotifyBundleID, qqMusicBundleID]
    }

    static func allows(sourceBundleID: String, allowed: Set<String>) -> Bool {
        allowed.isEmpty || (!sourceBundleID.isEmpty && allowed.contains(sourceBundleID))
    }

    /// 旧的「固定一个来源」设置迁移成允许名单。storedAllowed 非 nil 时原样返回；
    /// 老安装升级（未存过允许名单且非新装）保留原本的网易云 + Apple Music；全新安装默认勾选常见四家播放器。
    static func migrateAllowedSources(storedAllowed: [String]?, legacyPinned: String?, legacyConfigured: Bool,
                                      existingInstall: Bool = false,
                                      netease: String, appleMusic: String) -> [String] {
        if let storedAllowed { return storedAllowed }
        let pinned = legacyPinned?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        if !legacyConfigured {
            return existingInstall ? [netease, appleMusic] : defaultAllowedSources(netease: netease, appleMusic: appleMusic)
        }
        if pinned == netease { return [netease, appleMusic] }
        return pinned.isEmpty ? [] : [pinned]
    }
}

/// 决定是否启动系统音频监听（真实频谱）：仅在用户显式切到真实频谱时才采集，歌词加载中或无歌词时绝不触发系统录音授权。
enum SpectrumPolicy {
    static func shouldCapture(explicitVisualizer: Bool) -> Bool {
        explicitVisualizer
    }
}

/// 网易云搜索结果匹配：要求至少标准化歌名一致，避免匹配不到时盲取第一条覆盖原封面与错配歌词。
enum NeteaseMatch {
    static func normalize(_ text: String) -> String {
        text.folding(options: [.caseInsensitive, .diacriticInsensitive, .widthInsensitive], locale: .current)
            .unicodeScalars
            .filter { CharacterSet.alphanumerics.contains($0) }
            .map(String.init)
            .joined()
    }

    static func pick(from songs: [[String: Any]], title: String, artist: String) -> [String: Any]? {
        let lt = title.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        let la = artist.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        let nt = normalize(title)
        let na = normalize(artist)
        guard !nt.isEmpty || !lt.isEmpty else { return nil }

        func artistOf(_ s: [String: Any]) -> String {
            (((s["ar"] as? [[String: Any]]) ?? (s["artists"] as? [[String: Any]]) ?? [])
                .compactMap { $0["name"] as? String }).joined(separator: "/")
        }
        func titleMatches(_ s: [String: Any]) -> Bool {
            guard let name = s["name"] as? String else { return false }
            if name.trimmingCharacters(in: .whitespacesAndNewlines).lowercased() == lt { return true }
            let nn = normalize(name)
            return !nt.isEmpty && nn == nt
        }
        func artistMatches(_ s: [String: Any]) -> Bool {
            let raw = artistOf(s)
            guard !la.isEmpty, !raw.isEmpty else { return false }
            let lr = raw.lowercased()
            if lr.contains(la) || la.contains(lr) { return true }
            let nr = normalize(raw)
            return !na.isEmpty && !nr.isEmpty && (nr.contains(na) || na.contains(nr))
        }

        if let hit = songs.first(where: { titleMatches($0) && artistMatches($0) }) { return hit }
        // 仅在播放器未提供歌手信息时允许按纯歌名匹配；已知歌手冲突时不覆盖原封面与错配歌词。
        guard la.isEmpty else { return nil }
        return songs.first { titleMatches($0) }
    }
}

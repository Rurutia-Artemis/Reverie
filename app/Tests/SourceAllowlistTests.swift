import Foundation

func runSourceAllowlistTests() {
    let netease = "com.netease.163music"
    let music = SourceFilterLogic.appleMusicBundleID
    let spotify = SourceFilterLogic.spotifyBundleID
    let qq = SourceFilterLogic.qqMusicBundleID
    let safari = "com.apple.Safari"
    func migrate(_ pinned: String?, configured: Bool = true, existing: Bool = false, stored: [String]? = nil) -> [String] {
        SourceFilterLogic.migrateAllowedSources(storedAllowed: stored, legacyPinned: pinned,
                                               legacyConfigured: configured, existingInstall: existing,
                                               netease: netease, appleMusic: music)
    }
    expectEqual(music, "com.apple.Music", "Apple Music bundle id")
    expectEqual(migrate(nil, configured: false), [netease, music, spotify, qq], "fresh install defaults include all four known players")
    expectEqual(migrate(safari, configured: false), [netease, music, spotify, qq], "unconfigured legacy value uses defaults on fresh install")
    expectEqual(migrate(nil, configured: false, existing: true), [netease, music], "existing install with implicit defaults keeps NetEase and Apple Music")
    expectEqual(migrate(netease), [netease, music], "old NetEase selection adds Apple Music")
    expectEqual(migrate(""), [], "explicit all apps stays unrestricted")
    expectEqual(migrate(nil), [], "configured missing selection is unrestricted")
    expectEqual(migrate(safari), [safari], "other app stays selected")
    expectEqual(migrate(netease, stored: []), [], "stored empty allowlist wins")
    let stored = [safari, "", safari, music]
    expectEqual(migrate(nil, configured: false, stored: stored), stored, "stored allowlist is returned verbatim")
    expectTrue(SourceFilterLogic.allows(sourceBundleID: safari, allowed: []), "empty allowlist allows any app")
    expectTrue(SourceFilterLogic.allows(sourceBundleID: "", allowed: []), "empty allowlist allows empty source")
    expectTrue(SourceFilterLogic.allows(sourceBundleID: music, allowed: [netease, music]), "member is allowed")
    expectFalse(SourceFilterLogic.allows(sourceBundleID: safari, allowed: [netease, music]), "nonmember is blocked")
    expectFalse(SourceFilterLogic.allows(sourceBundleID: "", allowed: [""]), "empty source is blocked by nonempty list")

    // 音频频谱触发边界：只有显式开启频谱才允许采集，歌词为空时绝不触发录音权限。
    expectTrue(SpectrumPolicy.shouldCapture(explicitVisualizer: true), "explicit visualizer captures")
    expectFalse(SpectrumPolicy.shouldCapture(explicitVisualizer: false), "lyrics mode never captures audio")

    // 网易云歌曲匹配：严禁找不到或已知歌手冲突时盲取覆盖原封面。
    let unrelated: [[String: Any]] = [["id": 999, "name": "完全无关的歌", "ar": [["name": "陌生歌手"]]]]
    expectTrue(NeteaseMatch.pick(from: unrelated, title: "Slow Tide", artist: "Mina") == nil, "unrelated top hit is rejected")
    let exact: [[String: Any]] = [
        ["id": 1, "name": "Slow Tide", "ar": [["name": "Other"]]],
        ["id": 2, "name": "Slow Tide", "ar": [["name": "Mina"]]],
    ]
    expectEqual(NeteaseMatch.pick(from: exact, title: "Slow Tide", artist: "Mina")?["id"] as? Int, 2, "title + artist wins over title-only")
    expectTrue(NeteaseMatch.pick(from: exact, title: "Slow Tide", artist: "Different Artist") == nil, "known conflicting artist does not fall back to same-title cover")
    expectEqual(NeteaseMatch.pick(from: exact, title: "slow-tide!", artist: "")?["id"] as? Int, 1, "missing artist allows normalized title match")
    print("SourceAllowlistTests passed")
}

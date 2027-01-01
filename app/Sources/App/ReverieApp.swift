import AppKit
import SwiftUI

@main
struct ReverieApp {
    static let delegate = AppDelegate()
    static func main() {
        let env = ProcessInfo.processInfo.environment
        if env["REVERIE_REMOTE_TEST"] == "1" {
            // 在 AppKit、单实例锁及任何业务后台之前启动纯内存测试实例。
            let settings = SettingsStore(backend: MemoryBackend())
            settings.remotePairingCode = "000000"; settings.remoteEnabled = true
            let bridge = RemoteStateBridge(settings: settings, music: NowPlayingStore(allowed: []),
                                           quota: QuotaStore(), cost: CostStore(), fixture: true)
            withExtendedLifetime(bridge) { RunLoop.main.run() }
            exit(0)
        }
        if let scene = env["REVERIE_FIXTURE"] {
            // fixture 模式：只离屏渲染，不上屏、不启动任何后台工作。
            if let w = env["REVERIE_FONT_WEIGHT"].flatMap(Double.init) { typeSettings.weightAdjust = w }
            if let b = env["REVERIE_FONT_BEVEL"].flatMap(Double.init) { typeSettings.bevel = b }
            if let t = env["REVERIE_THEME"].flatMap(Backdrop.init(rawValue:)) { T.palette = t.resolved(systemIsDark: true) }
            if let l = env["REVERIE_LANG"].flatMap(Lang.init(rawValue:)) { Lang.current = l }
            let out = env["REVERIE_SNAPSHOT"] ?? "/dev/null"
            let ok = MainActor.assumeIsolated { () -> Bool in
                if let guide = GuideScene(rawValue: scene) { return guide.render(to: out, size: BoardCanvas.snapshotSize(env["REVERIE_SNAPSHOT_SIZE"])) }
                guard let s = FixtureScene(rawValue: scene) else { return false }
                let size = BoardCanvas.snapshotSize(env["REVERIE_SNAPSHOT_SIZE"])
                let preset = env["REVERIE_PRESET"].map(BoardPreset.init(stored:)) ?? .auto
                return FixtureRenderer.render(s, to: out, size: size, preset: preset)
            }
            print(ok ? "snapshot written to \(out)" : "fixture render failed: \(scene)")
            exit(ok ? 0 : 1)
        }
        let app = NSApplication.shared
        app.delegate = delegate
        // 菜单栏程序：没有 Dock 图标，控制都在菜单栏和主屏的设置窗口里。
        app.setActivationPolicy(.accessory)
        if let icon = loadAppIcon() {
            app.applicationIconImage = icon
            app.dockTile.display()
        }
        app.run()
    }

    private static func loadAppIcon() -> NSImage? {
        if let bundled = Bundle.main.url(forResource: "Reverie", withExtension: "icns"),
           let image = NSImage(contentsOf: bundled) {
            return image
        }
        return NSImage(contentsOfFile: Config.projectDir + "/app/Resources/Reverie.icns")
    }
}
